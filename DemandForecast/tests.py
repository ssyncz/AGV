from unittest.mock import patch

import numpy as np
import pandas as pd
from django.test import SimpleTestCase, TestCase
from rest_framework.test import APIClient

from .models import DemandForecastRun
from .services import _evaluate_model, forecast_demand, generate_order_series


class RollingBacktestTests(SimpleTestCase):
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
        self.assertEqual(result["tuning"]["strategy"], "nested_rolling_origin")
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
