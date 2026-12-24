from __future__ import annotations

import hashlib
import multiprocessing
import threading
import warnings
from concurrent.futures import ProcessPoolExecutor
from functools import lru_cache
from math import sqrt
from pathlib import Path
from typing import Iterable

import numpy as np
import pandas as pd
from statsmodels.tsa.holtwinters import ExponentialSmoothing

from .arima import fit_arima


MODEL_LABELS = {
    "moving_average": "移动平均",
    "holt_winters": "Holt-Winters",
    "arima": "ARIMA/SARIMA",
    "lightgbm": "LightGBM（日历+滞后）",
}

ALL_MODELS = tuple(MODEL_LABELS)
RANDOM_SEED = 42
BACKTEST_FOLDS = 3
MIN_TRAIN_POINTS = 20
SYNTHETIC_SERIES = "synthetic"
STORE_ITEM_SALES_SERIES = "store_item_sales_daily"
OLIST_ORDERS_SERIES = "olist_orders_daily"


LIGHTGBM_PARAM_CANDIDATES = (
    (700, 0.04, 31),
    (250, 0.04, 31),
    (400, 0.03, 31),
    (500, 0.06, 15),
    (600, 0.04, 15),
)

# Small in-process cache: the same series/horizon/model is requested repeatedly
# from the forecast page, and long series take seconds to backtest.
_FORECAST_CACHE: dict[str, dict] = {}
_FORECAST_CACHE_LOCK = threading.Lock()
_FORECAST_CACHE_MAX = 16
# Tests patch this off so in-process mocks reach the model evaluators.
_FORECAST_USE_PROCESSES = True


def _forecast_cache_key(values: np.ndarray, dates: pd.DatetimeIndex, horizon: int, model: str) -> str:
    digest = hashlib.sha1()
    digest.update(np.ascontiguousarray(values, dtype=np.float64).tobytes())
    digest.update(dates.asi8.tobytes())
    digest.update(f"|{horizon}|{model}|{BACKTEST_FOLDS}|{MIN_TRAIN_POINTS}".encode())
    return digest.hexdigest()


class DemandForecastError(ValueError):
    """订单预测输入或计算异常。"""


def generate_order_series(days: int = 240, seed: int = RANDOM_SEED) -> list[dict]:
    """生成具有趋势、周周期和随机扰动的订单序列。"""
    if days < 30:
        days = 30

    rng = np.random.default_rng(seed)
    dates = pd.date_range("2025-01-01", periods=days, freq="D")
    index = np.arange(days)
    trend = 100.0 + 0.08 * index
    weekly = 12.0 * np.sin(2.0 * np.pi * index / 7.0)
    monthly = 7.0 * np.sin(2.0 * np.pi * index / 30.0)
    weekend = np.where(dates.dayofweek >= 5, -9.0, 0.0)
    noise = rng.normal(0.0, 5.0, size=days)
    values = np.maximum(trend + weekly + monthly + weekend + noise, 1.0)

    return [
        {
            "date": dates[position].strftime("%Y-%m-%d"),
            "order_count": int(round(values[position])),
        }
        for position in range(days)
    ]


SERIES_DIR = Path(__file__).resolve().parent.parent / "datasets" / "forecast"

SERIES_SOURCES = {
    "online_retail_daily": "UCI Online Retail 真实交易按天聚合（2010-12 ~ 2011-12，541,909 条交易）",
    STORE_ITEM_SALES_SERIES: "2013–2017 年，10 家门店、50 个商品的每日总销量，单位为件",
    OLIST_ORDERS_SERIES: "Olist 巴西电商平台的每日下单数，2017-02 至 2018-07",
}
SERIES_LABELS = {
    SYNTHETIC_SERIES: "内置合成刀具订单",
    "online_retail_daily": "Online Retail 刀具订单（演示）",
    STORE_ITEM_SALES_SERIES: "门店刀具订单销量",
    OLIST_ORDERS_SERIES: "Olist 真实日订单",
}

# ---- 列名别名：兼容老师给的 date/store/item/sales 格式 ----
_DATE_ALIASES = ("date", "日期", "dt", "day", "datetime", "time")
_VALUE_ALIASES = (
    "order_count", "sales", "sales_qty", "qty", "quantity", "amount",
    "order_qty", "volume", "销量", "订单量", "销量(件)",
)
_GROUP_ALIASES = ("store", "item", "sku", "product", "store_id", "item_id", "门店", "商品")


def standardize_frame(frame: pd.DataFrame) -> tuple[pd.DataFrame, dict]:
    """把任意订单 CSV 归一到 date + order_count。

    支持：
      - date, order_count                       （原格式）
      - date, sales                             （老师给的数据）
      - date, store, item, sales                （多序列 → 按 date 汇总求和）
    返回 (归一化后的 frame, 说明信息)。
    """
    frame = frame.copy()
    lower = {str(c).strip().lower(): c for c in frame.columns}

    def pick(aliases):
        for a in aliases:
            if a in lower:
                return lower[a]
        return None

    date_col = pick(_DATE_ALIASES)
    value_col = pick(_VALUE_ALIASES)
    if value_col is None:
        # 退一步：任意数值列里找名字含 count/sales/qty 的
        for c in frame.columns:
            name = str(c).lower()
            if any(k in name for k in ("count", "sales", "qty", "quantity", "amount")):
                value_col = c
                break
    if date_col is None or value_col is None:
        raise DemandForecastError(
            "订单数据需要日期列与数值列：支持 date + order_count，也支持 date + sales（含 store/item 时按天汇总）。"
        )

    group_cols = [lower[a] for a in _GROUP_ALIASES if a in lower]
    work = frame[[date_col, value_col] + group_cols].copy()
    work = work.rename(columns={date_col: "date", value_col: "order_count"})
    work["date"] = pd.to_datetime(work["date"], errors="coerce")
    work["order_count"] = pd.to_numeric(work["order_count"], errors="coerce")
    work = work.dropna(subset=["date", "order_count"])

    info = {"value_column": str(value_col), "aggregated": False, "groups": 1}
    if group_cols:
        n_groups = int(work.groupby(group_cols).ngroups) if len(work) else 0
        work = (
            work.groupby("date", as_index=False)["order_count"]
            .sum()
            .sort_values("date")
        )
        info.update({"aggregated": True, "groups": n_groups,
                     "note": f"检测到 {group_cols} → 已按日期汇总 {n_groups} 条序列"})
    return work, info


def available_series() -> list[dict]:
    """列出满足预测样本要求的命名序列。"""
    synthetic = generate_order_series()
    counts = [item["order_count"] for item in synthetic]
    series_list = [{
        "name": SYNTHETIC_SERIES,
        "label": SERIES_LABELS[SYNTHETIC_SERIES],
        "file": None,
        "points": len(synthetic),
        "start": synthetic[0]["date"],
        "end": synthetic[-1]["date"],
        "total": float(sum(counts)),
        "mean": round(float(np.mean(counts)), 2),
        "source": "内置合成演示序列",
    }]
    for path in sorted(SERIES_DIR.glob("*.csv")):
        if path.stem == SYNTHETIC_SERIES:
            continue
        try:
            frame = pd.read_csv(path)
            if not {"date", "order_count"}.issubset(frame.columns):
                continue
            frame = _normalize_history(frame)
        except (ValueError, OSError):
            continue
        values = frame["order_count"]
        series_list.append(
            {
                "name": path.stem,
                "label": SERIES_LABELS.get(path.stem, path.stem),
                "file": path.name,
                "points": int(len(frame)),
                "start": frame["date"].iloc[0].date().isoformat(),
                "end": frame["date"].iloc[-1].date().isoformat(),
                "total": float(values.sum()),
                "mean": round(float(values.mean()), 2),
                "source": SERIES_SOURCES.get(path.stem, "本地数据集"),
                "unit": "件" if path.stem == STORE_ITEM_SALES_SERIES else None,
            }
        )
    return series_list


def _resolve_series_path(name: str) -> Path:
    """把序列名解析成 datasets/forecast 下的 CSV 路径，拒绝越出目录的名字。"""
    stem = str(name or "").strip()
    if stem.lower().endswith(".csv"):
        stem = stem[:-4]
    path = (SERIES_DIR / f"{stem}.csv").resolve()
    if path.parent != SERIES_DIR.resolve() or not path.is_file():
        raise DemandForecastError(f"刀具订单序列不存在：{name}")
    return path


def load_series(name: str) -> list[dict]:
    """按名称读取内置序列，返回可直接交给 forecast_demand 的记录列表。"""
    if name == SYNTHETIC_SERIES:
        return generate_order_series()
    frame = pd.read_csv(_resolve_series_path(name))
    if not {"date", "order_count"}.issubset(frame.columns):
        raise DemandForecastError("刀具订单序列必须包含 date 与 order_count 字段。")
    normalized = _normalize_history(frame)
    return [
        {"date": row.date.strftime("%Y-%m-%d"), "order_count": round(float(row.order_count), 2)}
        for row in normalized.itertuples(index=False)
    ]


def _infer_frequency(frame: pd.DataFrame) -> tuple[str, int, int]:
    """按相邻日期间隔推断 (pandas 频率, 季节周期, 移动平均窗口)。

    日数据 → 周周期 7；周数据 → 年周期 52（样本不足退回 4）；月数据 → 年周期 12。
    """
    if len(frame) < 3:
        return "D", 7, 7
    step = float(frame["date"].diff().dt.days.dropna().median())
    if step <= 2:
        return "D", 7, 7
    if step <= 10:
        return "W", (52 if len(frame) >= 104 else 4), 4
    if 25 <= step <= 35:
        return "MS", (12 if len(frame) >= 24 else 4), 3
    if 80 <= step <= 100:
        return "QS", 4, 4
    return "D", 7, 7


def _normalize_history(history: Iterable[dict] | pd.DataFrame, meta: dict | None = None) -> pd.DataFrame:
    frame = history.copy() if isinstance(history, pd.DataFrame) else pd.DataFrame(list(history))
    if frame.empty:
        raise DemandForecastError("历史刀具订单数据不能为空。")
    # 先做列名标准化（兼容 date/sales、store/item 多序列），再校验
    frame, _info = standardize_frame(frame)
    if meta is not None:
        meta.update(_info)
    normalized = frame[["date", "order_count"]].copy()
    normalized["date"] = pd.to_datetime(normalized["date"], errors="coerce")
    normalized["order_count"] = pd.to_numeric(normalized["order_count"], errors="coerce")
    normalized = normalized.dropna().sort_values("date").drop_duplicates("date")
    if len(normalized) < 30:
        raise DemandForecastError("至少需要 30 条有效历史刀具订单数据。")
    return normalized.reset_index(drop=True)


def _moving_average_forecast(
    values: np.ndarray,
    horizon: int,
    window: int | None = None,
    seasonal_period: int = 7,
    seasonal: bool = False,
) -> np.ndarray:
    history = [float(value) for value in values]
    window = max(1, min(window or 7, len(history)))
    period = max(1, int(seasonal_period))
    result = []
    for _ in range(horizon):
        if seasonal and period > 1 and len(history) >= period:
            positions = [
                len(history) - period * step
                for step in range(1, window + 1)
                if len(history) - period * step >= 0
            ]
            forecast = (
                float(np.mean([history[position] for position in positions]))
                if positions
                else float(np.mean(history[-window:]))
            )
        else:
            forecast = float(np.mean(history[-window:]))
        result.append(forecast)
        history.append(forecast)
    return np.asarray(result, dtype=float)


def _holt_winters_forecast(
    values: np.ndarray,
    horizon: int,
    seasonal_period: int = 7,
    params: dict | None = None,
) -> np.ndarray:
    params = params or {}
    series = pd.Series(values, dtype=float)
    period = max(2, int(seasonal_period))
    trend = params.get("trend", "add")
    seasonal = params.get("seasonal", "add")
    use_seasonal = seasonal in {"add", "mul"} and len(series) >= 2 * period
    if (trend == "mul" or seasonal == "mul") and np.any(series.to_numpy() <= 0):
        raise ValueError("乘法 Holt-Winters 要求刀具订单量全部大于 0")
    with warnings.catch_warnings():
        warnings.simplefilter("ignore")
        model = ExponentialSmoothing(
            series,
            trend=trend,
            seasonal=seasonal if use_seasonal else None,
            damped_trend=bool(params.get("damped_trend", False)) if trend else False,
            seasonal_periods=period if use_seasonal else None,
            initialization_method="estimated",
        )
        fitted = model.fit(optimized=True)
        forecast = fitted.forecast(horizon)
    return np.asarray(forecast, dtype=float)


def _lightgbm_vector(
    history: np.ndarray, when: pd.Timestamp, frequency: str = "D", seasonal_period: int = 7,
) -> list[float]:
    """训练和递推共用。所有滞后与滚动窗口只读取当前期之前的数据。"""
    hist = np.asarray(history, dtype=float)
    n = len(hist)
    dow = int(when.dayofweek)
    doy = int(when.dayofyear)
    if frequency == "D":
        feats = [dow, int(when.month), doy, int(dow >= 5)]
        phases = [(dow / 7, 3), (doy / 365.25, 6)]
        lags = (1, 2, 3, 7, 14, 21, 28, 364)
        windows = (7, 28)
    else:
        phase_by_frequency = {"W": doy / 365.25, "MS": (when.month - 1) / 12, "QS": (when.quarter - 1) / 4}
        year_lag = {"W": 52, "MS": 12, "QS": 4}[frequency]
        feats = []
        phases = [(phase_by_frequency[frequency], 1)]
        lags = sorted({1, 2, 3, seasonal_period, 2 * seasonal_period, year_lag})
        windows = (min(4, seasonal_period), seasonal_period)
    for phase, harmonics in phases:
        for k in range(1, harmonics + 1):
            angle = 2 * np.pi * k * phase
            feats.extend((float(np.sin(angle)), float(np.cos(angle))))
    mean = float(hist.mean())
    for lag in lags:
        feats.append(float(hist[n - lag]) if n >= lag else mean)
    for w in dict.fromkeys(windows):
        seg = hist[max(0, n - w):n]
        feats += [float(seg.mean()), float(seg.std()), float(seg.min()), float(seg.max())]
    return feats


@lru_cache(maxsize=16)
def _lightgbm_design(values_bytes: bytes, dates_ns_bytes: bytes, frequency: str, period: int):
    """Build the holiday/lag feature matrix once per (history, frequency, period).

    Every candidate parameter set for the same rolling-origin start reuses this
    matrix; rebuilding ~1.7k feature rows 42 times was a sizable part of the
    LightGBM backtest cost.
    """
    values = np.frombuffer(values_bytes, dtype=np.float64).copy()
    dates = pd.DatetimeIndex(np.frombuffer(dates_ns_bytes, dtype="int64").copy())
    start = min(365, max(0, len(values) // 3))
    if len(values) - start < 60:
        raise ValueError("LightGBM 可用训练样本不足 60 条")
    X = np.asarray([
        _lightgbm_vector(values[:i], dates[i], frequency, period) for i in range(start, len(values))
    ], float)
    return X, values[start:].copy()


def _lightgbm_forecast(
    values: np.ndarray,
    horizon: int,
    dates=None,
    params: dict | None = None,
    future_dates=None,
    seasonal_period: int | None = None,
) -> np.ndarray:
    """LightGBM 递推多步预测，每预测一期就将预测值并入历史。"""
    import lightgbm as lgb

    values = np.ascontiguousarray(values, dtype=np.float64)
    if dates is None:
        dates = pd.date_range("2000-01-01", periods=len(values), freq="D")
    dates = pd.DatetimeIndex(dates)
    frequency, inferred_period, _ = _infer_frequency(pd.DataFrame({"date": dates}))
    period = seasonal_period or inferred_period
    X, y = _lightgbm_design(values.tobytes(), dates.asi8.tobytes(), frequency, period)
    model_params = {
        "n_estimators": 700,
        "learning_rate": 0.04,
        "num_leaves": 31,
        "min_child_samples": 20,
        "subsample": 0.9,
        "colsample_bytree": 0.9,
        "random_state": RANDOM_SEED,
        "verbose": -1,
        "n_jobs": 4,
    }
    model_params.update(params or {})
    model_params.setdefault("random_state", RANDOM_SEED)
    model_params.setdefault("verbose", -1)
    model_params.setdefault("n_jobs", 4)
    model = lgb.LGBMRegressor(**model_params)
    model.fit(X, y)

    if future_dates is None:
        date_freq = pd.infer_freq(dates) or ("7D" if frequency == "W" else frequency)
        future_dates = pd.date_range(
            dates[-1] + pd.tseries.frequencies.to_offset(date_freq),
            periods=horizon,
            freq=date_freq,
        )
    else:
        future_dates = pd.DatetimeIndex(future_dates)
        if len(future_dates) < horizon:
            raise ValueError("未来日期数量少于预测期数")
        future_dates = future_dates[:horizon]

    history = list(values)
    preds = []
    for fd in future_dates:
        feat = np.asarray([_lightgbm_vector(np.asarray(history, float), fd, frequency, period)], float)
        v = max(float(model.predict(feat)[0]), 0.0)
        preds.append(v)
        history.append(v)
    return np.asarray(preds, dtype=float)


def _model_parameter_candidates(
    model_name: str,
    seasonal_period: int,
    frequency: str,
    value_count: int,
    values: np.ndarray,
) -> list[dict]:
    """按时间序列频率和样本量生成各模型的调参候选。"""
    period = max(1, int(seasonal_period))
    if model_name == "moving_average":
        windows = {1, 2, 3, 5}
        if period > 1:
            windows.update({period, 2 * period})
        if frequency == "D":
            windows.add(14)
        candidates = [
            {"window": int(window), "seasonal": False}
            for window in sorted(windows)
        ]
        if period > 1 and value_count >= 2 * period:
            for window in (1, 2, 3, 4, 6):
                candidates.append({"window": window, "seasonal": True})
        return candidates

    if model_name == "holt_winters":
        trends = [None, "add"]
        seasonals = [None, "add"]
        if np.all(values > 0):
            trends.append("mul")
            seasonals.append("mul")
        if value_count < 2 * period:
            seasonals = [None]
        # Damped-trend fits rarely win on the short seasonal windows used here,
        # so keep only the undamped variants (cuts 15 candidates down to 9).
        candidates = []
        for trend in trends:
            for seasonal in seasonals:
                candidates.append(
                    {"trend": trend, "seasonal": seasonal, "damped_trend": False}
                )
        return candidates

    if model_name == "lightgbm":
        return [
            {"n_estimators": trees, "learning_rate": rate, "num_leaves": leaves}
            for trees, rate, leaves in LIGHTGBM_PARAM_CANDIDATES
        ]

    raise DemandForecastError(f"未知预测模型：{model_name}")


def _parameter_label(model_name: str, params: dict, seasonal_period: int) -> str:
    """把调参结果转换成前端可直接展示的简短文本。"""
    if model_name == "moving_average":
        mode = "同相位季节移动平均" if params.get("seasonal") else "简单移动平均"
        return f"{mode}，窗口 {params.get('window')} 期"
    if model_name == "holt_winters":
        trend_labels = {None: "无", "add": "加法", "mul": "乘法"}
        seasonal_labels = {None: "无", "add": "加法", "mul": "乘法"}
        damped = "是" if params.get("damped_trend") else "否"
        return (
            f"趋势={trend_labels.get(params.get('trend'), params.get('trend'))}，"
            f"季节={seasonal_labels.get(params.get('seasonal'), params.get('seasonal'))}，"
            f"周期={seasonal_period}，阻尼={damped}"
        )
    if model_name == "arima":
        order = tuple(params.get("order", (0, 0, 0)))
        seasonal_order = tuple(params.get("seasonal_order", (0, 0, 0, 0)))
        if any(seasonal_order):
            return (
                f"SARIMA{order} × {seasonal_order}"
            )
        return f"ARIMA{order}"
    if model_name == "lightgbm":
        return (
            f"树={params.get('n_estimators')}，"
            f"学习率={params.get('learning_rate')}，"
            f"叶节点={params.get('num_leaves')}"
        )
    return str(params)


def _fit_forecast(
    model_name: str,
    values: np.ndarray,
    horizon: int,
    seasonal_period: int = 7,
    ma_window: int | None = None,
    dates=None,
    future_dates=None,
    params: dict | None = None,
) -> np.ndarray:
    params = params or {}
    if model_name == "moving_average":
        return _moving_average_forecast(
            values,
            horizon,
            params.get("window", ma_window),
            seasonal_period,
            bool(params.get("seasonal", False)),
        )
    if model_name == "holt_winters":
        return _holt_winters_forecast(values, horizon, seasonal_period, params)
    if model_name == "lightgbm":
        return _lightgbm_forecast(
            values,
            horizon,
            dates,
            params,
            future_dates=future_dates,
            seasonal_period=seasonal_period,
        )
    raise DemandForecastError(f"未知预测模型：{model_name}")


def _metrics(actual: np.ndarray, predicted: np.ndarray) -> dict:
    error = actual - predicted
    mae = float(np.mean(np.abs(error)))
    rmse = float(sqrt(np.mean(error**2)))
    nonzero = actual != 0
    absolute_demand = float(np.abs(actual).sum())
    mape = (
        float(np.mean(np.abs(error[nonzero] / actual[nonzero])) * 100.0)
        if np.any(nonzero)
        else 0.0
    )
    return {
        "mae": round(mae, 4),
        "rmse": round(rmse, 4),
        "mape": round(mape, 4),
        "wape": round(float(np.abs(error).sum()) * 100.0 / absolute_demand, 4) if absolute_demand else None,
        "mean_bias": round(float(-np.mean(error)), 4),
    }


def _tune_model(
    model_name: str,
    starts: list[int],
    values: np.ndarray,
    period: int,
    frequency: str,
    horizon: int,
    predict,
) -> tuple[dict, dict]:
    train = values[:starts[0]]
    candidates = _model_parameter_candidates(model_name, period, frequency, len(train), train)
    actual = values[starts[0]:starts[-1] + horizon]
    best_params = best_metrics = None
    last_error = None
    for params in candidates:
        predictions = []
        squared_errors = np.zeros_like(actual)
        try:
            for index, start in enumerate(starts):
                prediction = predict(start, params)
                predictions.append(prediction)
                window = slice(index * horizon, (index + 1) * horizon)
                squared_errors[window] = (actual[window] - prediction) ** 2
                # Unscored windows can only add error. Keep ties for the MAPE comparison.
                if best_metrics is not None and (
                    round(sqrt(np.mean(squared_errors)), 4) > best_metrics["rmse"]
                ):
                    break
            else:
                score = _metrics(actual, np.concatenate(predictions))
                if best_metrics is None or _rank(score) < _rank(best_metrics):
                    best_params, best_metrics = params, score
        except (ValueError, RuntimeError, ImportError, np.linalg.LinAlgError) as exc:
            last_error = exc
    if best_params is None:
        raise DemandForecastError(str(last_error or "没有可用的候选参数"))
    return best_params, best_metrics


def _rank(metrics: dict) -> tuple[float, float]:
    return metrics["rmse"], metrics["mape"]


def _evaluate_model(
    model_name: str,
    values: np.ndarray,
    dates: pd.DatetimeIndex,
    horizon: int,
    frequency: str,
    period: int,
    ma_window: int,
) -> dict:
    starts = list(range(len(values) - 2 * BACKTEST_FOLDS * horizon, len(values), horizon))
    cache = {}

    def predict(start, params):
        key = start, tuple(
            (name, tuple(value) if isinstance(value, list) else value)
            for name, value in sorted(params.items())
        )
        if key not in cache:
            stop = start + horizon
            try:
                cache[key] = _checked_prediction(
                    model_name, values[:start], dates[:start], dates[start:stop],
                    period, ma_window, params,
                )
            except (ValueError, RuntimeError, ImportError, np.linalg.LinAlgError) as exc:
                cache[key] = str(exc)
        if isinstance(cache[key], str):
            raise DemandForecastError(cache[key])
        return cache[key]

    score_starts = starts[BACKTEST_FOLDS:]
    fold_metrics = []
    predictions = []
    for index, start in enumerate(score_starts):
        # Tune only on three validation windows that end before this forecast begins.
        params, _ = _tune_model(
            model_name, starts[index:index + BACKTEST_FOLDS], values, period, frequency, horizon, predict,
        )
        stop = start + horizon
        prediction = predict(start, params)
        predictions.append(prediction)
        fold_metrics.append({
            "start": dates[start].date().isoformat(),
            "end": dates[stop - 1].date().isoformat(),
            "params": params,
            **_metrics(values[start:stop], prediction),
        })

    # For future forecasts, every observed window is available for tuning.
    params, tuning_metrics = _tune_model(
        model_name, score_starts, values, period, frequency, horizon, predict,
    )
    return {
        **_metrics(values[score_starts[0]:], np.concatenate(predictions)),
        "params": params,
        "param_label": _parameter_label(model_name, params, period),
        "tuning_metrics": tuning_metrics,
        "fold_metrics": fold_metrics,
    }


def _checked_prediction(
    model_name: str,
    values: np.ndarray,
    dates: pd.DatetimeIndex,
    target_dates: pd.DatetimeIndex,
    period: int,
    ma_window: int,
    params: dict,
) -> np.ndarray:
    forecast = _fit_forecast(
        model_name, values, len(target_dates), period, ma_window, dates, target_dates, params,
    )
    if len(forecast) != len(target_dates) or not np.all(np.isfinite(forecast)):
        raise DemandForecastError("预测长度不符或包含非有限值")
    return np.maximum(forecast, 0.0)


def _evaluate_arima(values, dates, validation_horizon, horizon, period):
    """Score three rolling forecasts and diagnose a separate full-history fit."""
    frequency = pd.infer_freq(dates)
    if frequency is None:
        raise DemandForecastError("ARIMA 需要等间隔日期，请按固定日、周或月频率整理序列，补齐缺期后重试。")
    offset = pd.tseries.frequencies.to_offset(frequency)
    if isinstance(offset, pd.offsets.BusinessDay):
        period = 5

    start = len(values) - BACKTEST_FOLDS * validation_horizon
    predictions = []
    fold_metrics = []
    # Select the ARIMA order once on the first training window, then reuse it for
    # the remaining folds and the final forecast (rolling-origin with fixed
    # hyperparameters). Re-searching 21 SARIMAX orders on every fold dominated the
    # long-series runtime.
    selected_params = None
    for index in range(start, len(values), validation_horizon):
        end = index + validation_horizon
        prediction, params, diagnostics = fit_arima(
            values[:index], validation_horizon, period, fixed_params=selected_params,
        )
        if selected_params is None:
            selected_params = params
        predictions.append(prediction)
        fold_metrics.append({
            "start": dates[index].date().isoformat(),
            "end": dates[end - 1].date().isoformat(),
            "params": params,
            "diagnostic_status": diagnostics["status"],
            **_metrics(values[index:end], prediction),
        })

    prediction, params, diagnostics = fit_arima(
        values, horizon, period, fixed_params=selected_params,
    )
    diagnostics["frequency"] = frequency
    future_dates = pd.date_range(start=dates[-1] + offset, periods=horizon, freq=offset)
    metrics = {
        **_metrics(values[start:], np.concatenate(predictions)),
        "params": params,
        "param_label": _parameter_label("arima", params, period),
        "fit_selection": "residual_diagnostics_then_aic",
        "fold_metrics": fold_metrics,
        "diagnostics": diagnostics,
    }
    return metrics, prediction, future_dates, period


def _evaluate_candidate(payload):
    """Evaluate one model family (module-level so it can run in a spawn worker)."""
    (
        name, values, dates, validation_horizon, horizon,
        frequency, seasonal_period, ma_window,
    ) = payload
    try:
        if name == "arima":
            result = _evaluate_arima(values, dates, validation_horizon, horizon, seasonal_period)
            return name, result[0], result
        return name, _evaluate_model(
            name, values, dates, validation_horizon, frequency, seasonal_period, ma_window,
        ), None
    except (ValueError, RuntimeError, ImportError, np.linalg.LinAlgError) as exc:
        return name, {"mae": None, "rmse": None, "mape": None, "error": str(exc)}, None


def forecast_demand(
    history: Iterable[dict] | pd.DataFrame,
    horizon: int = 14,
    model: str = "auto",
) -> dict:
    """回测候选模型，选择误差最小者并预测未来订单。"""
    _meta: dict = {}
    frame = _normalize_history(history, meta=_meta)
    horizon = int(horizon)
    if horizon < 1 or horizon > 120:
        raise DemandForecastError("预测期数必须在 1 到 120 之间。")

    model = (model or "auto").strip().lower()
    if model == "holt-winters":
        model = "holt_winters"
    candidate_models = ALL_MODELS if model == "auto" else (model,)
    if any(name not in ALL_MODELS for name in candidate_models):
        raise DemandForecastError(
            "model 只能是 auto、lightgbm、moving_average、holt_winters 或 arima。"
        )

    values = frame["order_count"].to_numpy(dtype=float)
    dates = pd.DatetimeIndex(frame["date"])
    cache_key = _forecast_cache_key(values, dates, horizon, model)
    with _FORECAST_CACHE_LOCK:
        cached = _FORECAST_CACHE.get(cache_key)
    if cached is not None:
        return cached
    validation_horizon = min(horizon, (len(values) - MIN_TRAIN_POINTS) // (2 * BACKTEST_FOLDS))
    first_train_count = len(values) - 2 * BACKTEST_FOLDS * validation_horizon
    frequency, seasonal_period, ma_window = _infer_frequency(frame.iloc[:first_train_count])
    date_freq = pd.infer_freq(dates) or ("7D" if frequency == "W" else frequency)
    next_date = dates[-1] + pd.tseries.frequencies.to_offset(date_freq)
    future_dates = pd.date_range(start=next_date, periods=horizon, freq=date_freq)

    candidates = {}
    arima_result = None

    payload = [
        (name, values, dates, validation_horizon, horizon, frequency, seasonal_period, ma_window)
        for name in candidate_models
    ]
    # The four model families are independent. Run them in separate processes so a
    # long series waits for the slowest family instead of their sum; Python's GIL
    # keeps threads from helping here. Fall back to inline evaluation if process
    # creation is unavailable (e.g. a restricted deployment environment).
    if len(payload) > 1 and _FORECAST_USE_PROCESSES:
        try:
            with ProcessPoolExecutor(
                max_workers=len(payload), mp_context=multiprocessing.get_context("spawn"),
            ) as pool:
                results = list(pool.map(_evaluate_candidate, payload))
        except Exception:  # noqa: BLE001
            results = [_evaluate_candidate(item) for item in payload]
    else:
        results = [_evaluate_candidate(item) for item in payload]
    for name, metrics, arima_data in results:
        candidates[name] = metrics
        if arima_data is not None:
            arima_result = arima_data

    eligible = []
    for name, metrics in candidates.items():
        if metrics["rmse"] is None:
            continue
        if model == "auto" and name == "arima" and metrics["diagnostics"]["status"].startswith("residuals_"):
            metrics["selection_warning"] = "完整序列的残差检验未通过或无法确认，自动选型已跳过此模型。"
            continue
        eligible.append(name)
    ranked = sorted(eligible, key=lambda name: _rank(candidates[name]))
    for selected_model in ranked:
        selected_params = candidates[selected_model]["params"]
        if selected_model == "arima":
            _, future_values, future_dates, seasonal_period = arima_result
            frequency = candidates[selected_model]["diagnostics"]["frequency"]
            break
        try:
            future_values = _checked_prediction(
                selected_model, values, dates, future_dates, seasonal_period, ma_window, selected_params,
            )
            break
        except (ValueError, RuntimeError, ImportError, np.linalg.LinAlgError) as exc:
            candidates[selected_model]["error"] = str(exc)
    else:
        detail = candidates[model].get("error") if model != "auto" else None
        raise DemandForecastError(detail or "候选模型均无法完成回测和预测，请更换历史数据。")

    history_payload = [
        {
            "date": row.date.strftime("%Y-%m-%d"),
            "order_count": round(float(row.order_count), 2),
        }
        for row in frame.itertuples(index=False)
    ]
    forecast_payload = [
        {
            "date": future_dates[index].strftime("%Y-%m-%d"),
            "order_count": round(float(future_values[index]), 2),
        }
        for index in range(horizon)
    ]
    selected_metrics = candidates[selected_model]

    result = {
        "selected_model": selected_model,
        "selected_model_label": MODEL_LABELS[selected_model],
        "model_requested": model,
        "horizon": horizon,
        "history_count": len(frame),
        "frequency": frequency,
        "seasonal_period": seasonal_period,
        "ma_window": ma_window,
        "predicted_total": round(float(np.sum(future_values)), 2),
        "metrics": selected_metrics,
        "selected_params": selected_params,
        "tuning": {
            "strategy": "rolling_origin" if selected_model == "arima" else "nested_rolling_origin",
            "folds": BACKTEST_FOLDS,
            "validation_horizon": validation_horizon,
            "selection_metric": "rmse",
            "evaluation_start": dates[-BACKTEST_FOLDS * validation_horizon].date().isoformat(),
            "evaluation_end": dates[-1].date().isoformat(),
        },
        "candidate_metrics": candidates,
        "history": history_payload,
        "forecast": forecast_payload,
        "aggregation": dict(_meta),
    }
    with _FORECAST_CACHE_LOCK:
        if len(_FORECAST_CACHE) >= _FORECAST_CACHE_MAX:
            _FORECAST_CACHE.pop(next(iter(_FORECAST_CACHE)))
        _FORECAST_CACHE[cache_key] = result
    return result
