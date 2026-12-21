# 订单需求预测数据集（任务 7）

## 文件

| 文件 | 点数 | 区间 | 说明 |
| --- | --- | --- | --- |
| `online_retail_daily.csv` | 374 | 2010-12-01 ~ 2011-12-09 | 真实电商交易按天聚合的**订单量**，字段 `date, order_count` |
| `store_item_sales_daily.csv` | 1,826 | 2013-01-01 ~ 2017-12-31 | 10 家门店和 50 个商品汇总的**每日销售件数**，沿用字段 `date, order_count` |
| `olist_orders_daily.csv`（本地生成） | 546 | 2017-02-01 ~ 2018-07-31 | Olist 巴西电商平台的**每日下单数**，按下单时间统计唯一订单 |

## Olist 日订单

从 [Olist 原始发布页](https://www.kaggle.com/datasets/olistbr/brazilian-ecommerce)或注明来源的 [GitHub 镜像](https://github.com/labzinho/dataset-olist)获取订单表。数据采用 CC BY-NC-SA 4.0。按 `order_purchase_timestamp` 的日期统计唯一 `order_id`，保留连续、相对稳定的完整月份。计数包含后来取消的订单，因为目标是当天下单量。日历内没有下单记录的日期记 0。

```powershell
python tools/build_public_datasets.py --olist "olist_orders_dataset.csv.gz"
```

生成文件在本地保留。预测页面可选择「Olist 真实日订单」，也可在预测 API 传入 `{"series":"olist_orders_daily","model":"auto","horizon":14}`，按项目现有的滚动窗口重新拟合四种候选模型。

## 数据来源与许可

- 数据集：**Online Retail**（英国注册的非店铺在线零售商 2010-12-01 ~ 2011-12-09 全部交易）
- 出处：UCI Machine Learning Repository，id = 352 —— https://archive.ics.uci.edu/dataset/352/online+retail
- 原始规模：**541,909 条真实交易记录**（22.6 MB xlsx）
- 使用要求：学术使用请引用 UCI 数据集页面（引用格式以该页面为准）

## 处理规则（可复现）

1. 丢弃 `InvoiceDate` 或 `InvoiceNo` 为空的行；
2. **排除退货单**（`InvoiceNo` 以 `C` 开头），只统计真实下单；
3. 按自然日分组，`order_count = 当日不同 InvoiceNo 的个数`（即"订单数"，不是行数）；
4. 日历上缺失的日子（当日无交易）用线性插值补齐并取整，保证日序列连续。

> 因此本文件的 `order_count` 定义是"**每日独立订单数**"，与内置合成序列的 `order_count`（订单件数）语义一致。

## Online Retail 14 天预测评分

评分日期为 2011-10-29 至 2011-12-09，共三个互不重叠的 14 天窗口。每个评分窗口的参数通过它之前的三个滚动窗口选择。表中参数是评分完成后重新为未来预测选出的参数。

| 模型 | MAE | RMSE | MAPE | 未来预测参数 |
| --- | ---: | ---: | ---: | --- |
| 移动平均 | 22.345 | 29.975 | 24.56% | 普通窗口 2 期 |
| **Holt-Winters** | **16.427** | **21.449** | **17.83%** | 无趋势、加法季节、周期 7、无阻尼 |
| SARIMA | 19.754 | 24.894 | 20.01% | `(0,1,1) × (1,1,1,7)` |
| LightGBM | 21.150 | 26.906 | 21.71% | 900 棵树、学习率 0.02、31 叶 |

Online Retail 由 `auto` 选中 Holt-Winters。相同流程在内置合成序列上选中 LightGBM（RMSE 7.010）。完整对比见[预测模块说明](../../DemandForecast/README.md)。

## 门店商品日销量 14 天预测评分

原始商品销售 CSV 含 `date, store, item, sales` 四列和 913,000 行记录。项目按自然日对 500 个门店商品组合的 `sales` 求和，得到 1,826 天连续日销量。评分日期为 2017-11-20 至 2017-12-31。

| 模型 | MAE（件） | RMSE（件） | MAPE | 未来预测参数 |
| --- | ---: | ---: | ---: | --- |
| 移动平均 | 3,416.773 | 5,259.881 | 15.17% | 同相位季节窗口 1 期，周期 7 |
| Holt-Winters | 919.321 | 2,672.863 | 3.74% | 无趋势、乘法季节、周期 7、无阻尼 |
| SARIMA | 1,473.495 | 2,856.416 | 6.35% | `(2,0,1) × (0,1,1,7)` |
| **LightGBM** | **465.546** | **759.746** | **1.95%** | 500 棵树、学习率 0.06、15 叶 |

## 重新生成

```powershell
python tools/build_public_datasets.py --retail "E:\下载文件\online+retail.zip"
python tools/build_public_datasets.py --store-item-sales "商品销售数据.csv"
```

## 在项目中的使用

```powershell
# 查看可用真实序列
GET /api/forecast/series/
# 查看真实序列数据
GET /api/forecast/sample/?series=online_retail_daily
# 直接用真实序列做多模型对比预测（auto 自动选型）
POST /api/forecast/predict/  {"series": "online_retail_daily", "horizon": 14, "model": "auto"}
```

不传 `series` 时仍使用内置合成序列，原有接口行为不变。
