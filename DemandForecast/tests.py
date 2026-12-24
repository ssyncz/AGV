from unittest.mock import Mock, patch

import numpy as np
import pandas as pd
from django.test import SimpleTestCase, TestCase
from rest_framework.test import APIClient

from .arima import fit_arima
from .models import DemandForecastRun
from .services import (
    _evaluate_arima, _evaluate_model, _lightgbm_vector, _metrics,
    _tune_model, forecast_demand, generate_order_series,
)


class ForecastFrequencyTests(SimpleTestCase):
    def test_monthly_features_use_twelve_period_lag(self):
        history = np.arange(60, dtype=float)
        date = pd.Timestamp("2026-01-31")
        monthly = _lightgbm_vector(history, date, "MS", 12)
        self.assertEqual(monthly[2:7], [59.0, 58.0, 57.0, 48.0, 36.0])

    def test_next_month_uses_same_end_of_month_anchor(self):
        history = pd.DataFrame({
            "date": pd.date_range("2021-01-31", periods=48, freq=pd.offsets.MonthEnd()),
            "order_count": np.arange(48) + 20,
        })
        result = forecast_demand(history, horizon=2, model="moving_average")
        self.assertEqual([row["date"] for row in result["forecast"]], ["2025-01-31", "2025-02-28"])

    def test_wape_counts_forecasts_on_zero_order_periods(self):
        metrics = _metrics(np.array([0, 10]), np.array([5, 10]))
        self.assertEqual(metrics["wape"], 50.0)
        self.assertEqual(metrics["mean_bias"], 2.5)
        self.assertIsNone(_metrics(np.zeros(2), np.ones(2))["wape"])


class ArimaWorkflowTests(SimpleTestCase):
    def test_second_difference_is_restored_to_original_scale(self):
        values = 100.0 + np.arange(120) ** 2
        prediction, params, diagnostics = fit_arima(values, 2, 1)

        self.assertEqual(params["order"], [0, 2, 0])
        self.assertEqual([step["d"] for step in diagnostics["stationarity"]], [0, 1, 2])
        self.assertEqual(diagnostics["status"], "constant")
        np.testing.assert_array_equal(prediction, 100.0 + np.arange(120, 122) ** 2)

    def test_white_noise_uses_the_mean_without_fitting_arma_terms(self):
        values = 100.0 + np.random.default_rng(17).normal(size=120)
        prediction, params, diagnostics = fit_arima(values, 2, 1)

        self.assertEqual(params["order"], [0, 0, 0])
        self.assertEqual(diagnostics["status"], "white_noise")
        self.assertEqual(diagnostics["candidates_tried"], 0)
        np.testing.assert_allclose(prediction, values.mean())

    def test_serially_correlated_series_selects_a_fit_with_clean_residuals(self):
        values = np.zeros(120)
        innovations = np.random.default_rng(42).normal(size=len(values))
        for index in range(1, len(values)):
            values[index] = 0.75 * values[index - 1] + innovations[index]

        _, params, diagnostics = fit_arima(100.0 + values, 2, 1)

        self.assertEqual(params["order"][1], 0)
        self.assertGreater(params["order"][0] + params["order"][2], 0)
        self.assertEqual(diagnostics["series_test"]["status"], "correlated")
        self.assertEqual(diagnostics["residual_test"]["status"], "not_rejected")
        self.assertGreater(diagnostics["candidates_passed"], 0)

    def test_backtests_fit_each_prefix_and_refit_on_full_history(self):
        values = np.arange(60, dtype=float)
        dates = pd.date_range("2025-01-31", periods=len(values), freq=pd.offsets.MonthEnd())

        def fit(train, horizon, period, fixed_params=None):
            return np.repeat(train[-1], horizon), {"order": [0, 1, 0]}, {"status": "white_noise"}

        with patch("DemandForecast.services.fit_arima", side_effect=fit) as predict:
            metrics, _, future_dates, _ = _evaluate_arima(values, dates, 2, 4, 12)

        self.assertEqual([len(call.args[0]) for call in predict.call_args_list], [54, 56, 58, 60])
        # The order is searched on the first window, then reused (fixed_params).
        self.assertIsNone(predict.call_args_list[0].kwargs.get("fixed_params"))
        self.assertTrue(all(call.kwargs.get("fixed_params") for call in predict.call_args_list[1:]))
        self.assertEqual(len(metrics["fold_metrics"]), 3)
        self.assertTrue(np.all(future_dates.is_month_end))

    def test_auto_excludes_arima_when_residuals_are_correlated(self):
        history = generate_order_series(days=40)
        params = {"order": [1, 0, 0]}
        metrics = {"rmse": 0.0, "mape": 0.0, "params": params, "diagnostics": {"status": "residuals_correlated", "frequency": "D"}}
        future = pd.date_range("2025-02-10", periods=2, freq="D")

        with (
            patch("DemandForecast.services.ALL_MODELS", ("arima", "moving_average")),
            patch("DemandForecast.services._FORECAST_USE_PROCESSES", False),
            patch.dict("DemandForecast.services._FORECAST_CACHE", {}, clear=True),
            patch("DemandForecast.services._evaluate_arima", return_value=(metrics, np.ones(2), future, 7)),
        ):
            result = forecast_demand(history, horizon=2)

        self.assertEqual(result["selected_model"], "moving_average")
        self.assertIn("selection_warning", result["candidate_metrics"]["arima"])


class RollingBacktestTests(SimpleTestCase):
    def test_tuning_skips_remaining_fits_only_when_rmse_cannot_tie(self):
        candidates = [{"window": window} for window in (1, 2, 3)]
        values = np.array([10.0, 10.0, 1.0, 10.0])
        predictions = {(1, 2): 2.0, (1, 3): 10.0, (2, 2): 5.0, (3, 2): 1.0, (3, 3): 11.0}

        def fit(start, params):
            return np.array([predictions[params["window"], start]])

        predict = Mock(side_effect=fit)
        with patch(
            "DemandForecast.services._model_parameter_candidates", return_value=candidates,
        ):
            params, metrics = _tune_model("moving_average", [2, 3], values, 7, "D", 1, predict)

        self.assertEqual(params, {"window": 3})
        self.assertEqual(metrics["mape"], 5.0)
        self.assertEqual(predict.call_count, 5)

    def test_scoring_windows_do_not_choose_their_own_parameters(self):
        values = np.array([1.0] * 24 + [10.0] * 6)
        dates = pd.date_range("2025-01-01", periods=len(values), freq="D")

        def constant_forecast(_model, _values, _dates, target_dates, _period, _window, params):
            return np.full(len(target_dates), params["window"])

        with (
            patch("DemandForecast.services._model_parameter_candidates",
                  return_value=[{"window": 1}, {"window": 10}]),
            patch("DemandForecast.services._checked_prediction", side_effect=constant_forecast),
        ):
            result = _evaluate_model("moving_average", values, dates, 2, "D", 7, 7)

        self.assertEqual([fold["params"]["window"] for fold in result["fold_metrics"]], [1, 1, 10])
        self.assertEqual(result["params"], {"window": 10})
        self.assertAlmostEqual(result["rmse"], 7.3485)


class ForecastServiceTests(TestCase):
    def test_sample_series(self):
        series = generate_order_series(days=120)
        self.assertEqual(len(series), 120)
        self.assertIn("date", series[0])
        self.assertIn("order_count", series[0])

    def test_moving_average_forecast(self):
        result = forecast_demand(generate_order_series(days=120), horizon=7, model="moving_average")
        self.assertEqual(result["selected_model"], "moving_average")
        self.assertEqual(len(result["forecast"]), 7)
        self.assertGreater(result["predicted_total"], 0)

    def test_auto_forecast_returns_candidate_metrics(self):
        result = forecast_demand(generate_order_series(days=120), horizon=7, model="auto")
        self.assertIn(result["selected_model"], {"moving_average", "holt_winters", "arima"})
        self.assertTrue(result["candidate_metrics"])
        self.assertEqual(
            result["tuning"]["strategy"],
            "rolling_origin" if result["selected_model"] == "arima" else "nested_rolling_origin",
        )
        winning_metrics = result["candidate_metrics"][result["selected_model"]]
        self.assertEqual(len(winning_metrics["fold_metrics"]), 3)
        self.assertEqual(winning_metrics["params"], result["selected_params"])


class ForecastApiTests(TestCase):
    def setUp(self):
        self.client = APIClient()
        self.host = {"HTTP_HOST": "localhost"}

    def test_sample_endpoint(self):
        response = self.client.get("/api/forecast/sample/?days=90", **self.host)
        self.assertEqual(response.status_code, 200)
        self.assertEqual(response.data["days"], 90)

    def test_predict_and_overview(self):
        response = self.client.post(
            "/api/forecast/predict/",
            {"horizon": 7, "model": "moving_average"},
            format="json",
            **self.host,
        )
        self.assertEqual(response.status_code, 200)
        self.assertTrue(response.data["success"])
        self.assertEqual(response.data["horizon"], 7)
        self.assertEqual(response.data["series_name"], "synthetic")
        self.assertEqual(len(response.data["forecast"]), 7)
        self.assertTrue(DemandForecastRun.objects.filter(id=response.data["record_id"]).exists())

        overview = self.client.get("/api/forecast/overview/", **self.host)
        self.assertEqual(overview.status_code, 200)
        self.assertEqual(overview.data["total"], 1)

    def test_invalid_horizon_returns_400(self):
        response = self.client.post(
            "/api/forecast/predict/",
            {"horizon": 500, "model": "moving_average"},
            format="json",
            **self.host,
        )
        self.assertEqual(response.status_code, 400)

    def test_arima_returns_and_persists_diagnostics(self):
        history = [{**item, "order_count": 72} for item in generate_order_series(days=40)]
        response = self.client.post(
            "/api/v1/forecast/predict/", {"model": "arima", "horizon": 3, "history": history},
            format="json", **self.host,
        )

        self.assertEqual(response.status_code, 200)
        inspection = response.data["candidate_metrics"]["arima"]["diagnostics"]
        self.assertEqual(inspection["status"], "constant")
        run = DemandForecastRun.objects.get(pk=response.data["record_id"])
        self.assertEqual(run.metrics["arima"]["diagnostics"], inspection)

    def test_arima_rejects_a_missing_period(self):
        history = generate_order_series(days=40)
        del history[15]
        response = self.client.post(
            "/api/v1/forecast/predict/", {"model": "arima", "horizon": 3, "history": history},
            format="json", **self.host,
        )

        self.assertEqual(response.status_code, 400)
        self.assertIn("等间隔", response.data["detail"])

    def test_repeated_dataset_prediction_reuses_result_and_saves_each_run(self):
        initial = generate_order_series(days=32)
        updated = [*initial[:-1], {**initial[-1], "order_count": 321}]
        payload = {"horizon": 3, "model": "moving_average"}

        with (
            patch("DemandForecast.views.load_series", side_effect=[initial, initial, updated]),
            patch("DemandForecast.views.forecast_demand", wraps=forecast_demand) as calculate,
        ):
            first, second, third = (
                self.client.post("/api/forecast/predict/", payload, format="json", **self.host)
                for _ in range(3)
            )

        self.assertEqual([response.status_code for response in (first, second, third)], [200, 200, 200])
        self.assertEqual(calculate.call_count, 2)
        self.assertEqual(first.data["forecast"], second.data["forecast"])
        self.assertEqual(third.data["history"][-1]["order_count"], 321)
        run_ids = {response.data["record_id"] for response in (first, second, third)}
        self.assertEqual(len(run_ids), 3)
        self.assertEqual(DemandForecastRun.objects.filter(id__in=run_ids).count(), 3)


class ForecastModelNameTests(TestCase):
    def test_model_name_includes_lightgbm(self):
        from .models import DemandForecastRun

        values = dict(DemandForecastRun.ModelName.choices).values()
        self.assertIn("LightGBM", "".join(values))
        self.assertIn("lightgbm", dict(DemandForecastRun.ModelName.choices))


class ForecastDatasetApiTests(TestCase):
    """真实订单序列接口与频率推断。"""

    def setUp(self):
        self.client = APIClient()
        self.host = {"HTTP_HOST": "localhost"}

    def test_series_list_and_sample(self):
        listing = self.client.get("/api/forecast/series/", **self.host)
        self.assertEqual(listing.status_code, 200)
        names = [item["name"] for item in listing.data["series"]]
        self.assertIn("synthetic", names)
        self.assertIn("online_retail_daily", names)
        sales = next(item for item in listing.data["series"] if item["name"] == "store_item_sales_daily")
        self.assertEqual(sales["points"], 1826)
        self.assertEqual(sales["unit"], "件")

        sample = self.client.get(
            "/api/forecast/sample/?series=online_retail_daily", **self.host
        )
        self.assertEqual(sample.status_code, 200)
        self.assertEqual(sample.data["series_name"], "online_retail_daily")
        self.assertEqual(sample.data["days"], len(sample.data["series"]))

    def test_series_name_cannot_escape_series_dir(self):
        response = self.client.get(
            "/api/forecast/sample/?series=../equipment/ai4i_equipment", **self.host
        )
        self.assertEqual(response.status_code, 400)
        self.assertIn("不存在", response.data["detail"])

    def test_unknown_series_returns_400(self):
        response = self.client.post(
            "/api/forecast/predict/",
            {"series": "not-a-series"},
            format="json",
            **self.host,
        )
        self.assertEqual(response.status_code, 400)

    def test_predict_with_real_series(self):
        response = self.client.post(
            "/api/forecast/predict/",
            {"series": "online_retail_daily", "horizon": 7, "model": "moving_average"},
            format="json",
            **self.host,
        )
        self.assertEqual(response.status_code, 200)
        self.assertEqual(response.data["frequency"], "D")
        self.assertEqual(response.data["series_name"], "online_retail_daily")
        self.assertEqual(response.data["history_count"], 374)
        self.assertEqual(len(response.data["forecast"]), 7)

    def test_predict_with_store_item_sales(self):
        response = self.client.post(
            "/api/forecast/predict/",
            {"series": "store_item_sales_daily", "horizon": 14, "model": "moving_average"},
            format="json",
            **self.host,
        )
        self.assertEqual(response.status_code, 200)
        self.assertEqual(response.data["series_name"], "store_item_sales_daily")
        history = response.data["history"]
        self.assertEqual(len(history), 1826)
        self.assertEqual(history[0], {"date": "2013-01-01", "order_count": 13696.0})
        self.assertEqual(history[-1]["date"], "2017-12-31")
        self.assertEqual(response.data["forecast"][0]["date"], "2018-01-01")

    def test_weekly_series_keeps_weekday(self):
        start = pd.Timestamp("2011-01-03")  # 周一
        history = [
            {
                "date": (start + pd.Timedelta(days=7 * index)).strftime("%Y-%m-%d"),
                "order_count": 50 + index % 7,
            }
            for index in range(60)
        ]
        result = forecast_demand(history, horizon=5, model="moving_average")
        self.assertEqual(result["frequency"], "W")
        dates = pd.to_datetime([item["date"] for item in result["forecast"]])
        self.assertTrue(all(date.dayofweek == 0 for date in dates))
        self.assertTrue(
            all(delta == pd.Timedelta(days=7) for delta in pd.Series(dates).diff().dropna())
        )
