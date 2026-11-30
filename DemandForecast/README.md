# 订单需求预测模块

对应课程任务 7，使用历史订单时间序列预测未来订单量。

## 输入数据

CSV 或 JSON 序列必须包含：

- `date`：订单日期
- `order_count`：订单数量

## 预测模型

1. 移动平均比较普通窗口和同相位季节窗口。
2. Holt-Winters 比较加法或乘法趋势、季节项和阻尼，平滑系数由 statsmodels 优化。
3. ARIMA/SARIMA 在调参的首个训练前缀上用 ADF 判定差分阶数，再搜索非季节阶数和季节阶数。日频可搜索 7 日季节项，SARIMA 搜索的季节周期上限为 12 期。
4. LightGBM 保留日历与滞后特征及递推方式，比较树数、学习率和叶节点数。

自动模式按当前数据集和请求的预测期数选型。使用最后三个互不重叠的窗口评分，每个窗口的参数仅使用它之前的三个滚动窗口选择。候选模型比较合并评分窗口后的 RMSE，平分时比较 MAPE。评分完成后，用最近三个已观测窗口重新选择未来预测参数，并用完整历史拟合采用的模型。短历史会缩短评分窗口，接口返回实际的 `validation_horizon`。

`candidate_metrics` 包含各模型的评分指标、每折实际使用的参数与指标（`fold_metrics`），以及用于预测未来的参数（`params`、`param_label`）。`selected_params` 是实际采用模型的未来预测参数。

## 接口

| 方法 | 地址 | 说明 |
| --- | --- | --- |
| GET | `/api/forecast/overview/` | 预测统计与最近记录 |
| GET | `/api/forecast/series/` | 列出可预测的数据集 |
| GET | `/api/forecast/sample/` | 获取内置订单序列 |
| POST | `/api/forecast/predict/` | 上传 CSV、提交序列或使用内置样例预测 |
| GET | `/api/forecast/runs/` | 历史预测记录 |

## 预测结果进入生产排程

预测记录保存后，可调用调度模块接口把它转换成带释放时间和交期的运输任务：

```json
POST /api/production-plans/generate/
{
  "forecast_run_id": 12,
  "planning_start_date": "2026-11-03",
  "tasks_per_order": 0.01,
  "demand_buffer_percent": 10,
  "release_lead_hours": 24,
  "due_hour": 18,
  "max_tasks": 500,
  "pickup_node_id": 1,
  "dropoff_node_id": 20
}
```

生成计划后调用 `POST /api/production-plans/{id}/schedule/` 执行多 AGV 联合排程。排程结果会返回准点率、拖期任务数和总拖期；传入 `"strict_deadlines": true` 时，只要存在预计拖期任务就拒绝该方案。

预测序列会按原周期间隔映射到 `planning_start_date`，因此历史数据集也可作为未来场景回放，但报告中应明确标注这是场景生成结果，而非历史真实 AGV 任务。

预测请求示例：

```json
{
  "horizon": 14,
  "model": "auto"
}
```

上传 CSV 时使用 multipart 字段 `file`，并同时提交 `horizon` 和 `model`。

## 数据集与 14 期预测基准

页面支持选择 Online Retail 真实日订单、门店商品日销量、内置合成订单或上传 CSV。`datasets/forecast/` 下至少含 30 条有效日期观测的订单 CSV 也会出现在数据集列表内。未指定输入时，API 使用内置合成订单。现有 `datasets/m3/` 是三个月横截面数据，无法构成满足历史要求的订单时间序列。

| 数据集 | 移动平均 RMSE | Holt-Winters RMSE | ARIMA/SARIMA RMSE | LightGBM RMSE | 默认模型及未来预测参数 |
| --- | ---: | ---: | ---: | ---: | --- |
| Online Retail（374 天） | 29.975 | **21.449** | 24.894 | 26.906 | Holt-Winters，无趋势、加法季节、周期 7、无阻尼 |
| 内置合成订单（240 天，种子 42） | 8.766 | 8.693 | 9.128 | **7.010** | LightGBM，700 棵树、学习率 0.04、31 叶 |
| 门店商品日销量（1,826 天） | 5,259.881 | 2,672.863 | 2,856.416 | **759.746** | LightGBM，500 棵树、学习率 0.06、15 叶 |

默认模型随输入和预测期数重新计算。可向 `/api/forecast/predict/` 提交 `{"series": "online_retail_daily", "horizon": 14, "model": "auto"}` 复现 Online Retail 结果。合成序列使用 `"series": "synthetic"`，门店商品日销量使用 `"series": "store_item_sales_daily"`。各数据集的指标单位随目标量变化。逐模型指标见[数据集说明](../datasets/forecast/README.md)。
