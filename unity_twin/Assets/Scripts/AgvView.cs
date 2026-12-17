using System.Collections.Generic;
using UnityEngine;

namespace AgvTwin
{
    /// <summary>
    /// 参考智能工厂风格的 AGV：白色圆角车身、黑色底盘与轮组、状态灯、载货纸箱。
    /// 支持实时位置跟随，也支持被“运输过程回放”接管。
    /// </summary>
    public class AgvView : MonoBehaviour
    {
        private static readonly Dictionary<string, Color> StatusColors = new Dictionary<string, Color>
        {
            { "idle", new Color(0.18f, 0.68f, 0.42f) },
            { "busy", new Color(0.16f, 0.55f, 0.92f) },
            { "charging", new Color(0.58f, 0.36f, 0.82f) },
            { "offline", new Color(0.45f, 0.49f, 0.52f) },
            { "error", new Color(0.90f, 0.27f, 0.24f) },
        };

        public string Code { get; private set; }

        private Material statusMaterial;
        private Transform cargoRoot;
        private TextMesh labelText;
        private bool liveHasCargo;
        private bool playbackMode;

        private int currentRouteTaskId = 0;
        private List<Vector3> routePoints;
        private int routeIndex = 0;
        private float routeSpeed = 4f;

        public void Build(string code, Font font, Vector3 startPosition)
        {
            Code = code;
            gameObject.name = "AGV_" + code;
            transform.position = startPosition;

            statusMaterial = TwinMaterials.Lit(StatusColors["idle"], 0.15f, 0.65f);

            // 白色圆角车壳 + 黑色底盘
            TwinPrimitives.CreateRoundedBox(transform, "BaseSkirt", new Vector3(0f, 0.19f, 0f), new Vector3(1.24f, 0.18f, 1.92f), TwinPalette.AgvBlack);
            TwinPrimitives.CreateRoundedBox(transform, "Shell", new Vector3(0f, 0.45f, 0f), new Vector3(1.32f, 0.48f, 2.04f), TwinPalette.AgvWhite);
            TwinPrimitives.CreateRoundedBox(transform, "TopDeck", new Vector3(0f, 0.70f, 0f), new Vector3(1.10f, 0.07f, 1.48f), TwinPalette.AgvBlack);
            TwinPrimitives.CreateCube(transform, "FrontLight", new Vector3(0f, 0.37f, 1.035f), new Vector3(0.62f, 0.075f, 0.04f), TwinPalette.AgvCyan);
            TwinPrimitives.CreateCube(transform, "RearLight", new Vector3(0f, 0.37f, -1.035f), new Vector3(0.50f, 0.065f, 0.04f), TwinPalette.AgvOrange);
            TwinPrimitives.CreateCube(transform, "StripeL", new Vector3(-0.665f, 0.36f, 0f), new Vector3(0.025f, 0.055f, 1.32f), TwinPalette.AgvOrange);
            TwinPrimitives.CreateCube(transform, "StripeR", new Vector3(0.665f, 0.36f, 0f), new Vector3(0.025f, 0.055f, 1.32f), TwinPalette.AgvOrange);
            TwinPrimitives.CreateRoundedBox(transform, "StatusBeacon", new Vector3(0f, 0.80f, -0.58f), new Vector3(0.34f, 0.15f, 0.34f), statusMaterial);
            TwinPrimitives.CreateCylinder(transform, "Lidar", new Vector3(0f, 0.82f, 0.52f), new Vector3(0.24f, 0.055f, 0.24f), TwinPalette.AgvBlack);

            // 四个轮子（圆柱轴向沿 X）
            for (int side = -1; side <= 1; side += 2)
            {
                for (int end = -1; end <= 1; end += 2)
                {
                    TwinPrimitives.CreateCylinder(
                        transform,
                        "Wheel",
                        new Vector3(side * 0.64f, 0.25f, end * 0.58f),
                        new Vector3(0.52f, 0.085f, 0.52f),
                        TwinPalette.AgvRubber,
                        Quaternion.Euler(0f, 0f, 90f)
                    );
                }
            }

            // 载货纸箱（顶部两根黄色胶带 + 白色标签）
            GameObject cargo = new GameObject("Cargo");
            cargo.transform.SetParent(transform, false);
            cargo.transform.localPosition = new Vector3(0f, 0.735f, 0f);
            cargoRoot = cargo.transform;

            Quaternion box1Rot = Quaternion.Euler(0f, -4f, 0f);
            Quaternion box2Rot = Quaternion.Euler(0f, 8f, 0f);
            Vector3 box1Pos = new Vector3(0.04f, 0.30f, -0.06f);
            Vector3 box2Pos = new Vector3(-0.04f, 0.84f, 0.02f);
            Vector3 box1Size = new Vector3(0.92f, 0.60f, 0.78f);
            Vector3 box2Size = new Vector3(0.76f, 0.48f, 0.64f);

            TwinPrimitives.CreateCube(cargoRoot, "Box1", box1Pos, box1Size, TwinPalette.Carton, box1Rot);
            TwinPrimitives.CreateCube(cargoRoot, "Box2", box2Pos, box2Size, TwinPalette.CartonDark, box2Rot);

            TwinPrimitives.CreateCube(
                cargoRoot, "Box1TapeH", box1Pos + box1Rot * new Vector3(0f, 0.306f, 0f),
                new Vector3(0.15f, 0.012f, 0.76f), TwinPalette.Tape, box1Rot
            );
            TwinPrimitives.CreateCube(
                cargoRoot, "Box1TapeV", box1Pos + box1Rot * new Vector3(0f, 0f, 0.396f),
                new Vector3(0.15f, 0.58f, 0.012f), TwinPalette.Tape, box1Rot
            );
            TwinPrimitives.CreateCube(
                cargoRoot, "Box1Label", box1Pos + box1Rot * new Vector3(-0.25f, 0.07f, 0.402f),
                new Vector3(0.24f, 0.22f, 0.014f), TwinPalette.Label, box1Rot
            );
            TwinPrimitives.CreateCube(
                cargoRoot, "Box2TapeH", box2Pos + box2Rot * new Vector3(0f, 0.246f, 0f),
                new Vector3(0.13f, 0.012f, 0.62f), TwinPalette.Tape, box2Rot
            );
            TwinPrimitives.CreateCube(
                cargoRoot, "Box2TapeV", box2Pos + box2Rot * new Vector3(0f, 0f, 0.326f),
                new Vector3(0.13f, 0.46f, 0.012f), TwinPalette.Tape, box2Rot
            );
            TwinPrimitives.CreateCube(
                cargoRoot, "Box2Label", box2Pos + box2Rot * new Vector3(0.18f, 0.02f, 0.332f),
                new Vector3(0.21f, 0.21f, 0.014f), TwinPalette.Label, box2Rot
            );
            cargoRoot.gameObject.SetActive(false);

            // 悬浮标签：深色底牌 + 白色文字
            GameObject labelObject = new GameObject("Label");
            labelObject.transform.SetParent(transform, false);
            labelObject.transform.localPosition = new Vector3(0f, 2.32f, 0f);
            labelText = labelObject.AddComponent<TextMesh>();
            labelText.font = font;
            labelText.fontSize = 48;
            labelText.characterSize = 0.055f;
            labelText.anchor = TextAnchor.MiddleCenter;
            labelText.alignment = TextAlignment.Center;
            labelText.color = Color.white;
            labelText.text = code;
            MeshRenderer labelRenderer = labelObject.GetComponent<MeshRenderer>();
            if (labelRenderer == null) labelRenderer = labelObject.AddComponent<MeshRenderer>();
            if (font != null) labelRenderer.sharedMaterial = font.material;

            GameObject badge = TwinPrimitives.CreateCube(
                labelObject.transform, "Badge", new Vector3(0f, 0f, 0.025f),
                new Vector3(2.45f, 0.42f, 0.025f), TwinPalette.ScreenBg
            );
            Renderer badgeRenderer = badge.GetComponent<Renderer>();
            if (badgeRenderer != null)
            {
                badgeRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                badgeRenderer.receiveShadows = false;
            }
            labelObject.AddComponent<Billboard>();
        }

        public void Apply(AgvDto dto, Vector3 target, float speed)
        {
            Color color;
            if (!StatusColors.TryGetValue(dto.status ?? string.Empty, out color))
            {
                color = new Color(0.55f, 0.60f, 0.62f);
            }
            TwinMaterials.SetColor(statusMaterial, color);

            liveHasCargo = dto.active_task_count > 0 || dto.status == "busy" || dto.status == "in_progress";
            if (cargoRoot != null) cargoRoot.gameObject.SetActive(playbackMode || liveHasCargo);

            if (labelText != null)
            {
                labelText.text = dto.code + "  " + Mathf.RoundToInt(dto.battery_percent) + "%";
            }
        }

        public void BeginPlaybackMode()
        {
            playbackMode = true;
            routePoints = null;
            currentRouteTaskId = 0;
            if (cargoRoot != null) cargoRoot.gameObject.SetActive(true);
        }

        public void EndPlaybackMode()
        {
            playbackMode = false;
            if (cargoRoot != null) cargoRoot.gameObject.SetActive(liveHasCargo);
        }

        public void SetPlaybackTransform(Vector3 position, Vector3 direction, float rotateLerp)
        {
            transform.position = position;
            Vector3 flatDirection = new Vector3(direction.x, 0f, direction.z);
            if (flatDirection.sqrMagnitude > 0.0001f)
            {
                Quaternion targetRotation = Quaternion.LookRotation(flatDirection.normalized, Vector3.up);
                if (rotateLerp <= 0f) transform.rotation = targetRotation;
                else transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, Mathf.Clamp01(rotateLerp));
            }
        }

        /// <summary>实时路线跟随（非回放）：同一个 taskId 重复调用不会重置进度。</summary>
        public void FollowRoute(int taskId, List<Vector3> points, float speed)
        {
            if (playbackMode) return;
            if (points == null || points.Count < 2) return;
            if (currentRouteTaskId == taskId && routePoints != null) return;

            currentRouteTaskId = taskId;
            routePoints = points;
            routeIndex = 0;
            routeSpeed = Mathf.Max(3.5f, speed * 3f);
        }

        public void ClearRoute()
        {
            if (playbackMode) return;
            currentRouteTaskId = 0;
            routePoints = null;
            routeIndex = 0;
        }

        private void Update()
        {
            if (playbackMode) return;

            if (routePoints != null && routePoints.Count > 0)
            {
                int lastIndex = routePoints.Count - 1;
                if (routeIndex >= lastIndex)
                {
                    transform.position = routePoints[lastIndex];
                    return;
                }

                Vector3 destination = routePoints[routeIndex];
                Vector3 delta = destination - transform.position;
                delta.y = 0f;
                if (delta.sqrMagnitude > 0.0004f)
                {
                    transform.position = Vector3.MoveTowards(
                        transform.position, destination, routeSpeed * Time.deltaTime
                    );
                    Quaternion look = Quaternion.LookRotation(delta.normalized, Vector3.up);
                    transform.rotation = Quaternion.Slerp(
                        transform.rotation, look, Mathf.Clamp01(Time.deltaTime * 7f)
                    );
                }
                if (Vector3.Distance(transform.position, destination) < 0.05f)
                {
                    routeIndex++;
                }
                return;
            }

            // 没有规划路径时保持原地：所有位移都必须由 TwinSceneBuilder 通过道路图规划后下发。
        }
    }
}
