"""Drawing review and first-article release for a machining operation."""

from decimal import Decimal
from hashlib import sha256
from uuid import uuid4

from django.core.files.base import ContentFile
from django.db import transaction
from rest_framework import serializers

from .drawing_reader import read_drawing, sample_drawing
from .models import FirstArticleAttempt, FirstArticlePlan, OperationStep, WorkOrder
from .services import OperationError, record_event


class DrawingUpload(serializers.Serializer):
    drawing = serializers.FileField(required=False)
    revision = serializers.CharField(required=False, allow_blank=True, max_length=40)
    demo = serializers.BooleanField(required=False, default=False)

    def validate(self, attrs):
        if bool(attrs.get("drawing")) == attrs["demo"]:
            raise serializers.ValidationError("请选择一张图纸或使用演示图。")
        return attrs


class DimensionInput(serializers.Serializer):
    candidate_id = serializers.IntegerField(required=False, min_value=1, allow_null=True)
    label = serializers.CharField(max_length=100)
    nominal = serializers.DecimalField(max_digits=14, decimal_places=6)
    lower = serializers.DecimalField(max_digits=14, decimal_places=6)
    upper = serializers.DecimalField(max_digits=14, decimal_places=6)

    def validate(self, attrs):
        if not attrs["lower"] <= attrs["nominal"] <= attrs["upper"]:
            raise serializers.ValidationError("公称值必须在上下限之间。")
        return attrs


class ConfirmDimensions(serializers.Serializer):
    version = serializers.IntegerField(min_value=1)
    dimensions = DimensionInput(many=True, allow_empty=False, max_length=60)


class MeasurementInput(serializers.Serializer):
    id = serializers.IntegerField(min_value=1)
    measured = serializers.DecimalField(max_digits=14, decimal_places=6)


class SubmitMeasurement(serializers.Serializer):
    version = serializers.IntegerField(min_value=1)
    request_id = serializers.UUIDField()
    measurements = MeasurementInput(many=True, allow_empty=False, max_length=60)


def plan_response(step):
    plan = FirstArticlePlan.objects.filter(step=step).first()
    editable = step.status in {
        OperationStep.Status.PENDING, OperationStep.Status.READY, OperationStep.Status.IN_PROGRESS,
    } and step.work_order.status not in {WorkOrder.Status.CANCELLED, WorkOrder.Status.COMPLETED}
    return {
        "editable": editable,
        "measurable": editable and step.status == OperationStep.Status.IN_PROGRESS
                      and step.work_order.status != WorkOrder.Status.BLOCKED,
        "plan": None if plan is None else {
            "drawing_name": plan.drawing_name,
            "revision": plan.drawing_revision,
            "recognition_mode": plan.recognition_mode,
            "version": plan.version,
            "status": plan.status,
            "status_display": plan.get_status_display(),
            "candidates": plan.candidates,
            "dimensions": plan.dimensions,
            "confirmed_by": plan.confirmed_by,
            "attempts": list(plan.attempts.values("id", "created_at", "actor", "passed", "results")[:12]),
        },
    }


def _locked_step(step_id):
    step = OperationStep.objects.select_for_update().get(pk=step_id)
    order = WorkOrder.objects.select_for_update().get(pk=step.work_order_id)
    if step.step_type != OperationStep.StepType.PRODUCTION:
        raise OperationError("首件检验只能关联生产加工工序。")
    if step.status not in {
        OperationStep.Status.PENDING, OperationStep.Status.READY, OperationStep.Status.IN_PROGRESS,
    } or order.status in {WorkOrder.Status.CANCELLED, WorkOrder.Status.COMPLETED}:
        raise OperationError("当前工序状态不允许修改首件检验。")
    return step, order


def _require_plan(step, version):
    plan = FirstArticlePlan.objects.filter(step=step).first()
    if plan is None or plan.version != version:
        raise OperationError("检验单已更新，请重新打开后再提交。")
    return plan


def upload_plan(step_id, upload, actor, trace_id):
    from .drawing_reader import DrawingError, MAX_UPLOAD_BYTES

    drawing = upload.get("drawing")
    if drawing and drawing.size > MAX_UPLOAD_BYTES:
        raise DrawingError("图纸文件大小上限为 12 MB。")
    data = drawing.read(MAX_UPLOAD_BYTES + 1) if drawing else sample_drawing()
    preview, mode, candidates = read_drawing(data)
    with transaction.atomic():
        step, order = _locked_step(step_id)
        plan = FirstArticlePlan.objects.filter(step=step).first()
        if plan and plan.status != FirstArticlePlan.Status.DRAFT:
            raise OperationError("已确认的检验单已锁定图纸版本。")
        old_preview = plan.preview if plan else None
        plan = plan or FirstArticlePlan(step=step, version=0)
        plan.version += 1
        plan.drawing_name = drawing.name if drawing else "A-01-演示轴件.pdf"
        plan.drawing_revision = upload.get("revision") or ("" if drawing else "A")
        plan.drawing_sha256 = sha256(data).hexdigest()
        plan.recognition_mode = mode
        plan.candidates = candidates
        plan.preview.save(f"{step.id}-{uuid4().hex}.png", ContentFile(preview), save=False)
        try:
            plan.save()
            record_event(
                work_order=order, aggregate_type="operation_step", aggregate_id=step.id,
                event_type="first_article.drawing", summary=f"已关联首件图纸 {plan.drawing_name}",
                actor=actor, trace_id=trace_id,
            )
        except Exception:
            plan.preview.delete(save=False)
            raise
        if old_preview:
            transaction.on_commit(lambda: old_preview.delete(save=False))
    return step


@transaction.atomic
def confirm_plan(step_id, review, actor, trace_id):
    step, order = _locked_step(step_id)
    plan = _require_plan(step, review["version"])
    if plan.status != FirstArticlePlan.Status.DRAFT:
        raise OperationError("这份检验单已确认。")
    candidate_ids = {item["id"] for item in plan.candidates}
    sources = [row["candidate_id"] for row in review["dimensions"] if row.get("candidate_id") is not None]
    if len(set(sources)) != len(sources) or not set(sources) <= candidate_ids:
        raise OperationError("存在重复或无效的图纸标注。")
    plan.dimensions = [
        {
            "id": index, "candidate_id": row.get("candidate_id"), "label": row["label"],
            **{key: str(row[key]) for key in ("nominal", "lower", "upper")},
        }
        for index, row in enumerate(review["dimensions"], 1)
    ]
    plan.confirmed_by = actor
    plan.status = FirstArticlePlan.Status.READY
    plan.version += 1
    plan.save(update_fields=["dimensions", "confirmed_by", "status", "version", "updated_at"])
    record_event(
        work_order=order, aggregate_type="operation_step", aggregate_id=step.id,
        event_type="first_article.confirmed", summary=f"已确认 {len(plan.dimensions)} 项首件检验尺寸",
        actor=actor, trace_id=trace_id,
    )
    return step


@transaction.atomic
def submit_measurement(step_id, submission, actor, trace_id):
    step, order = _locked_step(step_id)
    plan = _require_plan(step, submission["version"])
    if plan.attempts.filter(request_id=submission["request_id"]).exists():
        return step
    if step.status != OperationStep.Status.IN_PROGRESS or order.status == WorkOrder.Status.BLOCKED:
        raise OperationError("请先开始加工工序，再录入首件实测值。")
    if plan.status not in {FirstArticlePlan.Status.READY, FirstArticlePlan.Status.FAIL}:
        raise OperationError("只有待测量或待复测的首件检验单可以提交。")
    values = {row["id"]: row["measured"] for row in submission["measurements"]}
    if len(values) != len(submission["measurements"]) or set(values) != {row["id"] for row in plan.dimensions}:
        raise OperationError("请为全部已确认尺寸各填写一个实测值。")
    results = []
    for row in plan.dimensions:
        measured = values[row["id"]]
        low, high = Decimal(row["lower"]), Decimal(row["upper"])
        deviation = measured - min(high, max(low, measured))
        results.append({
            "id": row["id"], "measured": str(measured),
            "status": "pass" if deviation == 0 else "fail",
            "deviation": str(deviation),
        })
    passed = all(row["status"] == "pass" for row in results)
    attempt = FirstArticleAttempt.objects.create(
        plan=plan, request_id=submission["request_id"], results=results, passed=passed, actor=actor,
    )
    plan.status = FirstArticlePlan.Status.PASS if passed else FirstArticlePlan.Status.FAIL
    plan.save(update_fields=["status", "updated_at"])
    record_event(
        work_order=order, aggregate_type="operation_step", aggregate_id=step.id,
        event_type="first_article.passed" if passed else "first_article.failed",
        summary="首件合格，已放行加工" if passed else "首件尺寸超差，等待复测",
        payload={"attempt_id": attempt.id},
        actor=actor, trace_id=trace_id,
    )
    return step
