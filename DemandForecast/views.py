from __future__ import annotations

import json
from hashlib import sha256

import pandas as pd
from django.core.cache import cache
from django.db.models import Avg, Sum
from rest_framework import mixins, status, viewsets
from rest_framework.parsers import FormParser, JSONParser, MultiPartParser
from rest_framework.response import Response
from rest_framework.views import APIView

from .models import DemandForecastRun
from .serializers import DemandForecastRunSerializer
from .services import (
    ALL_MODELS,
    MODEL_LABELS,
    SYNTHETIC_SERIES,
    DemandForecastError,
    available_series,
    forecast_demand,
    generate_order_series,
    load_series,
)


def _history_from_request(request) -> tuple[list[dict], str, str | None]:
    upload = request.FILES.get("file") or request.FILES.get("csv")
    if upload is not None:
        frame = None
        last_exc = None
        for enc in ("utf-8-sig", "gbk", "utf-8", "latin-1"):
            try:
                upload.seek(0)
                frame = pd.read_csv(upload, encoding=enc)
                break
            except Exception as exc:  # noqa: BLE001
                last_exc = exc
        if frame is None:
            raise DemandForecastError(f"CSV 读取失败：{last_exc}")
        return frame.to_dict(orient="records"), DemandForecastRun.Source.UPLOAD, None

    raw_history = request.data.get("history")
    if raw_history is not None:
        if isinstance(raw_history, str):
            try:
                raw_history = json.loads(raw_history)
            except ValueError as exc:
                raise DemandForecastError("history 必须是 JSON 数组。") from exc
        if not isinstance(raw_history, list):
            raise DemandForecastError("history 必须是数组。")
        return raw_history, DemandForecastRun.Source.MANUAL, None

    series_name = str(
        request.data.get("series") or request.query_params.get("series") or ""
    ).strip() or SYNTHETIC_SERIES
    if series_name.lower().endswith(".csv"):
        series_name = series_name[:-4]
    return load_series(series_name), DemandForecastRun.Source.DATASET, series_name


class ForecastOverviewView(APIView):
    def get(self, request):
        total = DemandForecastRun.objects.count()
        average_mape = DemandForecastRun.objects.aggregate(value=Avg("mape"))["value"] or 0
        predicted_total = (
            DemandForecastRun.objects.aggregate(value=Sum("predicted_total"))["value"] or 0
        )
        return Response(
            {
                "total": total,
                "average_mape": round(average_mape, 4),
                "predicted_total": round(predicted_total, 2),
                "available_models": [
                    {"value": "auto", "label": "自动选择"},
                    *[
                        {"value": name, "label": MODEL_LABELS[name]}
                        for name in ALL_MODELS
                    ],
                ],
                "available_series": available_series(),
                "recent_runs": DemandForecastRunSerializer(
                    DemandForecastRun.objects.all()[:8],
                    many=True,
                ).data,
            }
        )


class ForecastSeriesView(APIView):
    """列出内置合成序列和可用的刀具订单 CSV。"""

    def get(self, request):
        return Response(
            {
                "series": available_series(),
                "hint": "用 /api/forecast/sample/?series=<name> 查看数据，或在 /api/forecast/predict/ 里传 series=<name> 直接预测。",
            }
        )


class ForecastSampleView(APIView):
    def get(self, request):
        name = str(request.query_params.get("series") or "").strip()
        if name and name != SYNTHETIC_SERIES:
            try:
                series = load_series(name)
            except DemandForecastError as exc:
                return Response({"detail": str(exc)}, status=status.HTTP_400_BAD_REQUEST)
            source = next(
                (item["source"] for item in available_series() if item["name"] == name),
                "本地数据集",
            )
            return Response(
                {
                    "series_name": name,
                    "source": source,
                    "days": len(series),
                    "series": series,
                    "hint": "真实数据集序列；可作为 history 提交，或直接给 /api/forecast/predict/ 传 series 参数。",
                }
            )

        days = int(request.query_params.get("days", 240))
        series = generate_order_series(days=days)
        return Response(
            {
                "series_name": SYNTHETIC_SERIES,
                "days": len(series),
                "series": series,
                "hint": "内置合成刀具订单演示序列；可将该序列作为 history 字段提交到 /api/forecast/predict/。",
            }
        )


class ForecastPredictView(APIView):
    parser_classes = [MultiPartParser, FormParser, JSONParser]

    def post(self, request):
        try:
            history, source, series_name = _history_from_request(request)
            horizon = int(request.data.get("horizon", 14))
            model = str(request.data.get("model") or "auto")
            if series_name is None:
                result = forecast_demand(history, horizon=horizon, model=model)
            else:
                # Include the dataset contents so replacing a CSV invalidates the result.
                cache_input = json.dumps([series_name, history, horizon, model])
                cache_key = "forecast:v3:" + sha256(cache_input.encode("utf-8")).hexdigest()
                result = cache.get(cache_key)
                if result is None:
                    result = forecast_demand(history, horizon=horizon, model=model)
                    cache.set(cache_key, result, timeout=3600)
        except (DemandForecastError, TypeError, ValueError) as exc:
            return Response({"detail": str(exc)}, status=status.HTTP_400_BAD_REQUEST)

        metrics = result["metrics"]
        record = DemandForecastRun.objects.create(
            model_name=(
                model
                if model in {choice[0] for choice in DemandForecastRun.ModelName.choices}
                else DemandForecastRun.ModelName.AUTO
            ),
            selected_model=result["selected_model"],
            source=source,
            horizon=result["horizon"],
            history_count=result["history_count"],
            predicted_total=result["predicted_total"],
            mae=metrics["mae"],
            rmse=metrics["rmse"],
            mape=metrics["mape"],
            history=result["history"],
            forecast=result["forecast"],
            metrics=result["candidate_metrics"],
        )
        return Response({"success": True, "record_id": record.id, "series_name": series_name, **result})


class ForecastRunViewSet(
    mixins.ListModelMixin,
    mixins.RetrieveModelMixin,
    mixins.DestroyModelMixin,
    viewsets.GenericViewSet,
):
    queryset = DemandForecastRun.objects.all()
    serializer_class = DemandForecastRunSerializer
    ordering_fields = ["created_at", "mape", "predicted_total"]

    def get_queryset(self):
        queryset = DemandForecastRun.objects.all()
        model = self.request.query_params.get("selected_model")
        if model:
            queryset = queryset.filter(selected_model=model)
        return queryset

    def destroy(self, request, *args, **kwargs):
        run = self.get_object()
        if run.production_plans.exists():
            return Response(
                {"detail": "该预测记录已生成生产计划，不能删除；请先取消并清理相关计划。"},
                status=status.HTTP_400_BAD_REQUEST,
            )
        return super().destroy(request, *args, **kwargs)
