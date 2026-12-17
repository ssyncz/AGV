# AGV Unity 三维数字孪生（智能工厂风格 + 运输过程回放）

本目录是完整的 **Unity 2020.1 工程**，同时支持两种交付形态：

| 形态 | 位置 | 用途 |
|---|---|---|
| **Windows 独立程序** | `D:\python\AGV\unity_twin_build\AGVTwin.exe` | 双击 `D:\python\AGV\启动AGV孪生.bat` 启动 |
| **WebGL 前端嵌入** | `frontend/public/unity-twin/` | 嵌在 Vue 平台“三维孪生”页面，浏览器直接查看 |

前端效果预览（含智能工厂场景和底部运输回放栏）：

![WebGL 三维孪生预览](preview_webgl.png)

## 一、画面风格

三维场景采用**明亮智能工厂 / 智慧仓储**风格，使用程序化几何体与共享材质实时生成：

- 浅灰抛光地坪 + 深色 AGV 行车通道 + 白色虚线/方向箭头 + 黄色安全边界线
- 两侧高架货架，货架上摆满纸箱、胶带、白色标签与蓝色料箱
- 后侧自动化输送线（金属滚筒、机架、纸箱）与 3 台白色多关节机械臂（缓慢摆动）
- 场景中央的 10 个障碍区域自动改造为 7 个货架岛 + 3 个“输送线 + 机械臂”自动化工位
- 后墙 KPI 监控大屏（柱状图/状态灯）与高窗采光
- 4 台 AGV：白色圆角车身、黑色底盘与轮组、蓝色前灯、橙色侧条、状态信标灯；
  有任务时车顶自动出现两层纸箱（带黄色胶带与白色标签），空闲时不载货
- 彩色路线：灰色空驶段、彩色载货段、取货/放货标记；回放时有亮青色行驶轨迹

> 当前是纯代码生成的风格化智能工厂，不依赖外部 FBX/贴图素材。若需要照片级写实效果，可再用 Blender 制作 AGV、货架、机械臂模型替换对应节点，或导入现成 FBX 资产。

## 二、最快查看方式

### 方式 A：在 Vue 前端里查看（WebGL）

1. 按平时方式启动 Django + Vite：

```powershell
C:\Users\ssync\miniconda3\envs\pmp\python.exe run_project.py
```

2. 浏览器打开：

```text
http://127.0.0.1:5173/#/twin
```

也可以从左侧 **调度执行 → 三维孪生**，或 **地图监控** 右上角 **“进入三维孪生”** 进入。

### 方式 B：Windows 独立程序

双击项目根目录：

```text
D:\python\AGV\启动AGV孪生.bat
```

脚本会自动检查后端，必要时启动 Django，然后打开 `AGVTwin.exe`；关闭 exe 后自动停掉它启动的后端。

## 三、三维里播放运输过程

三维画面底部是 **TRANSPORT PLAYBACK** 控制栏（Windows exe 与 WebGL 都可用）：

| 控件 | 作用 |
|---|---|
| `< Work` / `Work >` | 切换当前工单（按 `active_routes` 的 `work_order_id` 分组，并按调度顺序排列任务） |
| `Play / Pause / Resume` | 开始、暂停、继续播放 |
| `Restart` | 从当前工单的第一条任务重新播放 |
| `Speed 1x / 2x / 4x` | 切换播放速度（默认 2x） |
| 进度条 + 百分比 | 显示当前工单全部任务的总进度 |
| 状态文字 | 显示 `Task i/n | AGV-xx | 阶段`，阶段包括：`Empty travel to pickup`、`Picking cargo`、`Loaded travel to dropoff`、`Delivered` |

播放逻辑：

- 选择工单后，工单内的**多台 AGV 同时开始并行运输**：每台 AGV 按自己的 `sequence_number → dispatch_order → task_id` 顺序，同时执行各自的第一条任务；
- 底部状态文字同时显示每台车的进度与阶段，例如 `AGV-04 2/4 Empty | AGV-03 1/3 Loaded | AGV-02 2/3 Empty`；每台车有自己颜色的行驶轨迹线（青、橙、紫等）；
- 同一辆 AGV 送完货后**不会直线返回起点**：它留在送达点，紧接着执行自己的下一顺位任务；后端下发的下一条 `route.nodes` 本身就是从上一个送达点沿道路图（Dijkstra）到下一个取货点的空驶路径，再继续载货到放货点；
- 所有可通行道路边都画成**深色外沿 + 亮白色中心导引线**的 AGV 规定导轨；所有小车（实时任务、并行回放、返程）都只能沿这些导轨逐节点行驶；
- 如果某条路线起点与车辆当前位置不一致，Unity 端会先在自己的道路图（用 `MapNode` + `MapEdge` 重建，遵守 `is_active` 和 `bidirectional`）上跑 Dijkstra，把最短连接路径接在路线前面，保证始终沿道路行驶；
- `EnsureGraphEdges` 会对每条路径做强制校验：任意相邻两点如果没有对应的 `MapEdge`，自动用 Dijkstra 补齐；不可达的跳点直接丢弃，绝不会让小车走直线捷径；
- 当工单内所有 AGV 都完成自己的任务链后，所有参与回放的 AGV 同时按道路图最短路返回各自实时待命节点（例如 `AGV-04 return 1063 -> 1022 via 11 graph nodes`），绝不会直线穿越货架/障碍；
- 实时状态（非回放）下，当后端 `AGV.current_node` 变化时，同样用道路图最短路规划移动，`AgvView` 已移除直线兜底位移；
- `Play / Pause / Resume`、`Restart`、`Speed 1x/2x/4x` 对全部正在回放的 AGV 同时生效；暂停/结束/切换工单后自动恢复实时状态并沿道路返程；
- 当后端 `active_routes` 数据发生变化（例如新调度、状态变化）时回放会自动停止并刷新工单列表；
- 没有活动路线时会提示 `No active routes to play`。

> 当前回放数据来自 `GET /api/v1/map/` 的 `active_routes`（`assigned` / `in_progress` 任务），与二维“地图监控”的工单全程运输动画口径一致。

## 四、项目结构

```text
unity_twin/
├─ Assets/
│  ├─ Scenes/Twin.unity
│  ├─ Scripts/
│  │  ├─ TwinModels.cs            # /api/v1/map/ JSON 结构
│  │  ├─ TwinApiClient.cs         # 轮询接口（WebGL 自动同源）
│  │  ├─ TwinSceneBuilder.cs      # 场景装配、节点、路线、回放状态机、HUD
│  │  ├─ TwinFactory.cs           # 货架/纸箱/输送线/机械臂/大屏环境生成
│  │  ├─ TwinMeshBatch.cs         # 静态几何体合批，减少 WebGL draw call
│  │  ├─ TwinPrimitives.cs        # 程序化 Cube/Cylinder/Sphere/RoundedBox
│  │  ├─ TwinPalette.cs           # 共享材质调色板
│  │  ├─ TwinMaterials.cs         # Built-in / URP 通用材质
│  │  ├─ AgvView.cs               # 圆角 AGV、载货纸箱、实时/回放运动
│  │  ├─ RobotArmAnimator.cs      # 机械臂关节摆动
│  │  ├─ TwinCameraOrbit.cs       # 相机旋转/缩放，HUD 区域防误触
│  │  └─ Billboard.cs             # 文字标签朝向相机
│  ├─ Editor/TwinProjectBuilder.cs
│  └─ WebGLTemplates/AgvTwin/index.html
├─ Packages/manifest.json
├─ ProjectSettings/
├─ preview_webgl.png
├─ .gitignore
└─ README.md
```

根目录配套：

- `启动AGV孪生.bat`
- `scripts/start_unity_twin.ps1`
- `scripts/patch_webgl_wasm_version.py`

## 五、重新打包

### Windows exe

```powershell
& 'C:\Program Files\Unity\Editor\Unity.exe' `
  -batchmode -nographics -quit `
  -projectPath 'D:\python\AGV\unity_twin' `
  -buildTarget StandaloneWindows64 `
  -executeMethod AgvTwin.EditorTools.TwinProjectBuilder.SetupAndBuild `
  -twinBuildOut 'D:\python\AGV\unity_twin_build\AGVTwin.exe' `
  -logFile 'D:\python\AGV\output\unity_twin_build.log'
```

### WebGL（每次构建后必须运行版本补丁）

```powershell
& 'C:\Program Files\Unity\Editor\Unity.exe' `
  -batchmode -nographics -quit `
  -projectPath 'D:\python\AGV\unity_twin' `
  -buildTarget WebGL `
  -executeMethod AgvTwin.EditorTools.TwinProjectBuilder.SetupAndBuildWebGL `
  -twinWebGLOut 'D:\python\AGV\frontend\public\unity-twin' `
  -logFile 'D:\python\AGV\output\unity_twin_webgl.log'

python D:\python\AGV\scripts\patch_webgl_wasm_version.py
```

> 本机编辑器是 `2020.1.0f1`，下载到的 WebGL 模块是 `2020.1.0f1c1`，两者版本号不同，直接加载会报
> `Invalid serialized file version ... Expected version: 2020.1.0f1c1. Actual version: 2020.1.0f1`。
> 补丁脚本会原地把 `.wasm` 中的 c1 版本/修订号改成 f1（长度不变），每次重新打包 WebGL 后都要执行一次。

更新 Vue 生产构建：

```powershell
cd D:\python\AGV\frontend
npm run build
```

## 六、自检与已完成验证

Windows exe：

```powershell
& 'D:\python\AGV\unity_twin_build\AGVTwin.exe' `
  -batchmode -logFile 'D:\python\AGV\output\twin_selftest.log' -twinSelfTest
```

日志应出现：

```text
[TwinSceneBuilder] 地图已加载：节点 76，道路 103，障碍 10，AGV 4，活动路线 10
[TwinSceneBuilder] 自检完成，退出。
```

本次已完成验证：

- Unity 2020.1 编译全部脚本通过，Windows exe 与 WebGL 均重新打包成功；
- WebGL 在 `http://127.0.0.1:5173/#/twin` 正常加载，无 Unity 报错；
- 场景显示智能工厂货架、输送线、机械臂、监控大屏、载货 AGV 与 76 节点 / 103 道路 / 10 障碍 / 4 AGV / 10 活动路线；
- 实际点击三维画面底部 **Play**：按钮变为 **Pause**，进度条增长，AGV 沿路线移动并显示任务/AGV/阶段（如 `Task 1/10 | AGV-04 | Loaded travel to dropoff`）；
- 实际点击 **Pause** 与 **Speed**：按钮变为 **Resume**，倍速从 2x 切到 4x，播放暂停/继续正常；
- 多 AGV 并行回放：点击 Play 后 AGV-04、AGV-03、AGV-02 同时沿各自道路行驶（界面同时显示 `AGV-04 2/4 Empty | AGV-03 1/3 Loaded | AGV-02 2/3 Empty` 等状态，三台车各自带着不同颜色的轨迹线并行前进）；每台车连续完成自己的全部任务链，没有出现直线返程；全部完成后日志输出道路图返程路径：
  `AGV-04 return 1063 -> 1022 via 11 graph nodes`、`AGV-03 return 1032 -> 1055 via 9 graph nodes`、`AGV-02 return 1044 -> 1041 via 4 graph nodes`；
- 停止回放/中途切换工单时同样按道路图返程（如 `AGV-04 return 1055 -> 1022 via 14 graph nodes`），逐帧截图确认 AGV 始终沿白色导轨边逐节点行驶，没有离开道路边；
- “调度执行 → 三维孪生”标签和“地图监控 → 进入三维孪生”入口可用。

## 七、常见问题

| 现象 | 处理 |
|---|---|
| 三维页面加载后没有场景 | 查看浏览器 Console；确认 `frontend/public/unity-twin/Build/` 完整并执行过 wasm 版本补丁 |
| `Invalid serialized file version` | 运行 `python scripts\patch_webgl_wasm_version.py` 后强制刷新 |
| 三维画面底部看不到回放按钮 | 浏览器窗口过小导致 iframe 过矮；放大窗口或点击三维页面右上角“新窗口打开”/“全屏” |
| 点击底部按钮没反应 | 请确保点的是 Unity 画面底部的深色控制栏（不是页面外面）；必要时先点击一下画面再点按钮 |
| 自定义控制栏文字为英文 | WebGL 内置 Arial 不支持中文动态字库，因此 3D 内使用英文；Vue 外层界面仍为中文 |
| 相机旋转不生效 | 右键或空白区域左键拖动；新版 Unity 需把 Active Input Handling 设为 Both |
| 另一台电脑访问 | Django 启动 `0.0.0.0:8000` 并加入 `DJANGO_ALLOWED_HOSTS`；Vite 用 `--host 0.0.0.0`；生产环境同源代理 `/api` 与 `/unity-twin` |

## 八、可继续扩展

- 点选 AGV / 节点弹出详情面板
- 从三维界面触发 `POST /api/v1/path-planning/` 或调度接口
- 导入 Blender/FBX 写实模型与 PBR 贴图替换程序化外观
- 后端接入 Django Channels WebSocket 做真实实时推送
- 接入真实 AGV 连续坐标遥测，替代节点级位置
