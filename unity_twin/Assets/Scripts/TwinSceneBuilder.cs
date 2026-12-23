using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace AgvTwin
{
    /// <summary>
    /// 挂在 TwinBootstrap 上。运行时生成智能工厂环境、地图节点、障碍、AGV 与活动路线，
    /// 并提供运输过程回放控件（工单切换、播放/暂停、重播、倍速）。
    /// </summary>
    public class TwinSceneBuilder : MonoBehaviour
    {
        [Header("后端")]
        public string backendUrl = "http://127.0.0.1:8000";
        public float pollSeconds = 1.5f;

        [Header("地图比例（seed_demo: 12x8 格，每格 4m）")]
        public float cellSize = 4.0f;
        public int gridCols = 12;
        public int gridRows = 8;

        private static readonly Color[] RoutePalette =
        {
            new Color(0.02f, 0.60f, 0.56f),
            new Color(0.08f, 0.43f, 0.86f),
            new Color(0.50f, 0.28f, 0.82f),
            new Color(0.90f, 0.54f, 0.06f),
            new Color(0.06f, 0.62f, 0.32f),
            new Color(0.88f, 0.25f, 0.23f),
        };

        private class PlaybackWait
        {
            public float triggerDistance;
            public float seconds;
            public string reason;
            public int order;
        }

        private class PlaybackGroup
        {
            public string id;
            public string label;
            public List<ActiveRouteDto> routes = new List<ActiveRouteDto>();
        }

        private readonly Dictionary<int, MapNodeDto> nodeById = new Dictionary<int, MapNodeDto>();
        private readonly Dictionary<int, Vector3> nodePositions = new Dictionary<int, Vector3>();
        private readonly Dictionary<string, AgvView> agvViews = new Dictionary<string, AgvView>();

        private TwinApiClient api;
        private Transform environmentRoot;
        private Transform staticRoot;
        private Transform routesRoot;
        private Transform agvsRoot;
        private Font uiFont;
        private GUIStyle titleStyle;
        private GUIStyle subStyle;
        private GUIStyle smallStyle;
        private GUIStyle buttonStyle;
        private GUIStyle playbackTitleStyle;
        private Texture2D whiteTexture;
        private bool stylesReady;

        private string lastStaticSignature = string.Empty;
        private string lastRouteSignature = string.Empty;
        private string lastError = string.Empty;
        private bool connected;
        private bool firstSnapshotLogged;

        private readonly List<PlaybackGroup> playbackGroups = new List<PlaybackGroup>();
        private string playbackGroupsSignature = string.Empty;
        private int selectedGroupIndex = 0;
        private bool playbackActive;
        private bool playbackPlaying;
        private bool workOrderMenuOpen;
        private float playbackSpeed = 2f;
        private string playbackMessage = "Select work order, press Play";
        private readonly List<AgvPlaybackState> playbackStates = new List<AgvPlaybackState>();
        private readonly List<List<ActiveRouteDto>> playbackWaves = new List<List<ActiveRouteDto>>();
        private int currentWaveIndex = 0;
        private readonly HashSet<string> currentWaveAgvCodes = new HashSet<string>();
        private readonly Dictionary<string, LineRenderer> playbackTrails = new Dictionary<string, LineRenderer>();
        private static readonly Color[] PlaybackTrailPalette =
        {
            new Color(0.00f, 0.72f, 1.00f),
            new Color(1.00f, 0.66f, 0.10f),
            new Color(0.55f, 0.35f, 1.00f),
            new Color(0.15f, 0.90f, 0.45f),
            new Color(1.00f, 0.35f, 0.35f),
            new Color(0.90f, 0.90f, 0.90f),
        };

        private class AgvPlaybackState
        {
            public string agvCode;
            public AgvView view;
            public AgvDto agv;
            public List<ActiveRouteDto> routes = new List<ActiveRouteDto>();
            public int routeIndex = -1;
            public int finishedRouteCount = 0;
            public ActiveRouteDto route;
            public List<int> nodeIds;
            public List<Vector3> points;
            public float distance = 0f;
            public float totalDistance = 0f;
            public float pickupDistance = 0f;
            public int pickupIndex = 0;
            public float baseSpeed = 6f;
            public string stage = "Ready";
            public bool finished = false;
            public LineRenderer trail;
            public Color trailColor = Color.cyan;
            public List<PlaybackWait> waits = new List<PlaybackWait>();
            public int nextWaitIndex = 0;
            public float waitRemaining = 0f;
            public float waitTotal = 0f;
            public string waitReason = string.Empty;
        }

        private readonly Dictionary<string, int> playbackAgvNodes = new Dictionary<string, int>();
        private readonly Dictionary<string, AgvDto> lastAgvByCode = new Dictionary<string, AgvDto>();
        private readonly Dictionary<string, int> agvLogicalNodeIds = new Dictionary<string, int>();
        private readonly Dictionary<int, List<GraphArc>> graphAdjacency = new Dictionary<int, List<GraphArc>>();
        private int repositionKeySeed = 0;

        private class GraphArc
        {
            public int to;
            public float distance;
        }

        public static Rect HudTopScreenRect = new Rect(0f, 0f, 0f, 0f);
        public static Rect HudBottomScreenRect = new Rect(0f, 0f, 0f, 0f);

        private void Awake()
        {
#if !UNITY_WEBGL || UNITY_EDITOR
            Application.targetFrameRate = 60;
#endif
            TwinPalette.Init();
            uiFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
#if !UNITY_WEBGL || UNITY_EDITOR
            if (uiFont == null)
            {
                uiFont = Font.CreateDynamicFontFromOSFont(new[] { "Arial" }, 14);
            }
#endif
            EnsureEnvironment();

            api = GetComponent<TwinApiClient>();
            if (api == null) api = gameObject.AddComponent<TwinApiClient>();
            api.baseUrl = backendUrl;
            api.pollInterval = pollSeconds;
        }

        private void Start()
        {
            api.OnSnapshot += HandleSnapshot;
            api.OnError += HandleError;
        }

        private void OnDestroy()
        {
            if (api != null)
            {
                api.OnSnapshot -= HandleSnapshot;
                api.OnError -= HandleError;
            }
        }

        private void EnsureEnvironment()
        {
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.90f, 0.91f, 0.92f);
            RenderSettings.ambientEquatorColor = new Color(0.74f, 0.75f, 0.77f);
            RenderSettings.ambientGroundColor = new Color(0.54f, 0.55f, 0.57f);
            QualitySettings.shadowDistance = 80f;

            Light light = FindObjectOfType<Light>();
            if (light == null)
            {
                GameObject lightObject = new GameObject("Directional Light");
                light = lightObject.AddComponent<Light>();
            }
            light.type = LightType.Directional;
            light.color = new Color(1.0f, 0.965f, 0.91f);
            light.intensity = 1.35f;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = 0.62f;
            light.transform.rotation = Quaternion.Euler(48f, -32f, 0f);

            Camera cam = Camera.main;
            if (cam == null)
            {
                GameObject cameraObject = new GameObject("Main Camera");
                cameraObject.tag = "MainCamera";
                cam = cameraObject.AddComponent<Camera>();
                cameraObject.AddComponent<AudioListener>();
            }
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.78f, 0.82f, 0.86f);
            cam.fieldOfView = 42f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 400f;

            TwinCameraOrbit orbit = cam.GetComponent<TwinCameraOrbit>();
            if (orbit == null) orbit = cam.gameObject.AddComponent<TwinCameraOrbit>();
            orbit.target = new Vector3(
                (gridCols - 1) * cellSize * 0.5f, 1.0f, (gridRows - 1) * cellSize * 0.5f + 0.5f
            );
            orbit.yaw = 0f;
            orbit.pitch = 39f;
            orbit.distance = 59f;
            orbit.minDistance = 14f;
            orbit.maxDistance = 95f;

            environmentRoot = new GameObject("FactoryEnvironment").transform;
            staticRoot = new GameObject("MapData").transform;
            routesRoot = new GameObject("ActiveRoutes").transform;
            agvsRoot = new GameObject("AGVs").transform;

            TwinFactory.BuildFactory(environmentRoot, cellSize, gridCols, gridRows, uiFont);

        }

        private void Update()
        {
            UpdatePlayback(Time.deltaTime);
        }

        private void HandleSnapshot(MapPayloadDto payload)
        {
            connected = true;
            lastError = string.Empty;

            nodeById.Clear();
            nodePositions.Clear();
            if (payload.nodes != null)
            {
                foreach (MapNodeDto node in payload.nodes)
                {
                    nodeById[node.id] = node;
                    nodePositions[node.id] = GridToWorld(node.x, node.y, 0f);
                }
            }

            string staticSignature = BuildStaticSignature(payload);
            if (staticSignature != lastStaticSignature)
            {
                lastStaticSignature = staticSignature;
                BuildGraph(payload);
                RebuildStaticMap(payload);
            }

            RebuildPlaybackGroups(payload);
            UpdateAgvs(payload);

            string routeSignature = BuildRouteSignature(payload);
            if (routeSignature != lastRouteSignature)
            {
                lastRouteSignature = routeSignature;
                RebuildRoutes(payload);
            }

            if (!firstSnapshotLogged)
            {
                firstSnapshotLogged = true;
                int nodeCount = payload.nodes != null ? payload.nodes.Length : 0;
                int edgeCount = payload.edges != null ? payload.edges.Length : 0;
                int obstacleCount = payload.obstacles != null ? payload.obstacles.Length : 0;
                int agvCount = payload.agvs != null ? payload.agvs.Length : 0;
                int routeCount = payload.active_routes != null ? payload.active_routes.Length : 0;
                Debug.Log(string.Format(
                    "[TwinSceneBuilder] 地图已加载：节点 {0}，道路 {1}，障碍 {2}，AGV {3}，活动路线 {4}",
                    nodeCount, edgeCount, obstacleCount, agvCount, routeCount
                ));
#if !UNITY_WEBGL || UNITY_EDITOR
                if (HasCommandLineArg("-twinSelfTest"))
                {
                    Invoke("FinishSelfTest", 0.8f);
                }
#endif
            }
        }

        private void FinishSelfTest()
        {
            Debug.Log("[TwinSceneBuilder] 自检完成，退出。");
            Application.Quit(0);
        }

        private static bool HasCommandLineArg(string name)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return false;
#else
            string[] args = System.Environment.GetCommandLineArgs();
            foreach (string arg in args)
            {
                if (arg == name) return true;
            }
            return false;
#endif
        }

        private void HandleError(string message)
        {
            connected = false;
            lastError = message;
        }

        private Vector3 GridToWorld(float x, float y, float height)
        {
            return new Vector3(x * cellSize, height, y * cellSize);
        }

        private string BuildStaticSignature(MapPayloadDto payload)
        {
            StringBuilder builder = new StringBuilder();
            builder.Append("N").Append(payload.nodes != null ? payload.nodes.Length : 0).Append("|");
            if (payload.nodes != null)
            {
                foreach (MapNodeDto node in payload.nodes)
                {
                    builder.Append(node.id).Append(':')
                        .Append(node.code).Append(':')
                        .Append(node.node_type).Append(':')
                        .Append(node.x.ToString("F2", CultureInfo.InvariantCulture)).Append(':')
                        .Append(node.y.ToString("F2", CultureInfo.InvariantCulture)).Append(';');
                }
            }
            builder.Append("|O").Append(payload.obstacles != null ? payload.obstacles.Length : 0).Append("|");
            if (payload.obstacles != null)
            {
                foreach (MapObstacleDto obstacle in payload.obstacles)
                {
                    builder.Append(obstacle.id).Append(':')
                        .Append(obstacle.code).Append(':')
                        .Append(obstacle.is_active ? '1' : '0').Append(':')
                        .Append(obstacle.x.ToString("F2", CultureInfo.InvariantCulture)).Append(':')
                        .Append(obstacle.y.ToString("F2", CultureInfo.InvariantCulture)).Append(':')
                        .Append(obstacle.width.ToString("F2", CultureInfo.InvariantCulture)).Append(':')
                        .Append(obstacle.height.ToString("F2", CultureInfo.InvariantCulture)).Append(';');
                }
            }
            builder.Append("|E").Append(payload.edges != null ? payload.edges.Length : 0);
            return builder.ToString();
        }

        private string BuildRouteSignature(MapPayloadDto payload)
        {
            if (payload.active_routes == null || payload.active_routes.Length == 0) return "0";
            StringBuilder builder = new StringBuilder();
            foreach (ActiveRouteDto route in payload.active_routes)
            {
                builder.Append(route.task_id).Append(':')
                    .Append(route.agv_id.HasValue ? route.agv_id.Value : 0).Append(':')
                    .Append(route.agv_code).Append(':')
                    .Append(route.status).Append(':');
                if (route.route != null && route.route.nodes != null)
                {
                    foreach (int nodeId in route.route.nodes) builder.Append(nodeId).Append(',');
                }
                AppendRouteTimingSignature(builder, route);
                builder.Append(';');
            }
            return builder.ToString();
        }

        private void AppendRouteTimingSignature(StringBuilder builder, ActiveRouteDto route)
        {
            if (builder == null || route == null) return;
            builder.Append('|').Append(route.estimated_duration.ToString("F2", CultureInfo.InvariantCulture));
            if (route.route != null && route.route.legs != null)
            {
                foreach (RouteLegDto leg in route.route.legs)
                {
                    if (leg == null) continue;
                    builder.Append(':').Append(leg.from_node).Append('>').Append(leg.to_node)
                        .Append('@').Append(leg.travel_seconds.ToString("F2", CultureInfo.InvariantCulture))
                        .Append('/').Append(leg.wait_seconds.ToString("F2", CultureInfo.InvariantCulture))
                        .Append('/').Append(leg.edge_wait_seconds.ToString("F2", CultureInfo.InvariantCulture))
                        .Append('/').Append(leg.node_wait_seconds.ToString("F2", CultureInfo.InvariantCulture));
                }
            }
            if (route.route != null && route.route.waits != null)
            {
                builder.Append('|');
                foreach (RouteWaitDto wait in route.route.waits)
                {
                    if (wait == null) continue;
                    builder.Append(wait.node_id).Append(':')
                        .Append(wait.seconds.ToString("F2", CultureInfo.InvariantCulture)).Append(':')
                        .Append(wait.reason ?? string.Empty).Append(';');
                }
            }
        }

        private void RebuildStaticMap(MapPayloadDto payload)
        {
            ClearChildren(staticRoot);

            // 可通行路网：外沿深色导轨 + 内部亮色导引线，明确标出所有 AGV 允许行驶的道路边。
            TwinMeshBatch edgeOutlineBatch = new TwinMeshBatch();
            TwinMeshBatch edgeGuideBatch = new TwinMeshBatch();
            if (payload.edges != null)
            {
                foreach (MapEdgeDto edge in payload.edges)
                {
                    if (!edge.is_active) continue;
                    Vector3 from;
                    Vector3 to;
                    if (!nodePositions.TryGetValue(edge.start_node, out from)) continue;
                    if (!nodePositions.TryGetValue(edge.end_node, out to)) continue;
                    edgeOutlineBatch.AddFlatLine(from, to, 0.26f, 0.022f);
                    edgeGuideBatch.AddFlatLine(from, to, 0.075f, 0.024f);
                }
            }
            edgeOutlineBatch.Build("GraphEdgeOutlines", staticRoot, TwinPalette.EdgeLine, false, true);
            edgeGuideBatch.Build("GraphEdgeGuides", staticRoot, TwinPalette.EdgeGuide, false, true);

            // 障碍区域：自动改造成货架岛或输送线 + 机械臂单元
            ObstacleBatches obstacleBatches = new ObstacleBatches();
            if (payload.obstacles != null)
            {
                int obstacleIndex = 0;
                foreach (MapObstacleDto obstacle in payload.obstacles)
                {
                    if (!obstacle.is_active) continue;
                    TwinFactory.AddObstacle(obstacleBatches, obstacle, obstacleIndex, cellSize, staticRoot);
                    obstacleIndex++;
                }
            }
            TwinFactory.FinishObstacleBatches(obstacleBatches, staticRoot);

            // 节点：地面彩色圆盘 + 站点提示
            TwinMeshBatch pickupDiscs = new TwinMeshBatch();
            TwinMeshBatch dropoffDiscs = new TwinMeshBatch();
            TwinMeshBatch parkingDiscs = new TwinMeshBatch();
            TwinMeshBatch chargingDiscs = new TwinMeshBatch();
            TwinMeshBatch intersectionDiscs = new TwinMeshBatch();
            TwinMeshBatch stationRings = new TwinMeshBatch();

            if (payload.nodes != null)
            {
                foreach (MapNodeDto node in payload.nodes)
                {
                    if (!node.is_active) continue;
                    Vector3 position;
                    if (!nodePositions.TryGetValue(node.id, out position)) continue;
                    bool isStation = node.node_type != "intersection";

                    if (node.node_type == "pickup")
                    {
                        pickupDiscs.AddFlatDisc(position, 0.62f, 0.038f, 24);
                        stationRings.AddFlatRing(position, 0.62f, 0.72f, 0.040f, 28);
                    }
                    else if (node.node_type == "dropoff")
                    {
                        dropoffDiscs.AddFlatDisc(position, 0.62f, 0.038f, 24);
                        stationRings.AddFlatRing(position, 0.62f, 0.72f, 0.040f, 28);
                    }
                    else if (node.node_type == "parking")
                    {
                        parkingDiscs.AddFlatDisc(position, 0.62f, 0.038f, 24);
                        stationRings.AddFlatRing(position, 0.62f, 0.72f, 0.040f, 28);
                    }
                    else if (node.node_type == "charging")
                    {
                        chargingDiscs.AddFlatDisc(position, 0.62f, 0.038f, 24);
                        stationRings.AddFlatRing(position, 0.62f, 0.72f, 0.040f, 28);
                    }
                    else
                    {
                        intersectionDiscs.AddFlatDisc(position, 0.13f, 0.026f, 12);
                    }

                    if (isStation)
                    {
                        CreateWorldLabel(
                            staticRoot, node.code,
                            new Vector3(position.x, 1.30f, position.z),
                            new Color(0.05f, 0.10f, 0.14f),
                            0.065f
                        );
                    }

                    if (node.code == "CHARGE")
                    {
                        Vector3 chargerPos = new Vector3(position.x - 1.25f, 0f, position.z - 1.25f);
                        TwinPrimitives.CreateCube(staticRoot, "ChargerBody", new Vector3(chargerPos.x, 0.85f, chargerPos.z), new Vector3(0.45f, 1.70f, 0.35f), TwinPalette.RobotJoint);
                        TwinPrimitives.CreateCube(staticRoot, "ChargerScreen", new Vector3(chargerPos.x, 1.25f, chargerPos.z + 0.19f), new Vector3(0.30f, 0.38f, 0.03f), TwinPalette.AgvCyan);
                        TwinPrimitives.CreateCube(staticRoot, "ChargerStrip", new Vector3(chargerPos.x, 0.55f, chargerPos.z + 0.19f), new Vector3(0.26f, 0.08f, 0.03f), TwinPalette.AgvOrange);
                    }
                }
            }

            pickupDiscs.Build("NodePickup", staticRoot, TwinPalette.NodePickup, false, true);
            dropoffDiscs.Build("NodeDropoff", staticRoot, TwinPalette.NodeDropoff, false, true);
            parkingDiscs.Build("NodeParking", staticRoot, TwinPalette.NodeParking, false, true);
            chargingDiscs.Build("NodeCharging", staticRoot, TwinPalette.NodeCharging, false, true);
            intersectionDiscs.Build("NodeIntersection", staticRoot, TwinPalette.NodeIntersection, false, true);
            stationRings.Build("StationRings", staticRoot, TwinPalette.StationRing, false, true);
        }

        private void UpdateAgvs(MapPayloadDto payload)
        {
            Dictionary<int, ActiveRouteDto> inProgressByAgv = new Dictionary<int, ActiveRouteDto>();
            if (payload.active_routes != null)
            {
                foreach (ActiveRouteDto route in payload.active_routes)
                {
                    if (route.status != "in_progress" || !route.agv_id.HasValue) continue;
                    if (route.route == null || route.route.nodes == null) continue;
                    inProgressByAgv[route.agv_id.Value] = route;
                }
            }

            HashSet<string> seen = new HashSet<string>();
            if (payload.agvs != null)
            {
                foreach (AgvDto agv in payload.agvs)
                {
                    seen.Add(agv.code);
                    lastAgvByCode[agv.code] = agv;
                    Vector3 target;
                    if (!nodePositions.TryGetValue(agv.current_node, out target))
                    {
                        target = agv.current_node_detail != null
                            ? GridToWorld(agv.current_node_detail.x, agv.current_node_detail.y, 0f)
                            : Vector3.zero;
                    }

                    AgvView view;
                    bool isNew = false;
                    if (!agvViews.TryGetValue(agv.code, out view))
                    {
                        GameObject agvObject = new GameObject("AGV_" + agv.code);
                        agvObject.transform.SetParent(agvsRoot, false);
                        agvObject.transform.position = target;
                        view = agvObject.AddComponent<AgvView>();
                        view.Build(agv.code, uiFont, target);
                        agvViews[agv.code] = view;
                        isNew = true;
                    }
                    if (isNew || !agvLogicalNodeIds.ContainsKey(agv.code))
                    {
                        agvLogicalNodeIds[agv.code] = agv.current_node;
                    }

                    view.Apply(agv, target, agv.speed);
                    if (playbackAgvNodes.ContainsKey(agv.code)) continue;

                    ActiveRouteDto inProgressRoute;
                    if (inProgressByAgv.TryGetValue(agv.id, out inProgressRoute))
                    {
                        List<int> ids = BuildPlaybackNodeIds(inProgressRoute);
                        if (ids.Count >= 2)
                        {
                            int startNode = FindNearestNodeId(view.transform.position);
                            ids = PrependGraphPath(ids, startNode);
                            List<Vector3> routePoints = NodeIdsToPoints(ids);
                            if (routePoints.Count >= 2)
                            {
                                view.FollowRoute(inProgressRoute.task_id, routePoints, agv.speed);
                                agvLogicalNodeIds[agv.code] = ids[ids.Count - 1];
                                continue;
                            }
                        }
                    }

                    int logicalNode;
                    if (!agvLogicalNodeIds.TryGetValue(agv.code, out logicalNode))
                    {
                        logicalNode = agv.current_node;
                        agvLogicalNodeIds[agv.code] = logicalNode;
                    }
                    if (agv.current_node != logicalNode)
                    {
                        int startNode = FindNearestNodeId(view.transform.position);
                        List<int> path = PlanNodePath(startNode, agv.current_node);
                        if (path != null && path.Count >= 2)
                        {
                            view.FollowRoute(--repositionKeySeed, NodeIdsToPoints(path), Mathf.Max(2.5f, agv.speed * 2.5f));
                            agvLogicalNodeIds[agv.code] = agv.current_node;
                        }
                        else if (path != null && path.Count == 1)
                        {
                            agvLogicalNodeIds[agv.code] = agv.current_node;
                        }
                    }
                }
            }

            List<string> staleCodes = new List<string>();
            foreach (KeyValuePair<string, AgvView> pair in agvViews)
            {
                if (!seen.Contains(pair.Key)) staleCodes.Add(pair.Key);
            }
            foreach (string code in staleCodes)
            {
                if (playbackAgvNodes.ContainsKey(code))
                {
                    StopPlaybackInternal(true, true);
                }
                Destroy(agvViews[code].gameObject);
                agvViews.Remove(code);
                playbackAgvNodes.Remove(code);
                agvLogicalNodeIds.Remove(code);
                lastAgvByCode.Remove(code);
            }
        }

        private List<int> BuildPlaybackNodeIds(ActiveRouteDto route)
        {
            List<int> ids = new List<int>();
            if (route == null || route.route == null || route.route.nodes == null) return ids;
            foreach (int nodeId in route.route.nodes)
            {
                if (!nodePositions.ContainsKey(nodeId)) continue;
                if (ids.Count > 0 && ids[ids.Count - 1] == nodeId) continue;
                ids.Add(nodeId);
            }
            return EnsureGraphEdges(ids);
        }

        private List<Vector3> BuildRoutePoints(ActiveRouteDto route)
        {
            List<Vector3> points = new List<Vector3>();
            List<int> ids = BuildPlaybackNodeIds(route);
            for (int i = 0; i < ids.Count; i++)
            {
                points.Add(nodePositions[ids[i]]);
            }
            return points;
        }

        private void BuildGraph(MapPayloadDto payload)
        {
            graphAdjacency.Clear();
            if (payload.edges == null) return;
            foreach (MapEdgeDto edge in payload.edges)
            {
                if (!edge.is_active) continue;
                if (!nodePositions.ContainsKey(edge.start_node) || !nodePositions.ContainsKey(edge.end_node)) continue;
                float distance = Mathf.Max(0.1f, edge.distance);
                AddGraphArc(edge.start_node, edge.end_node, distance);
                if (edge.bidirectional) AddGraphArc(edge.end_node, edge.start_node, distance);
            }
        }

        private void AddGraphArc(int fromNode, int toNode, float distance)
        {
            List<GraphArc> arcs;
            if (!graphAdjacency.TryGetValue(fromNode, out arcs))
            {
                arcs = new List<GraphArc>();
                graphAdjacency[fromNode] = arcs;
            }
            GraphArc arc = new GraphArc();
            arc.to = toNode;
            arc.distance = distance;
            arcs.Add(arc);
        }

        private List<int> PlanNodePath(int fromNodeId, int toNodeId)
        {
            if (fromNodeId == toNodeId) return nodePositions.ContainsKey(fromNodeId) ? new List<int> { fromNodeId } : null;
            if (!nodePositions.ContainsKey(fromNodeId) || !nodePositions.ContainsKey(toNodeId)) return null;
            if (graphAdjacency.Count == 0) return null;

            Dictionary<int, float> dist = new Dictionary<int, float>();
            Dictionary<int, int> prev = new Dictionary<int, int>();
            HashSet<int> visited = new HashSet<int>();
            foreach (int id in nodePositions.Keys) dist[id] = float.MaxValue;
            dist[fromNodeId] = 0f;

            while (true)
            {
                int current = -1;
                float best = float.MaxValue;
                foreach (KeyValuePair<int, float> pair in dist)
                {
                    if (!visited.Contains(pair.Key) && pair.Value < best) { best = pair.Value; current = pair.Key; }
                }
                if (current == -1 || current == toNodeId) break;
                visited.Add(current);
                List<GraphArc> arcs;
                if (!graphAdjacency.TryGetValue(current, out arcs)) continue;
                for (int i = 0; i < arcs.Count; i++)
                {
                    GraphArc arc = arcs[i];
                    if (visited.Contains(arc.to)) continue;
                    float candidate = best + arc.distance;
                    if (candidate < dist[arc.to]) { dist[arc.to] = candidate; prev[arc.to] = current; }
                }
            }

            if (!prev.ContainsKey(toNodeId)) return null;
            List<int> path = new List<int>();
            int node = toNodeId;
            while (true)
            {
                path.Add(node);
                if (node == fromNodeId) break;
                int parent;
                if (!prev.TryGetValue(node, out parent)) return null;
                node = parent;
            }
            path.Reverse();
            return path;
        }

        private bool HasGraphEdge(int fromNode, int toNode)
        {
            List<GraphArc> arcs;
            if (!graphAdjacency.TryGetValue(fromNode, out arcs)) return false;
            for (int i = 0; i < arcs.Count; i++)
            {
                if (arcs[i].to == toNode) return true;
            }
            return false;
        }

        /// <summary>
        /// 强制所有路径的每一段都必须是道路图中的合法边（方向也遵守 bidirectional）。
        /// 如果数据里出现跳点，自动用 Dijkstra 最短路补齐；确实不可达的跳点会被丢弃，绝不直线穿越。
        /// </summary>
        private List<int> EnsureGraphEdges(List<int> ids)
        {
            if (ids == null || ids.Count == 0) return new List<int>();
            if (graphAdjacency.Count == 0) return new List<int>(ids);
            List<int> result = new List<int>();
            result.Add(ids[0]);
            for (int i = 1; i < ids.Count; i++)
            {
                int from = result[result.Count - 1];
                int to = ids[i];
                if (from == to) continue;
                if (HasGraphEdge(from, to))
                {
                    result.Add(to);
                    continue;
                }
                List<int> connector = PlanNodePath(from, to);
                if (connector == null || connector.Count < 2) continue;
                for (int k = 1; k < connector.Count; k++)
                {
                    if (result[result.Count - 1] != connector[k]) result.Add(connector[k]);
                }
            }
            return result;
        }

        private int FindNearestNodeId(Vector3 position)
        {
            int bestId = 0;
            float bestSq = float.MaxValue;
            foreach (KeyValuePair<int, Vector3> pair in nodePositions)
            {
                float dx = pair.Value.x - position.x;
                float dz = pair.Value.z - position.z;
                float sq = dx * dx + dz * dz;
                if (sq < bestSq) { bestSq = sq; bestId = pair.Key; }
            }
            return bestId;
        }

        private List<int> PrependGraphPath(List<int> routeIds, int fromNodeId)
        {
            List<int> result = new List<int>();
            if (routeIds == null || routeIds.Count == 0) return result;
            if (fromNodeId <= 0 || fromNodeId == routeIds[0] || !nodePositions.ContainsKey(fromNodeId))
            {
                result.AddRange(routeIds);
                return result;
            }
            List<int> connector = PlanNodePath(fromNodeId, routeIds[0]);
            if (connector == null || connector.Count == 0) { result.AddRange(routeIds); return result; }
            result.AddRange(connector);
            for (int i = 1; i < routeIds.Count; i++)
            {
                if (result[result.Count - 1] != routeIds[i]) result.Add(routeIds[i]);
            }
            return EnsureGraphEdges(result);
        }

        private List<Vector3> NodeIdsToPoints(List<int> ids)
        {
            List<Vector3> points = new List<Vector3>();
            if (ids == null) return points;
            for (int i = 0; i < ids.Count; i++)
            {
                Vector3 point;
                if (nodePositions.TryGetValue(ids[i], out point)) points.Add(point);
            }
            return points;
        }

        private int GetPickupNodeId(ActiveRouteDto route)
        {
            if (route == null) return 0;
            if (route.route != null && route.route.pickup_node.HasValue) return route.route.pickup_node.Value;
            return route.pickup_node;
        }

        private void RebuildRoutes(MapPayloadDto payload)
        {
            ClearChildren(routesRoot);
            if (payload.active_routes == null) return;

            PlaybackGroup selectedGroup = GetSelectedGroup();
            List<ActiveRouteDto> displayRoutes = selectedGroup != null && selectedGroup.routes.Count > 0
                ? selectedGroup.routes
                : new List<ActiveRouteDto>(payload.active_routes);
            int colorIndex = 0;
            foreach (ActiveRouteDto route in displayRoutes)
            {
                List<int> ids = BuildPlaybackNodeIds(route);
                if (ids.Count < 2) continue;
                List<Vector3> points = new List<Vector3>();
                for (int i = 0; i < ids.Count; i++) points.Add(nodePositions[ids[i]]);

                int pickupId = GetPickupNodeId(route);
                int pickupIndex = ids.IndexOf(pickupId);
                if (pickupIndex < 0) pickupIndex = 0;

                Color routeColor = RoutePalette[colorIndex % RoutePalette.Length];
                colorIndex++;

                if (pickupIndex > 0)
                {
                    List<Vector3> deadhead = new List<Vector3>();
                    for (int i = 0; i <= pickupIndex; i++)
                    {
                        deadhead.Add(new Vector3(points[i].x, 0.11f, points[i].z));
                    }
                    if (deadhead.Count >= 2)
                    {
                        CreateLine(
                            routesRoot, "Route_" + route.task_id + "_Deadhead",
                            deadhead, TwinPalette.RouteDeadhead.color, 0.22f, TwinPalette.RouteDeadhead
                        );
                    }
                }

                List<Vector3> loaded = new List<Vector3>();
                for (int i = pickupIndex; i < points.Count; i++)
                {
                    loaded.Add(new Vector3(points[i].x, 0.13f, points[i].z));
                }
                if (loaded.Count >= 2)
                {
                    CreateLine(
                        routesRoot, "Route_" + route.task_id + "_Loaded",
                        loaded, routeColor, 0.38f
                    );
                }

                CreateRouteMarker("Pickup_" + route.task_id, points[pickupIndex], TwinPalette.NodePickup, "PICK");
                CreateRouteMarker("Dropoff_" + route.task_id, points[points.Count - 1], TwinMaterials.Unlit(routeColor), "DROP");
            }
            SetStaticRouteLinesVisible(false);
        }

        private void SetStaticRouteLinesVisible(bool visible)
        {
            if (routesRoot == null) return;
            LineRenderer[] lines = routesRoot.GetComponentsInChildren<LineRenderer>(true);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i] != null) lines[i].enabled = visible;
            }
        }

        private void CreateRouteMarker(string name, Vector3 position, Material material, string label)
        {
            TwinPrimitives.CreateCylinder(
                routesRoot, name,
                new Vector3(position.x, 0.06f, position.z),
                new Vector3(1.10f, 0.03f, 1.10f), material
            );
            CreateWorldLabel(
                routesRoot, label,
                new Vector3(position.x, 1.05f, position.z),
                new Color(0.05f, 0.10f, 0.14f), 0.050f
            );
        }

        private LineRenderer CreateLine(
            Transform parent, string name, List<Vector3> points,
            Color color, float width, Material sharedMaterial = null
        )
        {
            if (points == null || points.Count < 2) return null;
            GameObject lineObject = new GameObject(name);
            lineObject.transform.SetParent(parent, false);
            LineRenderer line = lineObject.AddComponent<LineRenderer>();
            line.useWorldSpace = true;
            line.positionCount = points.Count;
            line.SetPositions(points.ToArray());
            line.startWidth = width;
            line.endWidth = width;
            line.numCapVertices = 4;
            line.numCornerVertices = 4;
            line.alignment = LineAlignment.View;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.startColor = color;
            line.endColor = color;
            line.sharedMaterial = sharedMaterial != null ? sharedMaterial : TwinMaterials.Unlit(color);
            return line;
        }

        private void CreateWorldLabel(
            Transform parent, string text, Vector3 position, Color color, float characterSize
        )
        {
            GameObject labelObject = new GameObject("Label_" + text);
            labelObject.transform.SetParent(parent, false);
            labelObject.transform.position = position;
            TextMesh textMesh = labelObject.AddComponent<TextMesh>();
            textMesh.font = uiFont;
            textMesh.fontSize = 48;
            textMesh.characterSize = characterSize;
            textMesh.anchor = TextAnchor.MiddleCenter;
            textMesh.alignment = TextAlignment.Center;
            textMesh.color = color;
            textMesh.text = text;
            MeshRenderer labelRenderer = labelObject.GetComponent<MeshRenderer>();
            if (labelRenderer == null) labelRenderer = labelObject.AddComponent<MeshRenderer>();
            if (uiFont != null) labelRenderer.sharedMaterial = uiFont.material;
            labelObject.AddComponent<Billboard>();
        }

        private void ClearChildren(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                GameObject child = parent.GetChild(i).gameObject;
                child.SetActive(false);
                Destroy(child);
            }
        }

// ===== Playback =====
        private bool GroupHasActiveRoutes(PlaybackGroup group)
        {
            if (group == null || group.routes == null) return false;
            for (int i = 0; i < group.routes.Count; i++)
            {
                ActiveRouteDto route = group.routes[i];
                if (route != null && (route.status == "assigned" || route.status == "in_progress")) return true;
            }
            return false;
        }

        private PlaybackGroup GetSelectedGroup()
        {
            if (playbackGroups.Count == 0) return null;
            selectedGroupIndex = Mathf.Clamp(selectedGroupIndex, 0, playbackGroups.Count - 1);
            return playbackGroups[selectedGroupIndex];
        }

        private void RebuildPlaybackGroups(MapPayloadDto payload)
        {
            Dictionary<string, PlaybackGroup> map = new Dictionary<string, PlaybackGroup>();
            if (payload.active_routes != null)
            {
                foreach (ActiveRouteDto route in payload.active_routes)
                {
                    if (route.route == null || route.route.nodes == null || route.route.nodes.Length < 2) continue;
                    string id;
                    string label;
                    if (route.work_order_id.HasValue)
                    {
                        id = "wo-" + route.work_order_id.Value;
                        label = !string.IsNullOrEmpty(route.work_order_no)
                            ? route.work_order_no
                            : ("WO-" + route.work_order_id.Value);
                    }
                    else if (route.production_plan_id.HasValue)
                    {
                        id = "plan-" + route.production_plan_id.Value;
                        label = !string.IsNullOrEmpty(route.production_plan_no)
                            ? route.production_plan_no
                            : ("PLAN-" + route.production_plan_id.Value);
                    }
                    else
                    {
                        id = "task-" + route.task_id;
                        label = !string.IsNullOrEmpty(route.task_no)
                            ? route.task_no
                            : ("TASK-" + route.task_id);
                    }

                    PlaybackGroup group;
                    if (!map.TryGetValue(id, out group))
                    {
                        group = new PlaybackGroup();
                        group.id = id;
                        group.label = label;
                        map[id] = group;
                    }
                    group.routes.Add(route);
                }
            }

            List<PlaybackGroup> groups = new List<PlaybackGroup>(map.Values);
            foreach (PlaybackGroup group in groups)
            {
                // 同一工单内按 AGV 分组连续播放：每台车送完货后，紧接着执行它的下一顺位任务，
                // 沿后端已规划的“送达点 -> 下一取货点”道路继续行驶，而不是直直回到起点。
                Dictionary<int, int> agvFirstOrder = new Dictionary<int, int>();
                foreach (ActiveRouteDto route in group.routes)
                {
                    int agvKey = route.agv_id.HasValue ? route.agv_id.Value : -1;
                    int existingFirst;
                    if (!agvFirstOrder.TryGetValue(agvKey, out existingFirst) || route.dispatch_order < existingFirst)
                    {
                        agvFirstOrder[agvKey] = route.dispatch_order;
                    }
                }
                group.routes.Sort(delegate(ActiveRouteDto a, ActiveRouteDto b)
                {
                    int aKey = a.agv_id.HasValue ? a.agv_id.Value : -1;
                    int bKey = b.agv_id.HasValue ? b.agv_id.Value : -1;
                    int cmp = agvFirstOrder[aKey].CompareTo(agvFirstOrder[bKey]);
                    if (cmp != 0) return cmp;
                    cmp = a.sequence_number.CompareTo(b.sequence_number);
                    if (cmp != 0) return cmp;
                    cmp = a.dispatch_order.CompareTo(b.dispatch_order);
                    if (cmp != 0) return cmp;
                    return a.task_id.CompareTo(b.task_id);
                });
            }
            groups.Sort(delegate(PlaybackGroup a, PlaybackGroup b)
            {
                bool aActive = GroupHasActiveRoutes(a);
                bool bActive = GroupHasActiveRoutes(b);
                if (aActive != bActive) return aActive ? -1 : 1;
                return string.CompareOrdinal(a.label, b.label);
            });

            string newSignature = BuildPlaybackGroupsSignature(groups);
            if (newSignature == playbackGroupsSignature) return;

            string selectedId = string.Empty;
            if (playbackGroups.Count > 0)
            {
                int oldIndex = Mathf.Clamp(selectedGroupIndex, 0, playbackGroups.Count - 1);
                selectedId = playbackGroups[oldIndex].id;
            }

            bool wasActive = playbackActive;
            if (wasActive) StopPlaybackInternal(true, true);
            workOrderMenuOpen = false;

            playbackGroups.Clear();
            playbackGroups.AddRange(groups);
            playbackGroupsSignature = newSignature;

            int selected = 0;
            if (!string.IsNullOrEmpty(selectedId))
            {
                for (int i = 0; i < playbackGroups.Count; i++)
                {
                    if (playbackGroups[i].id == selectedId)
                    {
                        selected = i;
                        break;
                    }
                }
            }
            selectedGroupIndex = Mathf.Clamp(selected, 0, Mathf.Max(0, playbackGroups.Count - 1));

            if (wasActive)
            {
                playbackMessage = "Routes updated - playback stopped";
            }
            else if (playbackGroups.Count == 0)
            {
                playbackMessage = "No active routes to play";
            }
            else if (playbackMessage == "No active routes to play")
            {
                playbackMessage = "Select work order, press Play";
            }
        }

        private string BuildPlaybackGroupsSignature(List<PlaybackGroup> groups)
        {
            StringBuilder builder = new StringBuilder();
            foreach (PlaybackGroup group in groups)
            {
                builder.Append(group.id).Append(':').Append(group.label).Append('[');
                foreach (ActiveRouteDto route in group.routes)
                {
                    builder.Append(route.task_id).Append(':')
                        .Append(route.status).Append(':')
                        .Append(route.agv_id.HasValue ? route.agv_id.Value : 0).Append(':')
                        .Append(route.agv_code).Append(':');
                    if (route.route != null && route.route.nodes != null)
                    {
                        foreach (int nodeId in route.route.nodes) builder.Append(nodeId).Append(',');
                    }
                    AppendRouteTimingSignature(builder, route);
                    builder.Append(';');
                }
                builder.Append(']');
            }
            return builder.ToString();
        }

        private bool TryStartNextWait(AgvPlaybackState state, float currentDistance)
        {
            if (state == null || state.waits == null) return false;
            while (state.nextWaitIndex < state.waits.Count)
            {
                PlaybackWait wait = state.waits[state.nextWaitIndex];
                if (wait.triggerDistance > currentDistance + 0.05f) break;
                state.nextWaitIndex++;
                if (wait.seconds <= 0.01f) continue;
                state.waitRemaining = wait.seconds;
                state.waitTotal = wait.seconds;
                state.waitReason = wait.reason ?? string.Empty;
                state.stage = "Wait " + wait.seconds.ToString("0.0", CultureInfo.InvariantCulture) + "s";
                return true;
            }
            return false;
        }

        private bool TryGetRouteSchedule(
            ActiveRouteDto route, out DateTimeOffset start, out DateTimeOffset end
        )
        {
            start = default(DateTimeOffset);
            end = default(DateTimeOffset);
            if (route == null || string.IsNullOrEmpty(route.scheduled_start)) return false;
            if (!DateTimeOffset.TryParse(
                route.scheduled_start, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out start
            )) return false;
            if (!DateTimeOffset.TryParse(
                route.scheduled_end, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out end
            ) || end <= start)
            {
                end = start.AddSeconds(Mathf.Max(1f, route.estimated_duration));
            }
            return true;
        }

        private int CompareRouteSchedule(ActiveRouteDto a, ActiveRouteDto b)
        {
            DateTimeOffset startA, endA, startB, endB;
            bool hasA = TryGetRouteSchedule(a, out startA, out endA);
            bool hasB = TryGetRouteSchedule(b, out startB, out endB);
            if (hasA && hasB)
            {
                int cmp = startA.CompareTo(startB);
                if (cmp != 0) return cmp;
            }
            else if (hasA != hasB)
            {
                return hasA ? -1 : 1;
            }
            return a.task_id.CompareTo(b.task_id);
        }

        private void BuildPlaybackWaves(PlaybackGroup group)
        {
            playbackWaves.Clear();
            currentWaveAgvCodes.Clear();
            currentWaveIndex = 0;
            if (group == null || group.routes == null || group.routes.Count == 0) return;

            List<ActiveRouteDto> sorted = new List<ActiveRouteDto>(group.routes);
            sorted.Sort(CompareRouteSchedule);
            bool allScheduled = true;
            for (int i = 0; i < sorted.Count; i++)
            {
                DateTimeOffset start, end;
                if (!TryGetRouteSchedule(sorted[i], out start, out end))
                {
                    allScheduled = false;
                    break;
                }
            }
            if (!allScheduled)
            {
                // 老数据没有计划时间时保持兼容：作为一个时间窗播放。
                playbackWaves.Add(sorted);
                return;
            }

            List<ActiveRouteDto> wave = new List<ActiveRouteDto>();
            DateTimeOffset waveEnd = default(DateTimeOffset);
            for (int i = 0; i < sorted.Count; i++)
            {
                ActiveRouteDto route = sorted[i];
                DateTimeOffset start, end;
                TryGetRouteSchedule(route, out start, out end);
                if (wave.Count == 0)
                {
                    wave.Add(route);
                    waveEnd = end;
                    continue;
                }
                if (start < waveEnd)
                {
                    // 计划时间有重叠的任务放在同一时间窗，保持多车同时回放。
                    wave.Add(route);
                    if (end > waveEnd) waveEnd = end;
                }
                else
                {
                    playbackWaves.Add(wave);
                    wave = new List<ActiveRouteDto>();
                    wave.Add(route);
                    waveEnd = end;
                }
            }
            if (wave.Count > 0) playbackWaves.Add(wave);
        }

        private AgvPlaybackState GetPlaybackStateByCode(string code)
        {
            if (string.IsNullOrEmpty(code)) return null;
            for (int i = 0; i < playbackStates.Count; i++)
            {
                if (playbackStates[i] != null && playbackStates[i].agvCode == code) return playbackStates[i];
            }
            return null;
        }

        private void PrepareWave(int waveIndex)
        {
            currentWaveAgvCodes.Clear();
            if (waveIndex < 0 || waveIndex >= playbackWaves.Count) return;
            List<ActiveRouteDto> wave = playbackWaves[waveIndex];
            for (int i = 0; i < wave.Count; i++)
            {
                ActiveRouteDto route = wave[i];
                if (route == null) continue;
                string code = string.IsNullOrEmpty(route.agv_code) ? ("TASK-" + route.task_id) : route.agv_code;
                if (currentWaveAgvCodes.Contains(code)) continue;
                AgvPlaybackState state = GetPlaybackStateByCode(code);
                if (state == null) continue;
                int routeIndex = -1;
                for (int j = 0; j < state.routes.Count; j++)
                {
                    if (state.routes[j] != null && state.routes[j].task_id == route.task_id)
                    {
                        routeIndex = j;
                        break;
                    }
                }
                if (routeIndex < 0 || routeIndex <= state.routeIndex) continue;
                if (!state.finished && state.routeIndex >= 0) continue;
                state.routeIndex = routeIndex;
                state.finished = false;
                LoadStateRoute(state, state.routes[routeIndex]);
                currentWaveAgvCodes.Add(code);
            }
        }

        private bool IsCurrentWaveComplete()
        {
            if (currentWaveAgvCodes.Count == 0) return true;
            foreach (string code in currentWaveAgvCodes)
            {
                AgvPlaybackState state = GetPlaybackStateByCode(code);
                if (state != null && !state.finished) return false;
            }
            return true;
        }

        private void UpdatePlayback(float dt)
        {
            if (!playbackActive) return;

            PlaybackGroup group = GetSelectedGroup();
            if (group == null || group.routes.Count == 0 || playbackStates.Count == 0)
            {
                StopPlaybackInternal(true, true);
                playbackMessage = "No active routes to play";
                return;
            }
            if (!playbackPlaying) return;

            float scaledDt = playbackSpeed * dt;
            for (int i = 0; i < playbackStates.Count; i++)
            {
                AgvPlaybackState state = playbackStates[i];
                if (state.finished)
                {
                    UpdateStateTransform(state, dt, false);
                    continue;
                }

                if (state.waitRemaining > 0f)
                {
                    state.waitRemaining = Mathf.Max(0f, state.waitRemaining - scaledDt);
                    UpdateStateTransform(state, dt, false);
                    continue;
                }

                if (TryStartNextWait(state, state.distance))
                {
                    UpdateStateTransform(state, dt, false);
                    continue;
                }

                float step = state.baseSpeed * scaledDt;
                float nextDistance = state.distance + step;
                if (state.nextWaitIndex < state.waits.Count &&
                    state.waits[state.nextWaitIndex].triggerDistance <= nextDistance + 0.05f)
                {
                    state.distance = Mathf.Clamp(
                        state.waits[state.nextWaitIndex].triggerDistance,
                        state.distance,
                        state.totalDistance
                    );
                    if (TryStartNextWait(state, state.distance))
                    {
                        UpdateStateTransform(state, dt, false);
                        continue;
                    }
                }

                state.distance = nextDistance;
                if (state.distance >= state.totalDistance)
                {
                    state.distance = state.totalDistance;
                    state.finished = true;
                    state.finishedRouteCount++;
                    state.stage = "Done";
                    UpdateStateTransform(state, dt, false);
                }
                else
                {
                    UpdateStateTransform(state, dt, false);
                }
            }

            if (IsCurrentWaveComplete())
            {
                currentWaveIndex++;
                while (currentWaveIndex < playbackWaves.Count)
                {
                    PrepareWave(currentWaveIndex);
                    if (currentWaveAgvCodes.Count > 0) break;
                    currentWaveIndex++;
                }
                if (currentWaveIndex >= playbackWaves.Count)
                {
                    StopPlaybackInternal(true, true);
                    playbackMessage = "Playback finished";
                }
            }
        }

        private void StartPlayback()
        {
            PlaybackGroup group = GetSelectedGroup();
            if (group == null || group.routes.Count == 0)
            {
                playbackMessage = "No active routes to play";
                return;
            }

            StopPlaybackInternal(true, false);
            SetStaticRouteLinesVisible(false);

            // 按 AGV 分组，但真正的播放时机由 BuildPlaybackWaves 的计划时间窗控制。
            Dictionary<string, AgvPlaybackState> byCode = new Dictionary<string, AgvPlaybackState>();
            for (int i = 0; i < group.routes.Count; i++)
            {
                ActiveRouteDto route = group.routes[i];
                string code = string.IsNullOrEmpty(route.agv_code) ? ("TASK-" + route.task_id) : route.agv_code;
                AgvPlaybackState state;
                if (!byCode.TryGetValue(code, out state))
                {
                    state = new AgvPlaybackState();
                    state.agvCode = code;
                    byCode[code] = state;
                    playbackStates.Add(state);
                }
                state.routes.Add(route);
            }

            for (int i = 0; i < playbackStates.Count; i++)
            {
                AgvPlaybackState state = playbackStates[i];
                state.routes.Sort(CompareRouteSchedule);
                state.routeIndex = -1;
                state.finished = true;
                state.finishedRouteCount = 0;
                state.distance = 0f;
                state.stage = "Ready";
                state.trailColor = PlaybackTrailPalette[i % PlaybackTrailPalette.Length];
                state.trail = GetOrCreatePlaybackTrail(state.agvCode, state.trailColor);
                state.trail.positionCount = 0;
                state.trail.enabled = false;

                AgvView view;
                if (agvViews.TryGetValue(state.agvCode, out view))
                {
                    state.view = view;
                    int fromNode = FindNearestNodeId(view.transform.position);
                    playbackAgvNodes[state.agvCode] = fromNode;
                    view.BeginPlaybackMode();
                }

                AgvDto agv;
                if (lastAgvByCode.TryGetValue(state.agvCode, out agv))
                {
                    state.agv = agv;
                    state.baseSpeed = 5.4f * Mathf.Clamp(agv.speed, 0.85f, 1.6f);
                }
                else
                {
                    state.baseSpeed = 6.0f;
                }
            }

            BuildPlaybackWaves(group);
            playbackActive = true;
            playbackPlaying = true;
            currentWaveIndex = 0;
            PrepareWave(0);
            playbackMessage = "Playing";
        }

        private void SetPlaybackTrailsVisible(bool visible)
        {
            foreach (KeyValuePair<string, LineRenderer> pair in playbackTrails)
            {
                LineRenderer trail = pair.Value;
                if (trail == null) continue;
                if (!visible) trail.positionCount = 0;
                trail.enabled = visible;
            }
        }

        private LineRenderer GetOrCreatePlaybackTrail(string agvCode, Color color)
        {
            LineRenderer trail;
            if (!playbackTrails.TryGetValue(agvCode, out trail) || trail == null)
            {
                GameObject trailObject = new GameObject("PlaybackTrail_" + agvCode);
                trailObject.transform.SetParent(environmentRoot, false);
                trail = trailObject.AddComponent<LineRenderer>();
                trail.useWorldSpace = true;
                trail.positionCount = 0;
                trail.startWidth = 0.48f;
                trail.endWidth = 0.48f;
                trail.numCapVertices = 4;
                trail.numCornerVertices = 4;
                trail.alignment = LineAlignment.View;
                trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                trail.receiveShadows = false;
                trail.enabled = false;
                playbackTrails[agvCode] = trail;
            }
            trail.sharedMaterial = TwinMaterials.Unlit(color);
            trail.startColor = color;
            trail.endColor = color;
            return trail;
        }

        private void StopPlaybackInternal(bool resetProgress, bool returnToLive)
        {
            List<string> releasedCodes = new List<string>(playbackAgvNodes.Keys);
            foreach (KeyValuePair<string, int> pair in playbackAgvNodes)
            {
                agvLogicalNodeIds[pair.Key] = pair.Value;
                AgvView view;
                if (agvViews.TryGetValue(pair.Key, out view)) view.EndPlaybackMode();
            }
            playbackAgvNodes.Clear();

            playbackActive = false;
            playbackPlaying = false;
            playbackStates.Clear();
            playbackWaves.Clear();
            currentWaveAgvCodes.Clear();
            currentWaveIndex = 0;
            SetStaticRouteLinesVisible(false);
            foreach (KeyValuePair<string, LineRenderer> pair in playbackTrails)
            {
                if (pair.Value != null)
                {
                    pair.Value.positionCount = 0;
                    pair.Value.enabled = false;
                }
            }
            if (returnToLive && releasedCodes.Count > 0)
            {
                ScheduleReturnPathsForReleasedAgvs(releasedCodes);
            }
        }

        private void ScheduleReturnPathsForReleasedAgvs(List<string> releasedCodes)
        {
            for (int i = 0; i < releasedCodes.Count; i++)
            {
                string code = releasedCodes[i];
                AgvView view;
                AgvDto agv;
                if (!agvViews.TryGetValue(code, out view)) continue;
                if (!lastAgvByCode.TryGetValue(code, out agv)) continue;
                int logicalNode;
                if (!agvLogicalNodeIds.TryGetValue(code, out logicalNode)) continue;

                int targetNode = agv.current_node;
                if (logicalNode == targetNode) continue;
                int startNode = FindNearestNodeId(view.transform.position);
                List<int> path = PlanNodePath(startNode, targetNode);
                if (path == null) continue;
                if (path.Count >= 2)
                {
                    Debug.Log("[TwinRoute] " + code + " return " + startNode + " -> " + targetNode + " via " + path.Count + " graph nodes");
                    view.FollowRoute(--repositionKeySeed, NodeIdsToPoints(path), Mathf.Max(2.5f, agv.speed * 2.2f));
                    agvLogicalNodeIds[code] = targetNode;
                }
                else if (path.Count == 1)
                {
                    agvLogicalNodeIds[code] = targetNode;
                }
            }
        }

        private void LoadStateRoute(AgvPlaybackState state, ActiveRouteDto route)
        {
            state.route = route;
            state.distance = 0f;
            state.stage = "Ready";
            state.finished = false;
            state.waits.Clear();
            state.nextWaitIndex = 0;
            state.waitRemaining = 0f;
            state.waitTotal = 0f;
            state.waitReason = string.Empty;

            List<int> routeIds = BuildPlaybackNodeIds(route);
            if (state.view != null)
            {
                int fromNode = FindNearestNodeId(state.view.transform.position);
                playbackAgvNodes[state.agvCode] = fromNode;
                if (routeIds.Count > 0 && routeIds[0] != fromNode)
                {
                    Debug.Log("[TwinRoute] " + state.agvCode + " connector " + fromNode + " -> " + routeIds[0] + " before task " + route.task_no);
                }
                routeIds = PrependGraphPath(routeIds, fromNode);
            }

            state.nodeIds = routeIds;
            state.points = NodeIdsToPoints(routeIds);
            if (state.points.Count < 2)
            {
                state.totalDistance = 0f;
                state.pickupDistance = 0f;
                state.pickupIndex = 0;
                return;
            }
            state.totalDistance = ComputePathLength(state.points, 0, state.points.Count - 1);
            int pickupId = GetPickupNodeId(route);
            int pickupIndex = state.nodeIds.IndexOf(pickupId);
            state.pickupIndex = pickupIndex >= 0 ? pickupIndex : 0;
            state.pickupDistance = ComputePathLength(state.points, 0, state.pickupIndex);
            BuildPlaybackWaits(state, route);
            UpdateStateStage(state);
            UpdateStateTransform(state, 0f, true);
        }

        private int FindPlaybackNodeIndex(List<int> nodeIds, int nodeId, int searchFrom)
        {
            if (nodeIds == null) return -1;
            for (int i = Mathf.Max(0, searchFrom); i < nodeIds.Count; i++)
            {
                if (nodeIds[i] == nodeId) return i;
            }
            return -1;
        }

        private string FindPlaybackWaitReason(ActiveRouteDto route, int nodeId, bool edgeWait)
        {
            string fallback = string.Empty;
            if (route != null && route.route != null && route.route.waits != null)
            {
                foreach (RouteWaitDto wait in route.route.waits)
                {
                    if (wait == null || wait.node_id != nodeId || string.IsNullOrEmpty(wait.reason)) continue;
                    if (edgeWait && wait.reason.Contains("路段")) return wait.reason;
                    if (!edgeWait && (wait.reason.Contains("节点") || wait.reason.Contains("始发"))) return wait.reason;
                    if (string.IsNullOrEmpty(fallback)) fallback = wait.reason;
                }
            }
            if (!string.IsNullOrEmpty(fallback)) return fallback;
            return edgeWait ? "路段避碰等待" : "节点避碰等待";
        }

        private void AddPlaybackWait(
            AgvPlaybackState state, float triggerDistance, float seconds, string reason, ref int order
        )
        {
            if (seconds <= 0.01f) return;
            state.waits.Add(new PlaybackWait
            {
                triggerDistance = Mathf.Clamp(triggerDistance, 0f, Mathf.Max(0f, state.totalDistance)),
                seconds = seconds,
                reason = string.IsNullOrEmpty(reason) ? "避碰等待" : reason,
                order = order++,
            });
        }

        private void BuildPlaybackWaits(AgvPlaybackState state, ActiveRouteDto route)
        {
            state.waits.Clear();
            state.nextWaitIndex = 0;
            state.waitRemaining = 0f;
            state.waitTotal = 0f;
            state.waitReason = string.Empty;
            if (route == null || route.route == null || state.nodeIds == null || state.nodeIds.Count < 2) return;

            int[] routeNodes = route.route.nodes;
            if (routeNodes == null || routeNodes.Length < 2) return;
            List<int> nodeIndices = new List<int>();
            int searchFrom = 0;
            for (int i = 0; i < routeNodes.Length; i++)
            {
                int index = FindPlaybackNodeIndex(state.nodeIds, routeNodes[i], searchFrom);
                if (index >= 0) searchFrom = index;
                nodeIndices.Add(index);
            }

            int order = 0;
            if (route.route.timeline != null && route.route.timeline.Length > 0)
            {
                float startWait = Mathf.Max(0f, route.route.timeline[0].wait_seconds);
                if (startWait > 0.01f)
                {
                    AddPlaybackWait(
                        state, 0f, startWait,
                        FindPlaybackWaitReason(route, routeNodes[0], false), ref order
                    );
                }
            }

            if (route.route.legs != null && route.route.legs.Length > 0)
            {
                int legCount = Mathf.Min(route.route.legs.Length, routeNodes.Length - 1);
                for (int i = 0; i < legCount; i++)
                {
                    RouteLegDto leg = route.route.legs[i];
                    if (leg == null) continue;
                    float edgeWait = Mathf.Max(0f, leg.edge_wait_seconds);
                    float nodeWait = Mathf.Max(0f, leg.node_wait_seconds);
                    float totalWait = Mathf.Max(0f, leg.wait_seconds);
                    if (edgeWait <= 0.01f && nodeWait <= 0.01f && totalWait > 0.01f) edgeWait = totalWait;

                    if (edgeWait > 0.01f && nodeIndices[i] >= 0)
                    {
                        AddPlaybackWait(
                            state,
                            ComputePathLength(state.points, 0, nodeIndices[i]),
                            edgeWait,
                            FindPlaybackWaitReason(route, routeNodes[i], true),
                            ref order
                        );
                    }
                    if (nodeWait > 0.01f && nodeIndices[i + 1] >= 0)
                    {
                        AddPlaybackWait(
                            state,
                            ComputePathLength(state.points, 0, nodeIndices[i + 1]),
                            nodeWait,
                            FindPlaybackWaitReason(route, routeNodes[i + 1], false),
                            ref order
                        );
                    }
                }
            }
            else if (route.route.timeline != null)
            {
                int count = Mathf.Min(route.route.timeline.Length, nodeIndices.Count);
                for (int i = 1; i < count; i++)
                {
                    float nodeWait = Mathf.Max(0f, route.route.timeline[i].wait_seconds);
                    if (nodeWait <= 0.01f || nodeIndices[i] < 0) continue;
                    AddPlaybackWait(
                        state,
                        ComputePathLength(state.points, 0, nodeIndices[i]),
                        nodeWait,
                        FindPlaybackWaitReason(route, routeNodes[i], false),
                        ref order
                    );
                }
            }

            state.waits.Sort(delegate(PlaybackWait a, PlaybackWait b)
            {
                int byTrigger = a.triggerDistance.CompareTo(b.triggerDistance);
                return byTrigger != 0 ? byTrigger : a.order.CompareTo(b.order);
            });
        }

        private float ComputePathLength(List<Vector3> points, int fromIndex, int toIndex)
        {
            if (points == null || points.Count < 2) return 0f;
            fromIndex = Mathf.Clamp(fromIndex, 0, points.Count - 1);
            toIndex = Mathf.Clamp(toIndex, 0, points.Count - 1);
            if (toIndex < fromIndex)
            {
                int temp = fromIndex;
                fromIndex = toIndex;
                toIndex = temp;
            }
            float total = 0f;
            for (int i = fromIndex; i < toIndex; i++)
            {
                Vector3 delta = points[i + 1] - points[i];
                delta.y = 0f;
                total += delta.magnitude;
            }
            return total;
        }

        private void UpdateStateTransform(AgvPlaybackState state, float dt, bool snap)
        {
            if (state == null || state.points == null || state.points.Count < 2) return;
            Vector3 position;
            Vector3 direction;
            SamplePath(state.points, state.totalDistance, state.distance, out position, out direction);
            if (state.view != null)
            {
                state.view.SetPlaybackTransform(position, direction, snap ? 0f : Mathf.Clamp01(dt * 8f));
                int nearestNode = FindNearestNodeId(position);
                if (nearestNode > 0) playbackAgvNodes[state.agvCode] = nearestNode;
            }
            UpdateStateTrail(state, position);
            UpdateStateStage(state);
        }

        private void SamplePath(
            List<Vector3> points, float totalDistance, float distance,
            out Vector3 position, out Vector3 direction
        )
        {
            if (points == null || points.Count == 0)
            {
                position = Vector3.zero;
                direction = Vector3.forward;
                return;
            }
            if (points.Count == 1)
            {
                position = points[0];
                direction = Vector3.forward;
                return;
            }
            float remaining = Mathf.Clamp(distance, 0f, Mathf.Max(0f, totalDistance));
            for (int i = 0; i < points.Count - 1; i++)
            {
                Vector3 a = points[i];
                Vector3 b = points[i + 1];
                Vector3 delta = b - a;
                delta.y = 0f;
                float length = delta.magnitude;
                if (length < 0.0001f) continue;
                if (remaining <= length || i == points.Count - 2)
                {
                    float t = Mathf.Clamp01(remaining / length);
                    position = Vector3.Lerp(a, b, t);
                    direction = delta / length;
                    return;
                }
                remaining -= length;
            }
            position = points[points.Count - 1];
            direction = Vector3.forward;
        }

        private void UpdateStateStage(AgvPlaybackState state)
        {
            if (state == null) return;
            if (state.waitRemaining > 0.001f)
            {
                state.stage = "Wait " + state.waitRemaining.ToString("0.0", CultureInfo.InvariantCulture) + "s";
                if (!string.IsNullOrEmpty(state.waitReason)) state.stage += " · " + state.waitReason;
                return;
            }
            if (state.finished)
            {
                state.stage = "Done";
                return;
            }
            if (state.distance >= state.totalDistance - 0.08f)
            {
                state.stage = "Done";
                return;
            }
            if (state.pickupIndex > 0 && state.distance < state.pickupDistance - 0.6f)
            {
                state.stage = "Empty";
                return;
            }
            if (Mathf.Abs(state.distance - state.pickupDistance) <= 0.6f)
            {
                state.stage = "Pickup";
                return;
            }
            state.stage = "Loaded";
        }

        private void UpdateStateTrail(AgvPlaybackState state, Vector3 currentPosition)
        {
            if (state == null || state.trail == null) return;
            bool moving = playbackActive
                && playbackPlaying
                && !state.finished
                && state.waitRemaining <= 0.001f
                && state.distance > 0.001f
                && state.distance < state.totalDistance - 0.001f;
            if (!moving || state.points == null || state.points.Count < 2)
            {
                state.trail.positionCount = 0;
                state.trail.enabled = false;
                return;
            }
            List<Vector3> trail = new List<Vector3>();
            float remaining = Mathf.Clamp(state.distance, 0f, state.totalDistance);
            for (int i = 0; i < state.points.Count - 1; i++)
            {
                Vector3 a = state.points[i];
                Vector3 b = state.points[i + 1];
                trail.Add(new Vector3(a.x, 0.165f, a.z));
                Vector3 delta = b - a;
                delta.y = 0f;
                float length = delta.magnitude;
                if (length < 0.0001f) continue;
                if (remaining <= length || i == state.points.Count - 2)
                {
                    Vector3 point = Vector3.Lerp(a, b, Mathf.Clamp01(remaining / length));
                    trail.Add(new Vector3(point.x, 0.165f, point.z));
                    break;
                }
                remaining -= length;
            }
            if (trail.Count < 2) trail.Add(new Vector3(currentPosition.x, 0.165f, currentPosition.z));
            state.trail.positionCount = trail.Count;
            state.trail.SetPositions(trail.ToArray());
            state.trail.enabled = true;
        }

        private float GetOverallProgress()
        {
            if (playbackStates.Count > 0)
            {
                float completed = 0f;
                int totalRoutes = 0;
                for (int i = 0; i < playbackStates.Count; i++)
                {
                    AgvPlaybackState state = playbackStates[i];
                    int count = state.routes != null ? state.routes.Count : 0;
                    totalRoutes += count;
                    completed += Mathf.Min(state.finishedRouteCount, count);
                    if (!state.finished && state.totalDistance > 0.001f)
                    {
                        completed += Mathf.Clamp01(state.distance / state.totalDistance);
                    }
                }
                if (totalRoutes > 0) return Mathf.Clamp01(completed / totalRoutes);
            }
            if (playbackMessage == "Playback finished") return 1f;
            return 0f;
        }

        private string GetPlaybackSummary()
        {
            if (playbackStates.Count == 0) return playbackMessage;
            List<string> parts = new List<string>();
            for (int i = 0; i < playbackStates.Count; i++)
            {
                AgvPlaybackState state = playbackStates[i];
                int step = state.finished ? state.routes.Count : Mathf.Min(state.routes.Count, state.routeIndex + 1);
                parts.Add(state.agvCode + " " + step + "/" + state.routes.Count + " " + state.stage);
            }
            if (parts.Count > 3)
            {
                int extra = parts.Count - 3;
                parts.RemoveRange(3, extra);
                parts.Add("+" + extra);
            }
            string summary = string.Join(" | ", parts.ToArray());
            if (!playbackPlaying && playbackActive) summary = "Paused | " + summary;
            return summary;
        }

        private void OnPlayPauseClicked()
        {
            workOrderMenuOpen = false;
            if (playbackActive)
            {
                if (playbackPlaying)
                {
                    playbackPlaying = false;
                    playbackMessage = "Paused";
                    SetPlaybackTrailsVisible(false);
                }
                else
                {
                    playbackPlaying = true;
                    playbackMessage = "Playing";
                }
                return;
            }

            PlaybackGroup group = GetSelectedGroup();
            if (group == null || group.routes.Count == 0)
            {
                playbackMessage = "No active routes to play";
                return;
            }
            StartPlayback();
        }

        private void SelectGroup(int index)
        {
            if (playbackGroups.Count == 0) return;
            StopPlaybackInternal(true, true);
            selectedGroupIndex = Mathf.Clamp(index, 0, playbackGroups.Count - 1);
            workOrderMenuOpen = false;
            PlaybackGroup selected = GetSelectedGroup();
            playbackMessage = selected != null
                ? ("Selected " + selected.label + " - press Play")
                : "Select work order, press Play";
            if (api != null && api.Current != null) RebuildRoutes(api.Current);
        }

        private void SelectPreviousGroup()
        {
            if (playbackGroups.Count == 0) return;
            SelectGroup((selectedGroupIndex - 1 + playbackGroups.Count) % playbackGroups.Count);
        }

        private void SelectNextGroup()
        {
            if (playbackGroups.Count == 0) return;
            SelectGroup((selectedGroupIndex + 1) % playbackGroups.Count);
        }

        private static Texture2D MakeTexture(Color color)
        {
            Texture2D texture = new Texture2D(1, 1);
            texture.SetPixel(0, 0, color);
            texture.Apply();
            texture.hideFlags = HideFlags.HideAndDontSave;
            return texture;
        }

        private void EnsureGuiStyles()
        {
            if (stylesReady) return;
            stylesReady = true;
            whiteTexture = MakeTexture(Color.white);

            titleStyle = new GUIStyle(GUI.skin.label);
            titleStyle.font = uiFont;
            titleStyle.fontSize = 16;
            titleStyle.fontStyle = FontStyle.Bold;
            titleStyle.normal.textColor = new Color(0.94f, 0.97f, 1f);

            subStyle = new GUIStyle(GUI.skin.label);
            subStyle.font = uiFont;
            subStyle.fontSize = 13;
            subStyle.normal.textColor = new Color(0.78f, 0.88f, 0.94f);

            smallStyle = new GUIStyle(subStyle);
            smallStyle.fontSize = 12;
            smallStyle.normal.textColor = new Color(0.90f, 0.94f, 0.96f);

            playbackTitleStyle = new GUIStyle(titleStyle);
            playbackTitleStyle.fontSize = 15;
            playbackTitleStyle.normal.textColor = new Color(0.35f, 0.90f, 0.92f);

            buttonStyle = new GUIStyle(GUI.skin.button);
            buttonStyle.font = uiFont;
            buttonStyle.fontSize = 13;
            buttonStyle.alignment = TextAnchor.MiddleCenter;
            buttonStyle.border = new RectOffset(0, 0, 0, 0);
            buttonStyle.padding = new RectOffset(8, 8, 4, 4);
            buttonStyle.normal.background = MakeTexture(new Color(0.10f, 0.23f, 0.30f, 0.96f));
            buttonStyle.normal.textColor = new Color(0.88f, 0.96f, 1f);
            buttonStyle.hover.background = MakeTexture(new Color(0.14f, 0.34f, 0.42f, 0.99f));
            buttonStyle.hover.textColor = Color.white;
            buttonStyle.active.background = MakeTexture(new Color(0.08f, 0.46f, 0.52f, 1f));
            buttonStyle.active.textColor = Color.white;
        }

        private void DrawRect(Rect rect, Color color)
        {
            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, whiteTexture);
            GUI.color = previous;
        }

        private void OnGUI()
        {
            EnsureGuiStyles();
            float scale = Mathf.Clamp(Screen.height / 760f, 1f, 2f);
            Matrix4x4 oldMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            float vw = Screen.width / scale;
            float vh = Screen.height / scale;

            // 顶部状态面板
            float topWidth = Mathf.Min(820f, vw - 24f);
            Rect topPanel = new Rect(12f, 10f, topWidth, 64f);
            DrawRect(topPanel, new Color(0.035f, 0.07f, 0.10f, 0.86f));
            DrawRect(new Rect(topPanel.x, topPanel.y, 4f, topPanel.height), new Color(0.25f, 0.86f, 0.88f, 0.95f));

            string statusText = connected ? "Django connected" : "Connecting to Django...";
            if (!string.IsNullOrEmpty(lastError)) statusText += "  |  " + lastError;
            GUI.Label(
                new Rect(topPanel.x + 14f, topPanel.y + 7f, topPanel.width - 24f, 24f),
                "AGV SMART FACTORY DIGITAL TWIN  |  " + statusText, titleStyle
            );

            string counts = "Waiting for /api/v1/map/ ...";
            if (api != null && api.Current != null)
            {
                MapPayloadDto current = api.Current;
                counts = string.Format(
                    "Nodes {0}  |  Edges {1}  |  Obstacles {2}  |  AGVs {3}  |  Routes {4}      Drag: rotate  |  Wheel: zoom",
                    current.nodes != null ? current.nodes.Length : 0,
                    current.edges != null ? current.edges.Length : 0,
                    current.obstacles != null ? current.obstacles.Length : 0,
                    current.agvs != null ? current.agvs.Length : 0,
                    current.active_routes != null ? current.active_routes.Length : 0
                );
            }
            GUI.Label(
                new Rect(topPanel.x + 14f, topPanel.y + 34f, topPanel.width - 24f, 22f),
                counts, subStyle
            );

            // 底部运输过程回放面板
            float barHeight = 88f;
            Rect bottomPanel = new Rect(12f, vh - barHeight - 12f, vw - 24f, barHeight);
            DrawRect(bottomPanel, new Color(0.035f, 0.07f, 0.10f, 0.90f));
            DrawRect(new Rect(bottomPanel.x, bottomPanel.y, 4f, bottomPanel.height), new Color(0.98f, 0.68f, 0.20f, 0.95f));

            PlaybackGroup group = GetSelectedGroup();
            int routeCount = group != null ? group.routes.Count : 0;
            string groupLabel = group != null ? group.label : "No active work orders";
            if (groupLabel.Length > 30) groupLabel = groupLabel.Substring(0, 30) + "...";

            string routeInfo = playbackActive ? GetPlaybackSummary() : playbackMessage;

            float row1Y = bottomPanel.y + 7f;
            float groupWidth = playbackActive
                ? Mathf.Min(210f, Mathf.Max(110f, vw * 0.24f))
                : Mathf.Min(300f, Mathf.Max(150f, vw * 0.32f));
            float routeX = bottomPanel.x + 176f + groupWidth + 10f;
            float routeWidth = Mathf.Max(120f, bottomPanel.x + bottomPanel.width - 14f - routeX);
            GUI.Label(new Rect(bottomPanel.x + 14f, row1Y, 160f, 22f), "TRANSPORT PLAYBACK", playbackTitleStyle);
            string groupButtonLabel = group != null
                ? (groupLabel + "  (" + routeCount + ")  ▼")
                : groupLabel;
            if (GUI.Button(
                new Rect(bottomPanel.x + 176f, row1Y, groupWidth, 22f),
                groupButtonLabel,
                buttonStyle
            ))
            {
                workOrderMenuOpen = !workOrderMenuOpen;
            }
            GUI.Label(new Rect(routeX, row1Y, routeWidth, 22f), routeInfo, smallStyle);

            float bx = bottomPanel.x + 14f;
            float by = bottomPanel.y + 39f;
            float bh = 32f;
            float gap = 6f;

            if (GUI.Button(new Rect(bx, by, 96f, bh), "< Work", buttonStyle)) SelectPreviousGroup();
            bx += 96f + gap;
            if (GUI.Button(new Rect(bx, by, 96f, bh), "Work >", buttonStyle)) SelectNextGroup();
            bx += 96f + gap;

            string playLabel = (playbackActive && playbackPlaying) ? "Pause" : (playbackActive ? "Resume" : "Play");
            if (GUI.Button(new Rect(bx, by, 80f, bh), playLabel, buttonStyle)) OnPlayPauseClicked();
            bx += 80f + gap;
            if (GUI.Button(new Rect(bx, by, 80f, bh), "Restart", buttonStyle)) StartPlayback();
            bx += 80f + gap;

            string speedLabel = "Speed " + Mathf.RoundToInt(playbackSpeed) + "x";
            if (GUI.Button(new Rect(bx, by, 94f, bh), speedLabel, buttonStyle))
            {
                if (playbackSpeed < 1.5f) playbackSpeed = 2f;
                else if (playbackSpeed < 3f) playbackSpeed = 4f;
                else playbackSpeed = 1f;
            }
            bx += 94f + gap;

            float progress = GetOverallProgress();
            float barRight = bottomPanel.x + bottomPanel.width - 68f;
            float barWidth = Mathf.Max(80f, barRight - (bx + 6f));
            Rect barRect = new Rect(bx + 6f, by + 9f, barWidth, 14f);
            DrawRect(barRect, new Color(0.12f, 0.20f, 0.26f, 1f));
            DrawRect(new Rect(barRect.x, barRect.y, barRect.width * Mathf.Clamp01(progress), barRect.height), new Color(0.18f, 0.78f, 0.92f, 1f));
            GUI.Label(
                new Rect(barRect.x + barRect.width + 8f, by + 4f, 58f, 24f),
                Mathf.RoundToInt(progress * 100f) + "%", smallStyle
            );

            if (workOrderMenuOpen && playbackGroups.Count > 0)
            {
                int visibleCount = Mathf.Min(playbackGroups.Count, 8);
                float rowHeight = 26f;
                float menuWidth = Mathf.Min(360f, bottomPanel.width - 28f);
                float menuHeight = 8f + visibleCount * rowHeight;
                Rect menuRect = new Rect(
                    bottomPanel.x + 12f,
                    bottomPanel.y - menuHeight - 4f,
                    menuWidth,
                    menuHeight
                );
                DrawRect(menuRect, new Color(0.045f, 0.09f, 0.13f, 0.98f));
                for (int i = 0; i < visibleCount; i++)
                {
                    PlaybackGroup option = playbackGroups[i];
                    string optionLabel = (i == selectedGroupIndex ? "● " : "○ ")
                        + option.label + "  (" + option.routes.Count + ")";
                    Rect optionRect = new Rect(
                        menuRect.x + 4f,
                        menuRect.y + 4f + i * rowHeight,
                        menuRect.width - 8f,
                        rowHeight - 2f
                    );
                    if (GUI.Button(optionRect, optionLabel, buttonStyle))
                    {
                        SelectGroup(i);
                        break;
                    }
                }
            }

            GUI.matrix = oldMatrix;

            HudTopScreenRect = new Rect(topPanel.x * scale, topPanel.y * scale, topPanel.width * scale, topPanel.height * scale);
            HudBottomScreenRect = new Rect(bottomPanel.x * scale, bottomPanel.y * scale, bottomPanel.width * scale, bottomPanel.height * scale);
        }
    }
}
