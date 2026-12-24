from datetime import timedelta

from django.core.management.base import BaseCommand, CommandError
from django.db import transaction
from django.db.models import Q
from django.utils import timezone

from ManufacturingVision.models import VisionRecord
from Operations.models import (
    Alert,
    AuditLog,
    ExecutionEvent,
    OperationEvent,
    WorkOrder,
)
from Operations.services import (
    create_transport_task,
    create_work_order,
    transition_work_order,
)
from SchedulingDecision.models import AGV, MapNode, ScheduleRun, TransportTask


DEMO_ORDER_NO = "WO-DEMO-AGV-CLOSED"
DEMO_AGV_CODE = "AGV-DEMO"
DEMO_MARKER = "[PRESENTATION-DEMO]"


def cleanup_presentation_demo() -> dict[str, int]:
    """只删除答辩演示场景，不触碰普通工单、车队或地图基础数据。"""

    work_order = WorkOrder.objects.filter(order_no=DEMO_ORDER_NO).first()
    if work_order is None:
        agv_count = AGV.objects.filter(code=DEMO_AGV_CODE).count()
        AGV.objects.filter(code=DEMO_AGV_CODE).delete()
        return {
            "work_orders": 0,
            "tasks": 0,
            "vision_records": 0,
            "alerts": 0,
            "agvs": agv_count,
        }

    task_ids = list(
        work_order.transport_tasks.values_list("id", flat=True)
    )
    step_ids = list(
        work_order.operation_steps.values_list("id", flat=True)
    )
    schedule_run_ids = list(
        work_order.transport_tasks.exclude(schedule_run_id=None)
        .values_list("schedule_run_id", flat=True)
        .distinct()
    )
    vision_records = list(work_order.vision_records.all())
    alert_count = work_order.alerts.count()

    for record in vision_records:
        record.delete()
    work_order.alerts.all().delete()
    ExecutionEvent.objects.filter(
        Q(work_order=work_order) | Q(operation_step_id__in=step_ids)
    ).delete()
    OperationEvent.objects.filter(work_order=work_order).delete()

    audit_filter = Q(object_type="work_order", object_id=str(work_order.id))
    if step_ids:
        audit_filter |= Q(
            object_type="operation_step",
            object_id__in=[str(value) for value in step_ids],
        )
    if task_ids:
        audit_filter |= Q(
            object_type="transport_task",
            object_id__in=[str(value) for value in task_ids],
        )
    AuditLog.objects.filter(audit_filter).delete()

    transport_task_count = work_order.transport_tasks.count()
    work_order.transport_tasks.all().delete()
    if schedule_run_ids:
        ScheduleRun.objects.filter(id__in=schedule_run_ids).delete()
    work_order.delete()

    agv_queryset = AGV.objects.filter(code=DEMO_AGV_CODE)
    agv_count = agv_queryset.count()
    agv_queryset.delete()
    return {
        "work_orders": 1,
        "tasks": transport_task_count,
        "vision_records": len(vision_records),
        "alerts": alert_count,
        "agvs": agv_count,
    }


class Command(BaseCommand):
    help = "重建或清理可重复运行的 AGV 质量异常闭环答辩场景"

    def add_arguments(self, parser):
        actions = parser.add_mutually_exclusive_group()
        actions.add_argument(
            "--rebuild",
            action="store_true",
            help="清理并重建固定演示工单、运输任务和专用 AGV（默认动作）",
        )
        actions.add_argument(
            "--cleanup",
            action="store_true",
            help="仅清理演示场景",
        )

    @transaction.atomic
    def handle(self, *args, **options):
        if options["cleanup"]:
            counts = cleanup_presentation_demo()
            self.stdout.write(
                self.style.SUCCESS(
                    "演示场景已清理："
                    f"工单 {counts['work_orders']}，"
                    f"任务 {counts['tasks']}，"
                    f"视觉记录 {counts['vision_records']}，"
                    f"告警 {counts['alerts']}，"
                    f"AGV {counts['agvs']}。"
                )
            )
            return

        cleanup_presentation_demo()
        pickup = MapNode.objects.filter(code="S10").first()
        dropoff = MapNode.objects.filter(code="S1").first()
        if pickup is None or dropoff is None:
            raise CommandError(
                "缺少 S10/S1 地图节点。请先执行 "
                "`python manage.py seed_demo --reset`。"
            )

        now = timezone.now()
        work_order = create_work_order(
            {
                "order_no": DEMO_ORDER_NO,
                "title": "答辩演示 · 精密齿轮箱质量门禁",
                "quantity": 1,
                "priority": WorkOrder.Priority.HIGH,
                "planned_start": timezone.localdate().isoformat(),
                "due_at": (now + timedelta(hours=8)).isoformat(),
                "notes": (
                    f"{DEMO_MARKER} 固定演示场景；S10 取货，S1 放货；"
                    "视觉失败后复检恢复。"
                ),
            },
            actor="presentation-demo",
            order_no=DEMO_ORDER_NO,
        )
        task = create_transport_task(
            work_order.id,
            {
                "pickup_node_id": pickup.id,
                "dropoff_node_id": dropoff.id,
                "cargo_name": "精密齿轮箱",
                "cargo_weight": 18,
                "priority": WorkOrder.Priority.HIGH,
            },
            actor="presentation-demo",
        )
        transition_work_order(
            work_order.id,
            "release",
            actor="presentation-demo",
        )

        agv, _ = AGV.objects.update_or_create(
            code=DEMO_AGV_CODE,
            defaults={
                "name": "答辩演示车",
                "model_name": "T2-150",
                "status": AGV.Status.IDLE,
                "current_node": pickup,
                "battery_percent": 76,
                "payload_capacity": 150,
                "speed": 1.35,
            },
        )
        work_order.refresh_from_db()
        self.stdout.write(
            self.style.SUCCESS(
                "答辩演示场景已就绪："
                f"{work_order.order_no}，任务 {task.task_no}，"
                f"车辆 {agv.code}，"
                f"路线 {pickup.code} → {dropoff.code}。"
            )
        )
        self.stdout.write(
            "打开 http://127.0.0.1:5173/#/presentation 开始演示。"
        )
