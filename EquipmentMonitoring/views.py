from __future__ import annotations

import json

import pandas as pd
from django.db.models import Avg, Count
from django.utils import timezone
from rest_framework import mixins, status, viewsets
from rest_framework.decorators import action
from rest_framework.parsers import FormParser, JSONParser, MultiPartParser
from rest_framework.response import Response
from rest_framework.views import APIView

from .models import EquipmentDiagnosisRecord, Tool, ToolChangeRecord
from .serializers import (
    EquipmentDiagnosisRecordListSerializer,
    EquipmentDiagnosisRecordSerializer,
    ToolSerializer,
    ToolChangeRecordSerializer,
)
from .services_tool import (ToolError, complete_change, create_change_task, create_return_task,
                            recommend, sync_from_diagnosis)
from .services import (
    EquipmentMonitoringError,
    available_datasets,
    diagnose_equipment,
    generate_demo_series,
    get_model_bundle,
    load_dataset_records,
)


def _records_from_request(request) -> tuple[list[dict], str, str]:
    upload = request.FILES.get("file") or request.FILES.get("csv")
    if upload is not None:
        try:
            frame = pd.read_csv(upload)
        except Exception as exc:  # pragma: no cover - pandas 具体异常类型随版本变化
            raise EquipmentMonitoringError(f"CSV 读取失败：{exc}") from exc
        return (frame.to_dict(orient="records"),
                EquipmentDiagnosisRecord.Source.UPLOAD, "synthetic")

    raw_records = request.data.get("records")
    if raw_records is not None:
        if isinstance(raw_records, str):
            try:
                raw_records = json.loads(raw_records)
            except ValueError as exc:
                raise EquipmentMonitoringError("records 必须是 JSON 数组。") from exc
        if not isinstance(raw_records, list):
            raise EquipmentMonitoringError("records 必须是数组。")
        return raw_records, EquipmentDiagnosisRecord.Source.MANUAL, "synthetic"

    dataset = str(request.data.get("dataset") or "").strip()
    if dataset:
        # 样本数在 services 里收敛到 DATASET_LIMIT_MAX，避免一次取走上万行
        return (
            load_dataset_records(dataset, limit=request.data.get("limit")),
            EquipmentDiagnosisRecord.Source.DATASET,
            dataset,
        )

    scenario = str(request.data.get("sample") or request.data.get("scenario") or "")
    if scenario:
        return (
            generate_demo_series(scenario=scenario),
            EquipmentDiagnosisRecord.Source.DATASET,
            "synthetic",
        )

    raise EquipmentMonitoringError(
        "请提供 records 数组、CSV 文件，或 sample=normal/worn/fault、dataset=ai4i_equipment。"
    )


class EquipmentOverviewView(APIView):
    def get(self, request):
        total = EquipmentDiagnosisRecord.objects.count()
        source = str(request.query_params.get("data_source") or "synthetic")
        model_type = str(request.query_params.get("model_type") or "auto")
        state_counts = {
            item["predicted_state"]: item["count"]
            for item in EquipmentDiagnosisRecord.objects.values("predicted_state").annotate(
                count=Count("id")
            )
        }
        average_confidence = (
            EquipmentDiagnosisRecord.objects.aggregate(value=Avg("confidence"))["value"] or 0
        )
        try:
            model_metrics = get_model_bundle(source, model_type=model_type)["metrics"]
        except EquipmentMonitoringError as exc:
            return Response({"detail": str(exc)}, status=status.HTTP_400_BAD_REQUEST)
        return Response(
            {
                "total": total,
                "state_counts": state_counts,
                "average_confidence": round(average_confidence, 4),
                "model_metrics": model_metrics,
                "available_datasets": available_datasets(),
                "recent_records": EquipmentDiagnosisRecordListSerializer(
                    EquipmentDiagnosisRecord.objects.all()[:8],
                    many=True,
                ).data,
            }
        )


class EquipmentDatasetView(APIView):
    """列出 datasets/equipment 下的真实数据集（来源、规模、标签分布）。"""

    def get(self, request):
        return Response(
            {
                "datasets": available_datasets(),
                "hint": "在 /api/equipment/sample/?dataset=<name>&limit=200 取样本，或给 /api/equipment/diagnose/ 传 dataset 与 data_source。",
            }
        )


class EquipmentSampleView(APIView):
    def get(self, request):
        dataset = str(request.query_params.get("dataset") or "").strip()
        if dataset:
            try:
                series = load_dataset_records(
                    dataset, limit=request.query_params.get("limit")
                )
            except EquipmentMonitoringError as exc:
                return Response({"detail": str(exc)}, status=status.HTTP_400_BAD_REQUEST)
            source = next(
                (item["source"] for item in available_datasets() if item["name"] == dataset),
                "本地数据集",
            )
            return Response(
                {
                    "dataset": dataset,
                    "source": source,
                    "sample_count": len(series),
                    "series": series,
                    "hint": "真实数据集样本；可直接提交到 /api/equipment/diagnose/ 的 records 字段（建议同时传 data_source）。",
                }
            )

        scenario = str(request.query_params.get("scenario", "worn"))
        series = generate_demo_series(scenario=scenario)
        return Response(
            {
                "scenario": scenario,
                "sample_count": len(series),
                "series": series,
                "hint": "可直接将该序列提交到 /api/equipment/diagnose/ 的 records 字段。",
            }
        )


class EquipmentModelView(APIView):
    def get(self, request):
        source = str(request.query_params.get("data_source") or "synthetic")
        model_type = str(request.query_params.get("model_type") or "auto")
        use_smote = str(request.query_params.get("use_smote") or "0") not in {"0", "false", "no"}
        try:
            bundle = get_model_bundle(source, model_type=model_type, use_smote=use_smote)
        except EquipmentMonitoringError as exc:
            return Response({"detail": str(exc)}, status=status.HTTP_400_BAD_REQUEST)
        return Response(
            {
                "algorithm": bundle["algorithm"],
                "model_type": bundle["model_type"],
                "data_source": source,
                "features": bundle["features"],
                "feature_importance": bundle["feature_importance"],
                "metrics": bundle["metrics"],
                "available_datasets": available_datasets(),
            }
        )


class EquipmentDiagnoseView(APIView):
    parser_classes = [MultiPartParser, FormParser, JSONParser]

    def post(self, request):
        try:
            records, source, data_source = _records_from_request(request)
            equipment_code = str(request.data.get("equipment_code") or "CNC-01")
            from Operations.models import WorkOrder
            from Operations.services import (
                actor_from_request,
                ensure_default_site,
                ensure_equipment,
                record_equipment_result,
                trace_id_from_request,
            )

            work_order = None
            raw_work_order = request.data.get("work_order_id")
            if raw_work_order not in (None, "", "null"):
                try:
                    work_order = WorkOrder.objects.get(pk=int(raw_work_order))
                except (TypeError, ValueError, WorkOrder.DoesNotExist) as exc:
                    raise EquipmentMonitoringError("关联工单不存在。") from exc
            equipment = ensure_equipment(equipment_code, ensure_default_site())
            # 显式传入优先；否则沿用 _records_from_request 推断出的同源数据集
            data_source = str(request.data.get("data_source") or data_source)
            model_type = str(request.data.get("model_type") or "auto")
            use_smote = str(request.data.get("use_smote") or "0") not in {"0", "false", "no"}
            try:
                worn_threshold = float(request.data.get("worn_threshold") or 0.6)
            except (TypeError, ValueError):
                worn_threshold = 0.6
            # 异常告警阈值：显式传入则覆盖验证集调优值
            try:
                alert_threshold = float(request.data["alert_threshold"])
                if not 0.0 < alert_threshold < 1.0:
                    alert_threshold = None
            except (KeyError, TypeError, ValueError):
                alert_threshold = None
            result = diagnose_equipment(
                records,
                equipment_code=equipment_code,
                data_source=data_source,
                model_type=model_type,
                use_smote=use_smote,
                worn_threshold=worn_threshold,
                alert_threshold=alert_threshold,
            )
        except EquipmentMonitoringError as exc:
            return Response({"detail": str(exc)}, status=status.HTTP_400_BAD_REQUEST)

        record = EquipmentDiagnosisRecord.objects.create(
            equipment_code=equipment_code,
            equipment=equipment,
            work_order=work_order,
            source=source,
            sample_count=result["sample_count"],
            predicted_state=result["predicted_state"],
            confidence=result["confidence"],
            state_counts=result["state_distribution"],
            rule_alerts=result["rule_alerts"],
            features_summary=result["feature_summary"],
            series=result["series"],
            model_metrics=result["model_metrics"],
        )
        record_equipment_result(
            record,
            actor=actor_from_request(request),
            trace_id=trace_id_from_request(request),
        )
        # 换刀闭环第一环：诊断出的磨损写回在机刀具，供「刀具与换刀」判断
        tool_updates = sync_from_diagnosis(
            equipment, result.get("feature_summary"), result.get("series")
        )
        return Response(
            {
                "success": True,
                "record_id": record.id,
                "work_order_id": work_order.id if work_order else None,
                "work_order_no": work_order.order_no if work_order else "",
                "tool_updates": tool_updates,
                **result,
            }
        )


class EquipmentRecordViewSet(
    mixins.ListModelMixin,
    mixins.RetrieveModelMixin,
    mixins.DestroyModelMixin,
    viewsets.GenericViewSet,
):
    queryset = EquipmentDiagnosisRecord.objects.all()
    serializer_class = EquipmentDiagnosisRecordSerializer
    ordering_fields = ["created_at", "confidence", "sample_count"]

    def get_serializer_class(self):
        # 列表接口不返回完整采样序列：一条上万行的记录会把分页响应撑到上百 MB
        if self.action == "list":
            return EquipmentDiagnosisRecordListSerializer
        return EquipmentDiagnosisRecordSerializer

    def get_queryset(self):
        queryset = EquipmentDiagnosisRecord.objects.select_related(
            "equipment", "work_order"
        ).all()
        for field in ("equipment_code", "predicted_state", "source"):
            value = self.request.query_params.get(field)
            if value:
                queryset = queryset.filter(**{field: value})
        work_order = self.request.query_params.get("work_order")
        if work_order:
            queryset = queryset.filter(work_order_id=work_order)
        return queryset

class ToolViewSet(viewsets.ModelViewSet):
    """刀具档案 + 换刀闭环动作。"""

    serializer_class = ToolSerializer
    queryset = Tool.objects.select_related("equipment").all()

    def get_queryset(self):
        queryset = super().get_queryset()
        equipment = self.request.query_params.get("equipment")
        if equipment:
            queryset = queryset.filter(equipment_id=equipment)
        state = self.request.query_params.get("status")
        if state:
            queryset = queryset.filter(status=state)
        return queryset

    @action(detail=True, methods=["post"])
    def advice(self, request, pk=None):
        tool = self.get_object()
        try:
            payload = recommend(tool, request.data.get("next_task_minutes", 90))
        except ToolError as exc:
            return Response({"detail": str(exc)}, status=status.HTTP_400_BAD_REQUEST)
        data = ToolSerializer(tool).data
        return Response({"tool": data, **payload, "generated_at": timezone.now().isoformat()})

    @action(detail=True, methods=["post"], url_path="dispatch")
    def dispatch_task(self, request, pk=None):
        tool = self.get_object()
        try:
            task, record = create_change_task(
                tool,
                actor=str(request.data.get("actor") or "operator"),
                notes=str(request.data.get("notes") or ""),
                work_order_id=request.data.get("work_order_id"),
            )
        except ToolError as exc:
            return Response({"detail": str(exc)}, status=status.HTTP_400_BAD_REQUEST)
        from SchedulingDecision.serializers import TransportTaskSerializer

        return Response(
            {
                "tool": ToolSerializer(tool).data,
                "task": TransportTaskSerializer(task, context={"request": request}).data,
                "record": ToolChangeRecordSerializer(record).data,
                "detail": "已生成新刀配送任务，可在调度中心派车",
            },
            status=status.HTTP_201_CREATED,
        )

    @action(detail=True, methods=["post"])
    def change(self, request, pk=None):
        tool = self.get_object()
        record = complete_change(tool, actor=str(request.data.get("actor") or "operator"))
        return Response(
            {
                "record": ToolChangeRecordSerializer(record).data if record else None,
                "tools": ToolSerializer(
                    Tool.objects.filter(code__in=[
                        record.old_tool.code if record and record.old_tool else "",
                        record.new_tool.code if record and record.new_tool else "",
                    ]), many=True
                ).data,
                "detail": "换刀完成：旧刀下机，新刀装上",
            }
        )


class ToolChangeRecordViewSet(viewsets.ReadOnlyModelViewSet):
    """换刀记录：谁、何时、旧刀磨损、新旧刀编号、物流任务号。"""

    serializer_class = ToolChangeRecordSerializer
    queryset = ToolChangeRecord.objects.select_related(
        "equipment", "old_tool", "new_tool", "work_order", "change_task", "return_task"
    ).all()

    @action(detail=True, methods=["post"], url_path="return")
    def return_tool(self, request, pk=None):
        record = self.get_object()
        try:
            task = create_return_task(record, actor=str(request.data.get("actor") or "operator"))
        except ToolError as exc:
            return Response({"detail": str(exc)}, status=status.HTTP_400_BAD_REQUEST)
        from SchedulingDecision.serializers import TransportTaskSerializer

        return Response(
            {
                "record": ToolChangeRecordSerializer(record).data,
                "task": TransportTaskSerializer(task, context={"request": request}).data,
                "detail": "已生成旧刀回收任务",
            },
            status=status.HTTP_201_CREATED,
        )
