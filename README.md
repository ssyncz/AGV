# AGV 智能调度系统

基于 Django REST Framework、MySQL 和 Vue 3 的刀具运维与 AGV 调度平台。系统以**刀具订单需求预测**为起点，贯通生产计划、加工工单、设备监测、换刀建议、新刀配送、旧刀回收、AGV 调度、运输任务、三维数字孪生和产品质检，同时保留客户订单闭环、仓库地图建模、Dijkstra 最短路径规划以及视觉、设备与预测算法模块。

## 企业级业务闭环集成

项目已从“并列功能页面”升级为统一的刀具运维与制造执行链路：

```text
进入预测 → 进入计划 ───────────────┐
                                    ├→ 运输任务 → AGV调度 → 三维地图 → 产品质检
机床检查 → 换刀建议 ───────────────┘
```

- 工作台展示完整逻辑树和当前业务统计；主链路页面顶部复用同一逻辑树，并高亮当前页面对应节点；
- `Operations` 业务核心统一管理站点、产品、设备、工单、告警、领域事件和审计日志；
- 工序级执行模型按物料配送、生产加工、质量检验和完工入库顺序推进；
- 生产计划自动生成执行工单和可追溯运输任务；
- 设备监测依据刀具磨损率和剩余寿命提出换刀建议，换刀记录关联新刀配送任务、旧刀回收任务、设备和工单；
- 视觉检测与设备诊断可按工单关联，异常会自动阻塞工单并生成统一告警；
- `/api/v1/` 为版本化接口，原 `/api/` 路径保留兼容；
- 请求注入 `X-Request-ID`，状态变化写入业务事件和审计日志。

详细说明见 [`docs/企业级业务闭环集成说明.md`](docs/企业级业务闭环集成说明.md)。

## 1. 已实现功能

### 全链路工作台与导航

- `/#/workbench` 展示“进入预测、进入计划、机床检查、换刀建议、运输任务、AGV调度、三维地图、产品质检”全链路逻辑树和当前情况表。
- 预测、工单、设备监测、换刀建议、运输任务、AGV调度、三维地图和产品质检页面顶部统一使用同一棵分支逻辑树，并突出显示当前页面节点。
- 机床检查对应 `/#/equipment`，换刀建议对应 `/#/tool-change`，刀具档案对应 `/#/tool-archive`，产品质检对应 `/#/vision`。
- 原独立二维地图入口已合并到 `/#/twin`，`/#/map` 会重定向到三维地图；`/#/plans` 会重定向到预测模块中的生产计划步骤。
- `/#/presentation` 提供沉浸式异常闭环答辩演示，隐藏普通导航框架并按接口真实执行运输、质检、阻塞、告警和恢复流程。

### 单台 AGV 调度决策

- 支持选择一个或多个任务，由同一台 AGV 连续执行。
- 可自动选车，也可以指定某台 AGV。
- 综合评估 AGV 状态、空驶距离、剩余电量和载重裕量。
- 使用精确动态规划求解多任务执行顺序；超过 10 个任务时使用最近邻 + 2-opt。
- 使用 Dijkstra 算法计算每个任务的最优取放货路线。
- 保存规划路线、总里程、预计耗时、任务开始和结束时间。
- 自动将选中 AGV 状态更新为“执行任务”。

### 多台 AGV 调度

- 对多个待处理任务进行批量分配。
- 按任务优先级和创建顺序执行联合调度。
- 使用基准贪心、最优插入和 Regret-2 插入构造初始解，再联合使用变邻域下降（VND）与自适应大邻域搜索（ALNS）优化“任务到 AGV 分配”和“车辆内任务顺序”。
- 目标函数联合考虑 makespan、使用 AGV 数量、优先级加权完成时间、总行驶距离和避碰等待。
- 支持同一 AGV 连续执行多个任务。
- 使用节点与无向边占用时间窗检测多车冲突，冲突时自动加入避碰等待；普通运输任务可在取货后经过最优机床节点再前往放货点。
- 保存每条路线的节点序列、分段里程、预计到达时间和等待记录。
- 保存每次优化的 makespan、AGV 数量、迭代次数、基线结果和综合目标改进率。

### 任务与车辆管理

- AGV 状态、当前位置、电量、载重、速度管理。
- 运输任务创建、取消、开始和完成。
- 完成任务后自动更新 AGV 位置并扣减电量。
- 车辆状态分布、车队利用率、平均电量等统计。
- 调度记录追溯。
- Django Admin 后台管理。

### 客户订单闭环

- 一单一运输任务：创建订单时在同一事务内生成待调度 `TransportTask`。
- 订单直接复用运输任务状态，调度、开始、完成和取消后自动回写订单。
- 每次实际状态变化追加订单时间轴事件，完整记录下单到送达过程。
- 待调度订单可修改货物和取放货点，提交后的客户身份不可修改；取消代替删除以保留审计链。
- 客户公开查询使用订单号与手机后四位，统一错误响应并限制为每分钟 20 次。
- 客户姓名和手机号脱敏，公开响应不包含内部任务号、AGV 编号或路线 JSON。

### 路径规划地图

- 提供类似仓储平面图的障碍地图，包含黑色障碍区域、灰色可通行路网，以及按用途命名的 S1-S10 取货点、放货点、机床和刀具库。
- 支持选择任意起点、终点和执行 AGV，实时规划最短路径。
- 路径规划自动绕开障碍，并检查道路拓扑和 AGV 电量约束。
- `/api/map/` 统一输出障碍、道路、站点、AGV 和活动路线，调度中心与三维地图共享同一份地图数据。
- 站点名称按实际用途区分取货点、放货点、机床和刀具库，前端统一使用站点名称显示，避免 `S1 · S1放货点` 这类重复标签。
- 返回路径节点序列、分段距离、预计耗时、预计耗电和约束检查结果。

### Unity 三维数字孪生（智能工厂风格）

- 提供 **Windows 独立程序**（`unity_twin_build/AGVTwin.exe`，双击根目录 `启动AGV孪生.bat` 即可）和 **WebGL 前端嵌入** 两种形态；
- 前端 `/#/twin` 页面内嵌 Unity WebGL 场景，与调度中心共享 `/api/v1/map/` 数据；
- 画面采用明亮智能工厂风格：抛光地坪与行车通道、两侧高架货架与纸箱、自动化输送线与白色机械臂、后墙 KPI 大屏、载货圆角 AGV；
- 三维画面底部提供 **TRANSPORT PLAYBACK** 回放栏：可切换工单、播放/暂停/继续/重播、切换 1x/2x/4x 倍速；播放时工单内多台 AGV 同时沿各自规划路线行驶，每台车送完货后继续沿导轨执行自己的下一顺位任务，全部完成后按道路图最短路返回待命点，不会直线穿越货架；
- 详细说明见 [`unity_twin/README.md`](unity_twin/README.md)。

### 物件质量检测（视觉，任务 4 / 5）

由 `ManufacturingVision` 应用实现，全部为 OpenCV 传统图像处理，不使用深度学习。

- 表面裂纹检测：多尺度 Frangi 黑脊响应 + 连通域一致性筛选，输出判定结果与裂纹掩膜。
- 工件识别：Otsu 分割 + 多边形逼近，输出圆形 / 三角形 / 正方形 / 矩形 / 六边形分类与包围框。
- 支持上传图片或直接使用内置数据集样例，输入图与结果图落盘到 `media/`。
- NEU 六类缺陷采用 4 视图测试增强分类，并按缺陷形态生成自适应数量与尺度的红框。
- 前端以本地上传为主流程，提供原图 / 红框结果对比、分页记录和记录详情回看。

### 设备状态监测与换刀闭环（任务 6）

由 `EquipmentMonitoring` 应用实现。

- 输入温度、振动、电流、主轴转速和刀具磨损五个特征，输出正常 / 磨损 / 故障三分类。
- 使用 `StandardScaler + RandomForestClassifier`，返回置信度、特征重要性和模型指标，并叠加机理阈值规则告警。
- 支持上传 CSV、提交 JSON 记录或使用内置样例，结果落库并可在前端回看。
- 诊断结果可同步更新在机刀具的磨损状态；刀具档案记录装夹设备、磨损率、换刀阈值、额定寿命、累计切削时间和剩余寿命。
- 机床检查后可生成换刀建议；新刀配送任务生成后进入 AGV 调度，必须等配送任务完成后才能确认换刀。
- 换刀完成后可生成旧刀回收任务，换刀记录关联设备、工单、新旧刀具、新刀配送任务和旧刀回收任务。
- 前端提供设备诊断趋势图、换刀执行与记录、刀具档案和换刀时间线，并支持从 `/equipment`、`/tool-change`、`/tool-archive` 之间跳转。

### 刀具订单需求预测（任务 7）

由 `DemandForecast` 应用实现。

- 支持移动平均、Holt-Winters、ARIMA、LightGBM（日历 + 滞后特征）和自动选择模式。
- 自动模式使用多折回测比较候选模型及超参数，按 MAE、RMSE、MAPE 综合评价后再用完整历史预测未来。
- 支持上传包含 `date`、`order_count` 的 CSV，也支持提交 JSON 序列以及内置合成、Online Retail、门店商品销量和 Olist 日订单序列。
- 前端显示历史与红色预测区间曲线，横纵轴采用加密刻度，并明确标注预测起止日期和对应数值。
- 预测结果可继续生成生产计划并进入多 AGV 排程，形成带释放时间和交期的运输任务。

### 预测驱动的生产排程链路

- 预测记录可转换为可追溯的 `ProductionPlan`，并按预测周期映射到计划日期后生成运输任务。
- 计划编号统一为 `计划-YYYYMMDD-01`，关联工单编号统一为 `工单-YYYYMMDD-01`，新刀配送和旧刀回收任务统一编号为 `刀具物流-YYYYMMDD-01`，同类编号按创建日期从 `01` 依次递增。
- 转换时支持需求缓冲、每单任务数、提前释放时间、交期时刻、单路线或多路线、重量和优先级配置。
- 每个任务保存预测订单数、需求日期、`release_at` 和 `due_at`；提前释放时间为 24 小时时，任务会提前一天释放，因此甘特图中的计划跨度包含等待释放时间，并非单个任务的实际执行时长。
- 多车联合调度目标包含总拖期惩罚，并输出准点率、拖期任务数和总拖期；可启用硬交期模式拒绝任何拖期方案。
- 前端可在预测页面完成“预测 → 生产计划 → 多 AGV 排程”闭环；排程完成后隐藏配置与提交面板，仅保留调度甘特图、任务明细和结果指标。
- 调度甘特图时间轴采用 9 个刻度，任务条表示实际执行区间，交付时可结合任务明细中的开始、结束、用时和交期判断等待发生在哪里。

## 2. 技术栈

| 层级 | 技术 |
| --- | --- |
| 后端 | Python 3.10+、Django 5.2、Django REST Framework |
| 数据库 | MySQL 8.0 |
| 前端 | Vue 3、Vite、原生 SVG 图表、分支式全链路逻辑树导航 |
| 三维孪生 | Unity 2020.1（Windows 独立 exe + WebGL 嵌入 Vue） |
| 调度算法 | Dijkstra（含路径缓存）、综合成本选车、状态压缩动态规划（<=10 任务精确解）、最近邻 + 2-opt、最优插入 / Regret-2、VND（relocate/swap/or-opt/2-opt）、ALNS + 模拟退火、节点与边时间窗避碰 |
| 物件质量检测 | OpenCV 4.11（Frangi 传统方法，默认）+ PyTorch 2.2（DeepCrack 监督分割，可选） |
| 设备监测与换刀 | scikit-learn（StandardScaler + RandomForestClassifier）、刀具寿命与磨损阈值规则 |
| 需求预测 | statsmodels（Holt-Winters、SARIMA/ARIMA）、LightGBM、pandas、numpy |
| 订单闭环 | Django 事务、DRF ModelViewSet、客户订单/事件时间轴、ScopedRateThrottle |
| 接口 | RESTful JSON API |

## 3. 项目结构

```text
AGV/
├─ AGV/                                   # Django 项目配置
│  ├─ settings.py                         # MySQL、CORS、REST Framework 配置
│  ├─ urls.py                             # 根路由（挂载 5 个模块的 API 前缀）
│  ├─ asgi.py
│  └─ wsgi.py
├─ SchedulingDecision/                    # 调度业务应用
│  ├─ models.py                           # 地图节点/道路/障碍、AGV、任务、调度记录、调度运行
│  ├─ serializers.py
│  ├─ services.py                         # 路径规划与调度核心算法
│  ├─ views.py / urls.py / admin.py
│  ├─ tests.py                            # 调度流程与 API 测试
│  ├─ migrations/
│  └─ management/commands/seed_demo.py    # 演示数据初始化
├─ Orders/                                # 客户订单闭环
│  ├─ models.py                           # Customer / Order / OrderEvent
│  ├─ services.py                         # 下单建任务、状态回写、修改与取消
│  ├─ serializers.py / views.py / urls.py
│  └─ tests.py                            # API、隐私、限流与状态闭环测试
├─ ManufacturingVision/                   # 物件质量检测应用（视觉，任务 4 / 5）
│  ├─ datasets.py                         # 数据集访问层（样例列举、路径解析、标注读取）
│  ├─ services.py                         # 裂纹检测与工件识别算法
│  ├─ crack_detection.py                  # 命令行裂纹检测原型
│  ├─ models.py                           # VisionRecord 检测记录
│  ├─ tests.py                            # 算法 / 接口 / 管理命令测试
│  └─ management/commands/                # 合成数据集生成、批量评估
├─ EquipmentMonitoring/                   # 设备监测与换刀闭环应用（任务 6）
│  ├─ models.py                           # 诊断记录、Tool 刀具档案、ToolChangeRecord 换刀记录
│  ├─ services.py                         # 特征工程 + 随机森林 + 规则告警
│  ├─ services_tool.py                    # 换刀建议、新刀配送、换刀确认、旧刀回收
│  ├─ management/commands/seed_tools.py   # 刀具与刀库演示数据
│  └─ views.py / serializers.py / urls.py / tests.py
├─ DemandForecast/                        # 刀具订单需求预测应用（任务 7）
│  ├─ models.py                           # DemandForecastRun 预测记录
│  ├─ services.py                         # 移动平均 / Holt-Winters / ARIMA / LightGBM
│  └─ views.py / serializers.py / urls.py / tests.py
├─ datasets/vision/                       # 视觉数据集（详见该目录 README）
│  ├─ mt/crack/{images,masks}/            # MT_Crack 真实裂纹样本 + 同名二值掩码
│  ├─ mt/free/                            # MT_Free 无缺陷负样本（可复现抽样 100 张）
│  └─ workpiece/                          # 合成几何工件 120 张 + labels.json
├─ frontend/                              # Vue 3 + Vite 前端
│  ├─ src/App.vue                         # 布局、分组导航、导航记忆与 8 秒轮询
│  ├─ src/api.js                          # API 封装（含订单和 FormData 上传分支）
│  ├─ src/components/                     # ToolWorkflowNav / ScheduleGantt / WorkOrderGantt / StatusBadge 等
│  ├─ src/views/                          # ToolWorkflowHome / Forecast / Equipment / ToolChange / Task / Twin 等
│  ├─ src/nodeLabels.js                   # 站点名称统一显示
│  ├─ src/styles.css
│  ├─ vite.config.js                      # /api 与 /media 代理
│  └─ package.json
├─ .run/AGV Full Project.run.xml          # PyCharm 一键启动配置
├─ run_project.py                         # 同时拉起 Django + Vite 的启动脚本
├─ requirements.txt
├─ manage.py
└─ .env.example
```

## 4. 环境要求

- Python 3.10 或更高版本
- MySQL 8.0 或更高版本
- Node.js 18 或更高版本
- npm 9 或更高版本

建议**为项目单独准备虚拟环境**再安装 `requirements.txt`。该文件锁定了 `numpy==1.26.4` 与 `PyMySQL==1.1.1`，如果直接装进已有其他项目的环境，可能把环境中较新的 numpy 降级，进而影响 numba、faiss 等依赖。

## 5. MySQL 准备

创建数据库：

```sql
CREATE DATABASE agv CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;
```

默认连接参数见 `.env.example`，也可以在启动后端前通过环境变量覆盖：

```powershell
$env:DB_NAME = "agv"
$env:DB_USER = "root"
$env:DB_PASSWORD = "123456"
$env:DB_HOST = "127.0.0.1"
$env:DB_PORT = "3306"
```

当前 `AGV/settings.py` 使用兼容性较好的 `PyMySQL`，无需额外编译 `mysqlclient`。

## 6. 一键启动

`run_project.py` 会同时拉起 Django 与 Vite，并自动跳过已在运行的服务：

```powershell
cd D:\python\AGV
python run_project.py
```

- Django：http://127.0.0.1:8000
- Vite：http://127.0.0.1:5173
- 8000 / 5173 已被占用时跳过启动，Ctrl+C 只停止由本脚本创建的服务。
- 需要 Node.js 已安装且 `npm` 在 PATH 中。

在 PyCharm 中也可以直接运行 `.run/AGV Full Project.run.xml`（运行配置名为 AGV Full Project）。该配置的解释器为 `pmp`，与手动启动使用的环境一致；如果 PyCharm 里换成了别的解释器，会出现依赖缺失或 `Couldn't import Django` 之类的报错。

### 异常闭环答辩演示

启动前后端后，重建独立的演示工单和专用 AGV：

```powershell
python manage.py presentation_demo --rebuild
```

然后打开 http://127.0.0.1:5173/#/presentation 。页面会真实调用调度、运输、工序、视觉质检和告警接口，依次展示运输执行、质检不合格、工单阻塞、告警确认、复检恢复和最终完成。

- 演示数据使用固定工单 `WO-DEMO-AGV-CLOSED` 和车辆 `AGV-DEMO`，不影响普通工单或真实车队。
- `python manage.py presentation_demo --cleanup` 只清理该演示场景。
- 每次重新演示前执行 `--rebuild`，即可恢复到 S10 → S1 待调度状态。
- 页面支持暂停和路线重播；在 `prefers-reduced-motion` 环境下自动使用静态路线进度。

## 7. 手动启动后端

在项目根目录执行：

```powershell
# 下文用 $PY 代指本机解释器路径，请按实际情况替换
$PY = "C:\Users\ssync\miniconda3\envs\pmp\python.exe"

& $PY -m pip install -r requirements.txt
& $PY manage.py migrate
& $PY manage.py seed_demo --reset
& $PY manage.py runserver 127.0.0.1:8000
```

做 20 条任务的调度演示时，可直接用：

```powershell
# 清空全部业务数据并重新生成 20 个待调度任务
& $PY manage.py seed_demo --reset --task-count 20

# 或只清空调度任务、调度记录和优化记录，保留地图与 AGV 位置/电量
& $PY manage.py seed_demo --reset-tasks --task-count 20
```

如果 `python` 已加入 PATH 并指向正确的环境，也可以直接使用 `python manage.py ...`。

`migrate` 会为全部 6 个业务应用建表（含 `Orders`、`SchedulingDecision`、`ManufacturingVision`、`EquipmentMonitoring`、`DemandForecast`）。

`seed_demo --reset` 会清空业务数据后重新初始化：

- 76 个仓库地图节点（12×8 网格扣除 20 个障碍格，其中充电区 1 个、停车区 3 个、取货点 5 个、放货点 5 个、路口 62 个）
- 103 条可通行道路
- 10 个障碍区域
- 4 台 AGV
- 默认 6 个待调度演示任务；使用 `--task-count 20` 可生成 20 个
- 与演示任务一一对应的 6 个客户订单及下单时间轴事件
- Django 管理员账号：`admin` / `Admin123!`

后端地址：

- API 根地址：http://127.0.0.1:8000/api/
- Django Admin：http://127.0.0.1:8000/admin/

## 8. 启动前端

另开一个终端：

```powershell
cd D:\python\AGV\frontend
npm install
npm run dev
```

浏览器访问：http://127.0.0.1:5173

Vite 已将 `/api` 和 `/media` 代理到 `http://127.0.0.1:8000`。如需修改后端地址，可复制 `frontend/.env.example` 为 `frontend/.env` 并调整 `VITE_API_BASE`。

生产构建：

```powershell
npm run build
```

构建产物位于 `frontend/dist/`。

## 9. 主要 API

接口前缀为 `/api/`（视觉为 `/api/vision/`，设备为 `/api/equipment/`，预测为 `/api/forecast/`）。当前所有接口默认开放匿名访问（`AllowAny`），列表接口统一分页，每页 100 条，可用 `?page=` 翻页。

> 注意：`?字段=值` 形式的字段筛选目前只在视觉记录、设备记录和预测记录这类在 `get_queryset` 中手动读取查询参数的接口上生效。调度类接口（节点、道路、障碍、AGV、任务、调度记录）虽然声明了 `filterset_fields`，但项目未安装 `django-filter`，`DEFAULT_FILTER_BACKENDS` 中也没有 `DjangoFilterBackend`，因此这些参数不会过滤结果；需要筛选时请使用 `?search=`（任务）或 `?ordering=`。

### 9.1 调度与地图

| 方法 | 地址 | 说明 |
| --- | --- | --- |
| GET | `/api/overview/` | 仪表盘统计（车队利用率、任务分布、最近调度记录） |
| GET | `/api/map/` | 地图节点、道路、障碍、AGV 和活动路线 |
| POST | `/api/path-planning/` | 根据起点、终点和 AGV 规划最短路径 |
| GET/POST/PUT/PATCH/DELETE | `/api/nodes/` | 地图节点增删改查 |
| GET/POST/PUT/PATCH/DELETE | `/api/edges/` | 道路增删改查 |
| GET/POST/PUT/PATCH/DELETE | `/api/obstacles/` | 障碍区域增删改查 |
| GET/POST/PUT/PATCH/DELETE | `/api/agvs/` | AGV 增删改查（支持 `?ordering=`） |
| GET | `/api/agvs/summary/` | 车辆状态分布与平均电量 |
| GET/POST/PUT/PATCH/DELETE | `/api/tasks/` | 运输任务增删改查（支持 `?search=`，按 `task_no` / `cargo_name` 检索） |
| POST | `/api/tasks/{id}/start/` | 开始任务 |
| POST | `/api/tasks/{id}/complete/` | 完成任务 |
| POST | `/api/tasks/{id}/cancel/` | 取消任务 |
| GET | `/api/dispatches/` | 调度记录（只读） |
| GET | `/api/schedule-runs/` | 调度优化记录与指标（只读） |
| GET | `/api/production-plans/` | 生产计划列表与完成进度（只读） |
| POST | `/api/production-plans/generate/` | 将预测记录转换为生产计划与运输任务 |
| POST | `/api/production-plans/{id}/schedule/` | 对生产计划执行多 AGV 联合排程 |
| POST | `/api/production-plans/{id}/cancel/` | 取消未排程的生产计划 |
| POST | `/api/schedules/single/` | 单台 AGV 多任务顺序优化 |
| POST | `/api/schedules/batch/` | 多台 AGV 批量调度 |

### 9.2 客户订单

| 方法 | 地址 | 说明 |
| --- | --- | --- |
| GET/POST | `/api/orders/` | 订单列表与创建；列表支持 `?search=`、`?status=`、`?page=` |
| GET/PATCH | `/api/orders/{id}/` | 订单详情与待调度修改；详情内含 `events` 时间轴 |
| POST | `/api/orders/{id}/cancel/` | 取消待调度或已分配订单 |
| POST | `/api/orders/lookup/` | 公开查询，提交 `order_no` 与 `phone_tail` |

字段、状态映射和公开响应约束见 [`docs/orders-api-contract.md`](docs/orders-api-contract.md)。

### 9.3 物件质量检测

| 方法 | 地址 | 说明 |
| --- | --- | --- |
| POST | `/api/vision/crack/` | 表面裂纹检测（上传图片或使用内置样例） |
| POST | `/api/vision/detect/` | 几何工件识别（形状分类与定位） |
| GET | `/api/vision/samples/` | 内置数据集样例列表 |
| GET | `/api/vision/samples/{分组}/{文件名}/` | 返回内置样例原图（前端预览用） |
| GET | `/api/vision/records/` | 检测记录（支持 `?task_type=`、`?source=`、`?verdict=`） |
| DELETE | `/api/vision/records/{id}/` | 删除记录，同时清理其输入图与结果图 |
| GET | `/api/vision/overview/` | 检测次数、判定分布与最近记录 |

### 9.4 设备状态监测与换刀闭环

| 方法 | 地址 | 说明 |
| --- | --- | --- |
| GET | `/api/equipment/overview/` | 诊断统计与模型指标 |
| GET | `/api/equipment/sample/` | 内置传感器样例（`?scenario=normal/worn/fault`） |
| GET | `/api/equipment/model/` | 模型指标与特征重要性 |
| POST | `/api/equipment/diagnose/` | 状态分类与规则告警（上传 CSV 或提交 `records`） |
| GET/DELETE | `/api/equipment/records/` | 诊断记录（支持 `?equipment_code=`、`?predicted_state=`、`?source=`） |
| GET/POST/PATCH | `/api/equipment/tools/` | 刀具档案列表、创建与更新，支持 `?equipment=`、`?status=` |
| POST | `/api/equipment/tools/{id}/advice/` | 根据磨损率和剩余寿命生成换刀建议 |
| POST | `/api/equipment/tools/{id}/dispatch/` | 生成新刀配送任务和换刀记录，可关联 `work_order_id` |
| POST | `/api/equipment/tools/{id}/change/` | 确认换刀完成；新刀配送未完成时拒绝执行 |
| GET | `/api/equipment/tool-changes/` | 换刀记录，含工单、新刀配送任务和旧刀回收任务状态 |
| POST | `/api/equipment/tool-changes/{id}/return/` | 生成旧刀回收任务 |

### 9.5 刀具订单需求预测

| 方法 | 地址 | 说明 |
| --- | --- | --- |
| GET | `/api/forecast/overview/` | 预测统计、可用模型与最近记录 |
| GET | `/api/forecast/series/` | 列出内置与公开真实订单序列 |
| GET | `/api/forecast/sample/` | 内置刀具订单序列（`?days=`） |
| POST | `/api/forecast/predict/` | 多模型时间序列预测（上传 CSV、提交 `history` 或指定 `series`） |
| GET/DELETE | `/api/forecast/runs/` | 预测记录（支持 `?selected_model=`） |

### 9.6 调度请求示例

单台 AGV 多任务顺序优化：

```json
POST /api/schedules/single/
{
  "task_ids": [1, 2, 3, 4],
  "agv_id": null
}
```

- `agv_id` 为空时自动选择综合成本最低的一台 AGV。
- 接口返回优化后的执行顺序、makespan、总里程、基线结果和改进率。
- 携带 `release_at`/`due_at` 的任务会按时间窗排程，并额外返回 `on_time_rate`、`late_task_count` 和 `total_tardiness_seconds`。
- `strict_deadlines=true` 时，只要存在预计拖期任务，接口返回 400 而不是生成不可交付计划。

多台 AGV 联合优化：

```json
POST /api/schedules/batch/
{
  "task_ids": [1, 2, 3, 4, 5, 6],
  "limit": 30,
  "weights": {
    "agv_weight": 30
  }
}
```

- `task_ids` 传 `null` 或省略时，调度全部待处理任务。
- `agv_weight` 越大，优化结果越倾向于减少 AGV 使用数量。

预测转生产计划：

```json
POST /api/production-plans/generate/
{
  "forecast_run_id": 12,
  "name": "下周补货生产计划",
  "planning_start_date": "2026-11-03",
  "tasks_per_order": 0.01,
  "demand_buffer_percent": 10,
  "release_lead_hours": 24,
  "due_hour": 18,
  "max_tasks": 500,
  "pickup_node_id": 1,
  "dropoff_node_id": 20,
  "cargo_name": "刀具",
  "cargo_weight": 30,
  "priority": 2
}
```

生成后调用 `POST /api/production-plans/{id}/schedule/`，请求可携带 `strict_deadlines`、`weights` 和 `batch_size`。服务端按交期、优先级和创建时间选择待调度任务，`batch_size` 默认 10；若计划任务数超过本批数量，响应中的 `remaining_task_count` 会提示剩余待排任务。预测周期按天映射时，每个任务的释放时间等于其交期减去 `release_lead_hours`，因此排程跨度会包含释放前的计划等待时间。

设备诊断与订单预测的请求体示例见各自模块的 README。

## 10. 调度算法说明

### 10.1 单台 AGV 多任务顺序优化

单台模式解决的问题是：

```text
给定一台 AGV 和多个待搬运任务，确定任务执行顺序，使整个搬运过程总用时最短。
```

计算过程：

1. 使用 Dijkstra 预计算任意起点到任务取货点、取货点到放货点的最短距离。
2. 对每个候选 AGV，计算“当前位置 → 首个取货点 → 首个放货点”的初始成本。
3. 计算任务之间的转移成本：前一个任务放货点 → 下一个任务取货点 → 下一个任务放货点。
4. 对不超过 10 个任务使用状态压缩动态规划精确求解最优顺序。
5. 对更大规模使用最近邻构造初始解，再使用 2-opt 优化。
6. 将规划结果同时考虑卸货、装货、安全间隔和电池消耗。

### 10.2 多台 AGV 联合优化

多台模式统一优化两个决策变量：

```text
1. 每个任务分配给哪台 AGV
2. 每台 AGV 内部任务的执行顺序
```

算法流程：

1. 使用基准贪心算法生成对比结果。
2. 同时使用“最优插入”和“Regret-2 插入”构造初始可行解，对每个任务尝试所有 AGV 和插入位置。
3. 先使用 VND 对构造解进行局部强化，邻域包括 relocate、swap、or-opt 和 2-opt。
4. 再从构造解独立运行 ALNS：使用 random、worst、Shaw、string、route 五类破坏算子，以及 greedy、regret-2 修复算子，并以模拟退火准则接受新解。
5. 对 ALNS 结果再次执行 VND 精修，最终在全部可行候选中选择综合目标最小者。
6. 每轮完整评估 makespan、优先级加权完成时间、总距离、避碰等待、释放等待、拖期和 AGV 数量。
7. 普通运输任务可在取货后插入综合行程最优的可用机床节点；刀具配送和旧刀回收任务直接使用任务端点。
8. 在路线节点和无向边上建立时间窗预约，遇到冲突时自动加入安全间隔等待，并输出相对基准算法的改进率。

默认综合目标：

```text
objective = makespan
          + agv_weight * 使用 AGV 数
          + wait_weight * 避碰等待
          + distance_weight * 总里程
          + priority_weight * 优先级加权完成时间
          + tardiness_weight * 总拖期
```

路线 JSON 示例：

```json
{
  "nodes": [1, 5, 9, 14],
  "legs": [
    { "from_node": 1, "to_node": 5, "distance": 4, "seconds": 3.33 }
  ],
  "timeline": [
    { "node_id": 1, "arrival_seconds": 0, "departure_seconds": 2, "wait_seconds": 0 }
  ],
  "waits": [
    { "node_id": 9, "seconds": 2.6, "reason": "避碰等待" }
  ]
}
```

### 10.3 障碍地图路径规划

1. 地图由 12×8 网格构成，被障碍覆盖的格子不生成节点，因此最终得到 76 个节点、103 条道路。
2. 相邻可通行网格之间建立双向道路边，单格边长 4.0 m。
3. 使用 Dijkstra 算法从起点搜索到终点，因此不会穿过障碍区域。
4. 根据 AGV 速度计算行驶时间，根据路径长度计算预计电量消耗。
5. 若指定 AGV 执行且安全电量不足，则拒绝该规划结果。
6. `/api/map/` 汇总障碍、道路、站点、AGV 和活动路线，前端在 `/#/twin` 的 Unity WebGL 场景中统一展示和回放。

## 11. 视觉模块（任务 4 裂纹检测 / 任务 5 工件识别）

由 `ManufacturingVision` 应用实现，全部为 OpenCV 传统算法（无深度学习）。算法原理、调参记录、接口契约与 AI 使用记录详见 [`ManufacturingVision/README.md`](ManufacturingVision/README.md)；数据集来源与抽样规则详见 [`datasets/vision/README.md`](datasets/vision/README.md)。

```powershell
# 安装依赖（新增 opencv-python / numpy）
& $PY -m pip install -r requirements.txt

# 建表（新增 ManufacturingVision_visionrecord）
& $PY manage.py migrate

# 生成合成工件数据集（任务 5，固定 seed 可复现）
& $PY manage.py generate_workpiece_dataset --count 120 --size 400 --seed 42

# 批量评估，输出 reports/crack_metrics.json 与 reports/workpiece_metrics.json
& $PY manage.py evaluate_vision --task all --out ManufacturingVision/reports

# 本模块测试（需要 MySQL）
& $PY manage.py test ManufacturingVision -v 2
```

实测指标：裂纹检测准确率 **0.8662**、F1 **0.8235**；工件检测 F1 **0.9901**、形状分类准确率 **0.9767**。

已知限制：裂纹平均像素 IoU 为 0.2723，定位后处理显著改善了宽度召回，但仍存在漏定位；参数是在 157 张图上标定的，留出集 F1 为 0.7692。工件识别基于合成数据，真实产线图像需要重新标注验证。

## 12. 设备状态监测与换刀闭环（任务 6）

由 `EquipmentMonitoring` 应用实现：

- 支持内置正常、磨损、故障样例（`?scenario=normal/worn/fault`）。
- 支持上传包含温度、振动、电流、主轴转速和刀具磨损列的 CSV。
- 使用 `StandardScaler + RandomForestClassifier` 进行分类，并返回置信度和特征重要性。
- 叠加温度、振动、电流、转速和磨损阈值规则，输出报警信息。
- 诊断结果会同步在机刀具磨损状态；刀具档案进一步记录换刀阈值、累计切削时间、额定寿命和剩余寿命。
- 刀具达到阈值后可生成换刀建议和新刀配送任务；配送完成后才能确认换刀，随后可生成旧刀回收任务。
- 前端设备趋势图采用加密的纵轴和采样时间刻度；换刀记录可追溯设备、工单、新旧刀具以及配送/回收运输任务。

```powershell
# 建表（诊断记录、刀具档案与换刀记录）
& $PY manage.py migrate

# 初始化演示刀具与刀库映射
& $PY manage.py seed_tools

# 本模块测试
& $PY manage.py test EquipmentMonitoring -v 2
```

详细说明见 [`EquipmentMonitoring/README.md`](EquipmentMonitoring/README.md)。

## 13. 刀具订单需求预测（任务 7）

由 `DemandForecast` 应用实现：

- 支持移动平均、Holt-Winters、ARIMA、LightGBM（日历 + 滞后特征）和自动选择模式。
- 自动模式通过多折回测对候选模型和参数进行评分，综合 MAE、RMSE 和 MAPE 选择最终模型。
- 支持上传包含 `date`、`order_count` 的 CSV、提交 JSON 序列，以及内置合成、Online Retail、门店商品销量和 Olist 日订单序列。
- 前端显示历史曲线、红色预测区间和预测记录；横轴最多 11 个日期刻度、纵轴 7 个刻度，并标明预测起止日期与对应预测值。
- 预测结果可按预测周期映射到生产计划，生成带有需求日期、释放时间和交期的运输任务，再进入多 AGV 排程。

```powershell
# 建表（新增 DemandForecast_demandforecastrun）
& $PY manage.py migrate

# 本模块测试
& $PY manage.py test DemandForecast -v 2
```

详细说明见 [`DemandForecast/README.md`](DemandForecast/README.md)。

## 14. 测试

测试需要可用的 MySQL（Django 会自动创建并销毁 `test_agv` 库）：

```powershell
# 全部测试
& $PY manage.py test -v 2

# 或按模块运行
& $PY manage.py test SchedulingDecision -v 2
& $PY manage.py test Orders -v 2
& $PY manage.py test ManufacturingVision -v 2
& $PY manage.py test EquipmentMonitoring -v 2
& $PY manage.py test DemandForecast -v 2
```

覆盖内容：

- Dijkstra 路线生成
- 单台 AGV 自动选车
- 多台 AGV 批量分配、最优插入、Regret-2、VND 与 ALNS
- 节点与无向边时间窗避碰等待、普通任务的中间机床节点
- 任务开始、完成、车辆位置和电量更新
- 预测转生产计划、释放时间、交期、准点率与硬交期约束
- 下单建任务、客户复用、订单状态回写与业务时间轴
- 公开查询的尾号校验、脱敏、统一 404 和限流
- Dashboard、地图与调度 API
- 裂纹检测算法与工件识别算法
- 视觉数据集访问、批量评估与数据集生成命令
- 设备诊断服务与接口
- 刀具档案、换刀建议、新刀配送、换刀确认和旧刀回收闭环
- 预测服务与接口（含 LightGBM 与多折回测参数选择）

前端检查：

```powershell
cd frontend
npm run build
```

订单闭环 HTTP 走查（需要先启动 Django，并至少有一台空闲 AGV）：

```powershell
& $PY manage.py seed_demo --reset
& $PY scripts\e2e_orders.py
```

## 15. 部署注意事项

- 生产环境必须修改 `DJANGO_SECRET_KEY`、数据库密码并设置 `DJANGO_DEBUG=False`。
- 当前 API 默认开放匿名访问，便于课程设计和演示；生产环境建议接入 JWT 或 Session 权限。
- 开发时使用 Vite，生产时可将 `frontend/dist` 部署到 Nginx，并将 `/api` 反向代理到 Django。
- 视觉模块的输入图与结果图写入 `media/`，已在 `.gitignore` 中忽略；仅在 DEBUG 下由 Django 托管静态访问。
- `ManufacturingVision/reports/` 是 `evaluate_vision` 的产物目录，可重新生成，不属于运行必需文件。
- 若部署到无图形库的服务器，把 `opencv-python` 换成 `opencv-python-headless` 即可（服务端代码不使用 OpenCV 的 GUI 函数）。
- 可进一步接入 WebSocket，用于真实 AGV 遥测数据和实时任务进度推送。

## 16. 公开数据集接入（任务 6 / 任务 7）

除内置合成演示数据外，项目支持接入**公开真实数据集**，数据文件统一放在 `datasets/` 下，
转换脚本为 [`tools/build_public_datasets.py`](tools/build_public_datasets.py)（可复现，不依赖 Django）。

| 数据集 | 用途 | 规模 | 性质 |
| --- | --- | --- | --- |
| `datasets/equipment/ai4i_equipment.csv` | 设备状态监测（任务 6） | 10,000 行 x 5 特征 + label | 公开基准数据集（基于真实工业过程模型生成） |
| `datasets/forecast/online_retail_daily.csv` | 刀具订单需求预测（任务 7） | 374 天日订单量 | 真实交易数据（541,909 条交易按天聚合） |
| `datasets/forecast/olist_orders_daily.csv` | 刀具订单需求预测（任务 7） | Olist 每日下单量 | 真实电商订单数据（2017-02 至 2018-07） |
| `datasets/m3/*.csv` | 制造业订单横截面 | 6 张表、2,880 条记录 | 真实官方统计（仅最近 3 个月，不能做时间序列） |

重新生成数据：

```powershell
python tools/build_public_datasets.py `
  --ai4i   "E:\下载文件\ai4i+2020+predictive+maintenance+dataset.zip" `
  --retail "E:\下载文件\online+retail.zip" `
  --m3     "E:\下载文件\数据.zip"
```

新增接口：

| 方法 | 地址 | 说明 |
| --- | --- | --- |
| GET | `/api/equipment/datasets/` | 列出设备数据集（来源、行数、标签分布） |
| GET | `/api/equipment/model/?data_source=ai4i_equipment` | 用真实数据集训练并返回指标与特征重要性 |
| POST | `/api/equipment/diagnose/` | 支持 `dataset` 与 `data_source` 参数，直接用真实数据诊断 |
| GET | `/api/forecast/series/` | 列出可用真实订单序列 |
| POST | `/api/forecast/predict/` | 支持 `series` 参数（如 `online_retail_daily`） |

实测指标（真实数据集，本机复现）：

- 设备监测（AI4I，真实标签）：accuracy **0.8984**、F1-macro **0.5042**；`worn` 类仅 46 条样本、F1 仅 0.106
  —— 真实数据的类别不平衡会显著拉低指标，报告中需如实说明。
- 订单预测（Online Retail 日订单量，374 天）：移动平均 MAPE 35.30%、**Holt-Winters 24.32%**、ARIMA 32.71%，
  `auto` 模式自动选中 Holt-Winters。

数据来源、许可、字段映射、派生公式与诚实提示详见 `datasets/equipment/README.md`、
`datasets/forecast/README.md`、`datasets/m3/README.md`。
