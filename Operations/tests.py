from datetime import timedelta
from io import StringIO

from django.core.management import call_command
from django.test import TestCase
from django.utils import timezone
from rest_framework.test import APIClient

from DemandForecast.models import DemandForecastRun
from EquipmentMonitoring.models import EquipmentDiagnosisRecord
from ManufacturingVision.models import VisionRecord
from SchedulingDecision.models import AGV, MapNode, ProductionPlan, TransportTask
from SchedulingDecision.production import generate_production_plan

from .models import (
    Alert,
    Equipment,
    ExecutionEvent,
    OperationEvent,
    OperationStep,
    Product,
    Site,
    WorkOrder,
)
from .services import (
    complete_operation_step,
    create_default_operation_steps,
    create_work_order,
    ingest_execution_event,
    record_equipment_result,
    record_quality_result,
    start_operation_step,
    transition_work_order,
)


class WorkOrderFlowTests(TestCase):
    def setUp(self):
        self.site = Site.objects.create(code="S1", name="一号车间")
        self.product = Product.objects.create(code="P1", name="测试产品")
        self.work_order = WorkOrder.objects.create(
            title="测试工单",
            site=self.site,
            product=self.product,
            quantity=10,
            due_at=timezone.now() + timedelta(hours=8),
        )

    def test_generated_work_order_numbers_use_daily_sequence(self):
        prefix = f"工单-{timezone.localdate():%Y%m%d}-"
        self.assertEqual(self.work_order.order_no, f"{prefix}01")
        second = WorkOrder.objects.create(title="第二张测试工单")
        self.assertEqual(second.order_no, f"{prefix}02")


    def test_complete_requires_quality_pass(self):
        transition_work_order(self.work_order.id, "release")
        transition_work_order(self.work_order.id, "start")
        transition_work_order(self.work_order.id, "quality-check")
        with self.assertRaisesMessage(ValueError, "尚未通过质检"):
            transition_work_order(self.work_order.id, "complete")

        self.work_order.refresh_from_db()
        self.work_order.quality_status = WorkOrder.QualityStatus.PASS
        self.work_order.save(update_fields=["quality_status"])
        completed = transition_work_order(self.work_order.id, "complete")
        self.assertEqual(completed.status, WorkOrder.Status.COMPLETED)

    def test_quality_failure_blocks_work_order_and_creates_alert(self):
        self.work_order.status = WorkOrder.Status.IN_PROGRESS
        self.work_order.save(update_fields=["status"])
        record = VisionRecord.objects.create(
            task_type=VisionRecord.TaskType.CRACK,
            work_order=self.work_order,
            verdict="crack",
            quality_result=VisionRecord.QualityResult.FAIL,
        )
        updated = record_quality_result(
            self.work_order.id,
            record,
            WorkOrder.QualityStatus.FAIL,
            reason="检出裂纹",
        )
        self.assertEqual(updated.status, WorkOrder.Status.BLOCKED)
        self.assertEqual(updated.quality_status, WorkOrder.QualityStatus.FAIL)
        self.assertTrue(
            Alert.objects.filter(
                work_order=self.work_order,
                source_type=Alert.SourceType.QUALITY,
                status=Alert.Status.OPEN,
            ).exists()
        )
        self.assertTrue(
            OperationEvent.objects.filter(
                work_order=self.work_order, event_type="quality.failed"
            ).exists()
        )

    def test_cancel_work_order_cascades_unfinished_tasks_and_releases_agvs(self):
        create_default_operation_steps(self.work_order)
        transition_work_order(self.work_order.id, "release")
        pickup = MapNode.objects.create(
            code="CANCEL-P", name="取消测试取货点", node_type=MapNode.NodeType.PICKUP, x=1, y=1
        )
        dropoff = MapNode.objects.create(
            code="CANCEL-D", name="取消测试放货点", node_type=MapNode.NodeType.DROPOFF, x=2, y=2
        )
        agv = AGV.objects.create(
            code="AGV-CANCEL",
            name="取消测试 AGV",
            current_node=pickup,
            status=AGV.Status.BUSY,
        )
        forecast = DemandForecastRun.objects.create(
            model_name=DemandForecastRun.ModelName.AUTO,
            selected_model="moving_average",
            horizon=1,
            history_count=1,
            predicted_total=1,
            forecast=[{"date": timezone.localdate().isoformat(), "order_count": 1}],
        )
        plan = ProductionPlan.objects.create(
            plan_no="CANCEL-PLAN",
            name="取消联动计划",
            forecast_run=forecast,
            work_order=self.work_order,
            status=ProductionPlan.Status.SCHEDULED,
            planning_start=timezone.localdate(),
            planning_end=timezone.localdate(),
            task_count=3,
        )
        step = self.work_order.operation_steps.order_by("sequence_number").first()
        task_statuses = [
            TransportTask.Status.ASSIGNED,
            TransportTask.Status.IN_PROGRESS,
            TransportTask.Status.COMPLETED,
        ]
        tasks = []
        for index, status in enumerate(task_statuses, start=1):
            tasks.append(
                TransportTask.objects.create(
                    task_no=f"CANCEL-TASK-{index}",
                    work_order=self.work_order,
                    operation_step=step,
                    production_plan=plan,
                    pickup_node=pickup,
                    dropoff_node=dropoff,
                    cargo_name="测试物料",
                    cargo_weight=1,
                    status=status,
                    assigned_agv=agv if status != TransportTask.Status.COMPLETED else None,
                )
            )

        cancelled = transition_work_order(self.work_order.id, "cancel")

        self.assertEqual(cancelled.status, WorkOrder.Status.CANCELLED)
        tasks[0].refresh_from_db()
        tasks[1].refresh_from_db()
        tasks[2].refresh_from_db()
        self.assertEqual(tasks[0].status, TransportTask.Status.CANCELLED)
        self.assertEqual(tasks[1].status, TransportTask.Status.CANCELLED)
        self.assertEqual(tasks[2].status, TransportTask.Status.COMPLETED)
        agv.refresh_from_db()
        self.assertEqual(agv.status, AGV.Status.IDLE)
        plan.refresh_from_db()
        self.assertEqual(plan.status, ProductionPlan.Status.CANCELLED)
        self.assertFalse(
            self.work_order.operation_steps.exclude(
                status__in=[OperationStep.Status.COMPLETED, OperationStep.Status.CANCELLED]
            ).exists()
        )
        self.assertEqual(
            OperationEvent.objects.filter(
                work_order=self.work_order, event_type="task.cancelled"
            ).count(),
            2,
        )

    def test_equipment_fault_blocks_work_order(self):
        equipment = Equipment.objects.create(code="CNC-01", site=self.site)
        record = EquipmentDiagnosisRecord.objects.create(
            equipment_code=equipment.code,
            equipment=equipment,
            work_order=self.work_order,
            predicted_state="fault",
            confidence=0.93,
            rule_alerts=["振动超限"],
        )
        record_equipment_result(record)
        self.work_order.refresh_from_db()
        equipment.refresh_from_db()
        self.assertEqual(self.work_order.status, WorkOrder.Status.BLOCKED)
        self.assertEqual(equipment.status, Equipment.Status.FAULT)
        self.assertTrue(
            Alert.objects.filter(
                work_order=self.work_order,
                source_type=Alert.SourceType.EQUIPMENT,
            ).exists()
        )


class ProductionPlanWorkOrderTests(TestCase):
    def test_generated_plan_creates_linked_work_order_and_tasks(self):
        pickup = MapNode.objects.create(
            code="P1", name="取货点", node_type=MapNode.NodeType.PICKUP, x=1, y=1
        )
        dropoff = MapNode.objects.create(
            code="D1", name="放货点", node_type=MapNode.NodeType.DROPOFF, x=2, y=2
        )
        forecast = DemandForecastRun.objects.create(
            model_name=DemandForecastRun.ModelName.AUTO,
            selected_model="moving_average",
            horizon=1,
            history_count=10,
            predicted_total=2,
            forecast=[{"date": "2026-11-03", "order_count": 2}],
        )
        plan = generate_production_plan(
            {
                "forecast_run_id": forecast.id,
                "planning_start_date": "2026-11-03",
                "tasks_per_order": 1,
                "demand_buffer_percent": 10,
                "max_tasks": 20,
                "pickup_node_id": pickup.id,
                "dropoff_node_id": dropoff.id,
            }
        )
        plan.refresh_from_db()
        self.assertIsNotNone(plan.work_order_id)
        tasks = TransportTask.objects.filter(production_plan=plan)
        self.assertGreater(tasks.count(), 0)
        self.assertFalse(tasks.exclude(work_order=plan.work_order).exists())


class OperationStepFlowTests(TestCase):
    def setUp(self):
        self.site = Site.objects.create(code="OPS", name="工序测试站点")
        self.product = Product.objects.create(code="OPP", name="工序测试产品")
        self.work_order = create_work_order(
            {
                "title": "工序顺序测试",
                "site_id": self.site.id,
                "product_id": self.product.id,
                "planned_start": timezone.localdate().isoformat(),
            }
        )
        transition_work_order(self.work_order.id, "release")

    def test_operation_steps_enforce_sequence(self):
        steps = list(self.work_order.operation_steps.order_by("sequence_number"))
        self.assertEqual(len(steps), 4)
        self.assertEqual(steps[0].status, OperationStep.Status.READY)
        with self.assertRaisesMessage(ValueError, "只有已就绪工序可以开始"):
            start_operation_step(steps[1].id)

        started = start_operation_step(steps[0].id)
        self.assertEqual(started.status, OperationStep.Status.IN_PROGRESS)
        completed = complete_operation_step(steps[0].id)
        self.assertEqual(completed.status, OperationStep.Status.COMPLETED)
        steps[1].refresh_from_db()
        self.assertEqual(steps[1].status, OperationStep.Status.READY)

    def test_quality_gate_requires_quality_pass(self):
        steps = list(self.work_order.operation_steps.order_by("sequence_number"))
        start_operation_step(steps[0].id)
        complete_operation_step(steps[0].id)
        start_operation_step(steps[1].id)
        complete_operation_step(steps[1].id)
        start_operation_step(steps[2].id)
        with self.assertRaisesMessage(ValueError, "质量门禁工序尚未通过质检"):
            complete_operation_step(steps[2].id)

    def test_execution_event_is_idempotent(self):
        step = self.work_order.operation_steps.order_by("sequence_number").first()
        payload = {
            "external_id": "event-op-start-001",
            "source": "rcs-simulator",
            "event_type": "operation_step.started",
            "object_id": str(step.id),
        }
        event, duplicate = ingest_execution_event(payload)
        self.assertFalse(duplicate)
        self.assertEqual(event.status, ExecutionEvent.Status.PROCESSED)
        duplicate_event, duplicate = ingest_execution_event(payload)
        self.assertTrue(duplicate)
        self.assertEqual(duplicate_event.id, event.id)
        self.assertEqual(ExecutionEvent.objects.count(), 1)


class OperationsApiTests(TestCase):
    def setUp(self):
        self.client = APIClient()
        self.site = Site.objects.create(code="S1", name="一号车间")
        self.product = Product.objects.create(code="P1", name="测试产品")

    def test_create_and_query_work_order(self):
        response = self.client.post(
            "/api/v1/operations/work-orders/",
            {
                "title": "API 工单",
                "site": self.site.id,
                "product": self.product.id,
                "quantity": 8,
            },
            format="json",
            HTTP_X_OPERATOR="tester",
        )
        self.assertEqual(response.status_code, 201, response.data)
        work_order_id = response.data["id"]
        detail = self.client.get(f"/api/v1/operations/work-orders/{work_order_id}/timeline/")
        self.assertEqual(detail.status_code, 200)
        self.assertEqual(detail.data["work_order"]["order_no"], response.data["order_no"])
        self.assertGreaterEqual(len(detail.data["events"]), 1)

    def test_command_center_aggregates_work_orders(self):
        WorkOrder.objects.create(title="驾驶舱工单", site=self.site, product=self.product)
        response = self.client.get("/api/v1/operations/command-center/")
        self.assertEqual(response.status_code, 200)
        self.assertGreaterEqual(response.data["kpis"]["work_order_total"], 1)


class PresentationDemoCommandTests(TestCase):
    def setUp(self):
        MapNode.objects.create(
            code="S10",
            name="工作站 S10",
            node_type=MapNode.NodeType.PICKUP,
            x=2,
            y=7,
        )
        MapNode.objects.create(
            code="S1",
            name="工作站 S1",
            node_type=MapNode.NodeType.DROPOFF,
            x=11,
            y=3,
        )

    def test_rebuild_is_idempotent_and_cleanup_is_scoped(self):
        normal_order = WorkOrder.objects.create(title="普通工单")
        normal_agv_node = MapNode.objects.create(
            code="NORMAL",
            name="普通车辆节点",
            x=0,
            y=0,
        )
        normal_agv = AGV.objects.create(
            code="AGV-NORMAL",
            name="普通车辆",
            current_node=normal_agv_node,
        )

        for _ in range(2):
            call_command("presentation_demo", "--rebuild", stdout=StringIO())

        self.assertEqual(
            WorkOrder.objects.filter(order_no="WO-DEMO-AGV-CLOSED").count(),
            1,
        )
        demo_order = WorkOrder.objects.get(order_no="WO-DEMO-AGV-CLOSED")
        self.assertEqual(demo_order.status, WorkOrder.Status.RELEASED)
        self.assertEqual(demo_order.transport_tasks.count(), 1)
        self.assertTrue(AGV.objects.filter(code="AGV-DEMO").exists())
        self.assertTrue(WorkOrder.objects.filter(pk=normal_order.pk).exists())
        self.assertTrue(AGV.objects.filter(pk=normal_agv.pk).exists())

        call_command("presentation_demo", "--cleanup", stdout=StringIO())

        self.assertFalse(
            WorkOrder.objects.filter(order_no="WO-DEMO-AGV-CLOSED").exists()
        )
        self.assertFalse(TransportTask.objects.filter(work_order_id=demo_order.id).exists())
        self.assertFalse(AGV.objects.filter(code="AGV-DEMO").exists())
        self.assertTrue(WorkOrder.objects.filter(pk=normal_order.pk).exists())
        self.assertTrue(AGV.objects.filter(pk=normal_agv.pk).exists())
