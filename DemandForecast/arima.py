"""Select and diagnose an ARIMA model using only the supplied training window."""

import warnings
from itertools import product
from threading import Lock

import numpy as np
from statsmodels.stats.diagnostic import acorr_ljungbox
from statsmodels.tsa.statespace.sarimax import SARIMAX
from statsmodels.tsa.stattools import adfuller
from threadpoolctl import threadpool_limits


ALPHA = 0.05
MAX_DIFFERENCES = 2
_blas_lock = Lock()


def _stationary_series(values):
    attempts = []
    current = values
    for d in range(MAX_DIFFERENCES + 1):
        if np.all(current == current[0]):
            attempts.append({"d": d, "status": "constant", "p_value": None})
            return current, attempts
        differences = np.diff(current)
        deterministic_trend = len(differences) >= 2 and (
            np.all(differences > 0) or np.all(differences < 0)
        )
        if deterministic_trend:
            # The fitted ARIMA uses only a constant trend, so a strictly monotonic
            # series must be differenced before selecting AR/MA orders.
            p_value = 1.0
        else:
            try:
                p_value = float(adfuller(current, autolag="AIC")[1])
            except (ValueError, np.linalg.LinAlgError):
                p_value = np.nan
        status = "unavailable"
        if np.isfinite(p_value):
            status = "stationary" if p_value <= ALPHA else "nonstationary"
        attempts.append({
            "d": d, "status": status, "p_value": p_value if np.isfinite(p_value) else None,
        })
        if status == "stationary":
            return current, attempts
        current = np.diff(current)
    raise ValueError("ARIMA 在两次差分内未能确认序列平稳，请检查趋势突变或选用其他模型。")


def _ljung_box(values, period, model_df=0):
    lag = min(2 * period if period > 1 else 10, len(values) // 5)
    if lag <= model_df or not np.all(np.isfinite(values)) or np.all(values == values[0]):
        return {"status": "unavailable", "lag": None, "p_value": None}
    p_value = float(acorr_ljungbox(values, lags=[lag], model_df=model_df)["lb_pvalue"].iloc[0])
    if not np.isfinite(p_value):
        return {"status": "unavailable", "lag": lag, "p_value": None}
    return {
        "status": "correlated" if p_value <= ALPHA else "not_rejected",
        "lag": lag,
        "p_value": p_value,
    }


def _white_noise_forecast(values, stable, d, horizon):
    prediction = np.full(horizon, np.mean(stable), dtype=float)
    for order in range(d - 1, -1, -1):
        prediction = np.diff(values, n=order)[-1] + np.cumsum(prediction)
    return prediction


def _arima_orders(nobs, d, period):
    if nobs >= 500:
        # Long series: a full 21-candidate SARIMAX grid takes seconds per fit.
        # Keep the usual p,q <= 1 candidates plus one seasonal ARMA(1,1) form,
        # which keeps the search representative (8 candidates instead of 21).
        for p, q in product(range(2), repeat=2):
            yield (p, d, q), (0, 0, 0, 0)
        if 1 < period <= 12 and nobs >= 3 * period:
            for p, q in product(range(2), repeat=2):
                yield (p, d, q), (1, 0, 1, period)
        return
    max_order = 2 if nobs >= 80 else 1
    for p, q in product(range(max_order + 1), repeat=2):
        yield (p, d, q), (0, 0, 0, 0)
    if 1 < period <= 12 and nobs >= 3 * period:
        # Keep seasonal differencing fixed at zero so all candidates use the same
        # observations and regular differencing when comparing their AIC scores.
        for p, q in product(range(2), repeat=2):
            for seasonal_p, seasonal_q in ((1, 0), (0, 1), (1, 1)):
                yield (p, d, q), (seasonal_p, 0, seasonal_q, period)


def fit_arima(values, horizon, period, fixed_params=None):
    """Return original-scale forecasts, selected orders and training diagnostics.

    ``fixed_params`` (an ``{"order": ..., "seasonal_order": ...}`` dict from a
    previous fit) skips the order search and fits only that candidate. This keeps
    rolling-origin folds cheap: the order is selected once and reused instead of
    re-running every SARIMAX candidate on each fold.
    """
    # These state-space fits use small matrices. Starting a full BLAS thread
    # team for their operations costs more than running them on one thread.
    # The limit affects the process, so concurrent fits must restore it in order.
    with _blas_lock, threadpool_limits(limits=1, user_api="blas"):
        return _fit_arima(values, horizon, period, fixed_params)


def _fit_arima(values, horizon, period, fixed_params=None):
    if not np.all(np.isfinite(values)):
        raise ValueError("ARIMA 要求刀具订单序列全部为有限数值。")

    with warnings.catch_warnings():
        warnings.simplefilter("ignore")
        stable, attempts = _stationary_series(values)
        d = attempts[-1]["d"]
        constant = attempts[-1]["status"] == "constant"
        series_test = (
            {"status": "constant", "lag": None, "p_value": None}
            if constant else _ljung_box(stable, period)
        )
        diagnostics = {
            "alpha": ALPHA,
            "stationarity": attempts,
            "series_test": series_test,
            "residual_test": None,
            "candidates_tried": 0,
            "candidates_passed": 0,
        }
        if constant or series_test["status"] == "not_rejected":
            diagnostics["status"] = "constant" if constant else "white_noise"
            params = {"order": [0, d, 0], "seasonal_order": [0, 0, 0, 0]}
            forecast = _white_noise_forecast(values, stable, d, horizon)
        else:
            def _search(orders):
                found = None
                for order, seasonal_order in orders:
                    diagnostics["candidates_tried"] += 1
                    try:
                        fitted = SARIMAX(
                            values, order=order, seasonal_order=seasonal_order,
                            trend="c" if d == 0 else "n",
                        ).fit(disp=False, maxiter=100, cov_type="none")
                        if not fitted.mle_retvals.get("converged") or not np.isfinite(fitted.aic):
                            continue
                        burn = max(fitted.loglikelihood_burn, fitted.nobs_diffuse)
                        innovations = fitted.filter_results.standardized_forecasts_error[0, burn:]
                        model_df = order[0] + order[2] + seasonal_order[0] + seasonal_order[2]
                        residual_test = _ljung_box(innovations, period, model_df)
                        passed = residual_test["status"] == "not_rejected"
                        diagnostics["candidates_passed"] += int(passed)
                        rank = (not passed, float(fitted.aic))
                        if found is None or rank < found[0]:
                            prediction = np.asarray(fitted.forecast(steps=horizon), dtype=float)
                            if len(prediction) == horizon and np.all(np.isfinite(prediction)):
                                found = (rank, order, seasonal_order, residual_test, prediction)
                    except (ValueError, RuntimeError, np.linalg.LinAlgError):
                        continue
                return found

            best = None
            if fixed_params is not None:
                fixed_order = tuple(int(v) for v in fixed_params.get("order", (0, 0, 0)))
                fixed_seasonal = tuple(
                    int(v) for v in fixed_params.get("seasonal_order", (0, 0, 0, 0))
                )
                # Only reuse an order that matches the differencing chosen above.
                if fixed_order[1] == d:
                    best = _search([(fixed_order, fixed_seasonal)])
            if best is None:
                best = _search(_arima_orders(len(stable), d, period))
            if best is None:
                raise ValueError("所有 ARIMA 候选均未收敛或无法生成有效预测。")
            rank, order, seasonal_order, residual_test, forecast = best
            diagnostics.update(
                status={
                    "not_rejected": "passed",
                    "correlated": "residuals_correlated",
                    "unavailable": "residuals_unavailable",
                }[residual_test["status"]],
                aic=rank[1],
                residual_test=residual_test,
            )
            params = {"order": list(order), "seasonal_order": list(seasonal_order)}

    if len(forecast) != horizon or not np.all(np.isfinite(forecast)):
        raise ValueError("ARIMA 预测长度不符或包含非有限值。")
    return np.maximum(forecast, 0.0), params, diagnostics
