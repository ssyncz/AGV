using System.Collections.Generic;
using UnityEngine;

namespace AgvTwin
{
    public class ObstacleBatches
    {
        public TwinMeshBatch steel = new TwinMeshBatch();
        public TwinMeshBatch shelf = new TwinMeshBatch();
        public TwinMeshBatch cartonA = new TwinMeshBatch();
        public TwinMeshBatch cartonB = new TwinMeshBatch();
        public TwinMeshBatch tape = new TwinMeshBatch();
        public TwinMeshBatch label = new TwinMeshBatch();
        public TwinMeshBatch bin = new TwinMeshBatch();
        public TwinMeshBatch conveyor = new TwinMeshBatch();
        public TwinMeshBatch roller = new TwinMeshBatch();
        public TwinMeshBatch yellow = new TwinMeshBatch();
    }

    /// <summary>
    /// 程序化智能工厂环境：高架货架、纸箱、输送线、机械臂、监控大屏、灯具、地面标线。
    /// 与接口地图数据无关的装饰环境只在启动时构建一次。
    /// </summary>
    public static class TwinFactory
    {
        public static void BuildFactory(Transform parent, float cellSize, int cols, int rows, Font font)
        {
            float funcMinX = -2f;
            float funcMaxX = (cols - 1) * cellSize + 2f;
            float funcMinZ = -2f;
            float funcMaxZ = (rows - 1) * cellSize + 2f;

            float roomMinX = -11f;
            float roomMaxX = 55f;
            float roomMinZ = -10f;
            float roomMaxZ = 40f;
            float roomW = roomMaxX - roomMinX;
            float roomD = roomMaxZ - roomMinZ;
            float roomH = 9f;
            float centerX = (roomMinX + roomMaxX) * 0.5f;
            float centerZ = (roomMinZ + roomMaxZ) * 0.5f;

            // 抛光地坪
            GameObject floor = TwinPrimitives.CreateCube(
                parent, "Floor",
                new Vector3(centerX, -0.10f, centerZ),
                new Vector3(roomW, 0.20f, roomD),
                TwinPalette.Floor
            );
            Renderer floorRenderer = floor.GetComponent<Renderer>();
            if (floorRenderer != null)
            {
                floorRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                floorRenderer.receiveShadows = true;
            }

            // 行车通道（深色环氧车道）
            TwinMeshBatch lanes = new TwinMeshBatch();
            lanes.AddFlatRect(roomMinX + 1.6f, -9.15f, roomMaxX - 1.6f, -3.3f, 0.012f);
            lanes.AddFlatRect(-6.75f, -3.3f, -2.9f, 37.6f, 0.012f);
            lanes.AddFlatRect(46.9f, -3.3f, 50.75f, 37.6f, 0.012f);
            lanes.Build("DrivingLanes", parent, TwinPalette.LaneAsphalt, false, true);

            // 地面标线
            TwinMeshBatch whitePaint = new TwinMeshBatch();
            TwinMeshBatch yellowPaint = new TwinMeshBatch();

            yellowPaint.AddFlatRectOutline(funcMinX - 0.35f, funcMinZ - 0.35f, funcMaxX + 0.35f, funcMaxZ + 0.35f, 0.11f, 0.028f);
            yellowPaint.AddFlatLine(new Vector3(-7.18f, 0f, -7f), new Vector3(-7.18f, 0f, 37f), 0.10f, 0.030f);
            yellowPaint.AddFlatLine(new Vector3(51.18f, 0f, -7f), new Vector3(51.18f, 0f, 37f), 0.10f, 0.030f);

            whitePaint.AddFlatDashedLine(new Vector3(roomMinX + 3f, 0f, -7.9f), new Vector3(roomMaxX - 3f, 0f, -7.9f), 0.15f, 0.030f, 1.6f, 1.5f);
            whitePaint.AddFlatDashedLine(new Vector3(roomMinX + 3f, 0f, -4.4f), new Vector3(roomMaxX - 3f, 0f, -4.4f), 0.15f, 0.030f, 1.6f, 1.5f);
            whitePaint.AddFlatDashedLine(new Vector3(-4.85f, 0f, -2.5f), new Vector3(-4.85f, 0f, 36.8f), 0.14f, 0.030f, 1.5f, 1.6f);
            whitePaint.AddFlatDashedLine(new Vector3(48.85f, 0f, -2.5f), new Vector3(48.85f, 0f, 36.8f), 0.14f, 0.030f, 1.5f, 1.6f);

            for (float x = 8f; x <= 44f; x += 9f)
            {
                whitePaint.AddFlatArrow(new Vector3(x, 0f, -7.9f), 0f, 2.4f, 0.16f, 0.032f);
            }
            for (float x = 13f; x <= 47f; x += 9f)
            {
                whitePaint.AddFlatArrow(new Vector3(x, 0f, -4.4f), 180f, 2.4f, 0.16f, 0.032f);
            }
            for (float z = 3f; z <= 31f; z += 12f)
            {
                whitePaint.AddFlatArrow(new Vector3(-4.85f, 0f, z), 0f, 2.2f, 0.14f, 0.032f);
                whitePaint.AddFlatArrow(new Vector3(48.85f, 0f, z + 2f), 180f, 2.2f, 0.14f, 0.032f);
            }

            whitePaint.Build("WhitePaintLines", parent, TwinPalette.WhitePaint, false, true);
            yellowPaint.Build("YellowPaintLines", parent, TwinPalette.YellowPaint, false, true);

            // 墙面
            GameObject backWall = TwinPrimitives.CreateCube(
                parent, "BackWall",
                new Vector3(centerX, roomH * 0.5f, roomMaxZ + 0.15f),
                new Vector3(roomW + 0.6f, roomH, 0.30f),
                TwinPalette.WallBack
            );
            GameObject leftWall = TwinPrimitives.CreateCube(
                parent, "LeftWall",
                new Vector3(roomMinX - 0.15f, roomH * 0.5f, centerZ),
                new Vector3(0.30f, roomH, roomD + 0.6f),
                TwinPalette.WallSide
            );
            GameObject rightWall = TwinPrimitives.CreateCube(
                parent, "RightWall",
                new Vector3(roomMaxX + 0.15f, roomH * 0.5f, centerZ),
                new Vector3(0.30f, roomH, roomD + 0.6f),
                TwinPalette.WallSide
            );
            DisableShadowCasting(backWall);
            DisableShadowCasting(leftWall);
            DisableShadowCasting(rightWall);

            // 后墙高窗
            TwinMeshBatch windows = new TwinMeshBatch();
            windows.AddBox(new Vector3(centerX, 8.15f, roomMaxZ - 0.02f), new Vector3(62f, 0.70f, 0.04f));
            float[] winX = { 3.4f, 5.3f, 15.7f, 17.1f, 27.2f, 28.8f, 39.3f, 41.4f, 46.8f, 49.4f };
            for (int i = 0; i < winX.Length; i++)
            {
                windows.AddBox(new Vector3(winX[i], 6.0f, roomMaxZ - 0.02f), new Vector3(1.20f, 2.7f, 0.04f));
            }
            windows.Build("BackWindows", parent, TwinPalette.WindowGlow, false, false);

            // 俯视相机下不使用整片吊顶/桁架，避免遮挡地图；顶部保持通透的厂房天光。

            // 两侧高架货架 + 纸箱
            TwinMeshBatch rackSteel = new TwinMeshBatch();
            TwinMeshBatch rackShelf = new TwinMeshBatch();
            TwinMeshBatch cartonA = new TwinMeshBatch();
            TwinMeshBatch cartonB = new TwinMeshBatch();
            TwinMeshBatch tape = new TwinMeshBatch();
            TwinMeshBatch label = new TwinMeshBatch();
            TwinMeshBatch bin = new TwinMeshBatch();
            TwinMeshBatch guards = new TwinMeshBatch();

            AddRackRow(rackSteel, rackShelf, cartonA, cartonB, tape, label, bin, guards, -7.05f, -9.45f, -6f, 36f, 5, 1234, -1f);
            AddRackRow(rackSteel, rackShelf, cartonA, cartonB, tape, label, bin, guards, 51.05f, 53.45f, -6f, 36f, 5, 4321, 1f);

            rackSteel.Build("RackSteel", parent, TwinPalette.RackSteel, true, true);
            rackShelf.Build("RackShelves", parent, TwinPalette.RackShelf, true, true);
            cartonA.Build("RackCartonsA", parent, TwinPalette.Carton, true, true);
            cartonB.Build("RackCartonsB", parent, TwinPalette.CartonDark, true, true);
            tape.Build("RackTape", parent, TwinPalette.Tape, false, true);
            label.Build("RackLabels", parent, TwinPalette.Label, false, true);
            bin.Build("RackBins", parent, TwinPalette.BlueBin, true, true);
            guards.Build("RackGuards", parent, TwinPalette.YellowPaint, false, true);

            // 后侧自动化输送线
            TwinMeshBatch convFrame = new TwinMeshBatch();
            TwinMeshBatch convRoller = new TwinMeshBatch();
            TwinMeshBatch convCartonA = new TwinMeshBatch();
            TwinMeshBatch convCartonB = new TwinMeshBatch();
            TwinMeshBatch convTape = new TwinMeshBatch();
            AddConveyorLine(
                convFrame, convRoller, convCartonA, convCartonB, convTape,
                new Vector3(3.5f, 0f, 35.4f), new Vector3(40.5f, 0f, 35.4f), 1.35f, 777
            );
            convFrame.Build("ConveyorFrame", parent, TwinPalette.ConveyorFrame, true, true);
            convRoller.Build("ConveyorRollers", parent, TwinPalette.RollerSteel, true, true);
            convCartonA.Build("ConveyorCartonA", parent, TwinPalette.Carton, true, true);
            convCartonB.Build("ConveyorCartonB", parent, TwinPalette.CartonDark, true, true);
            convTape.Build("ConveyorTape", parent, TwinPalette.Tape, false, true);

            // 输送线旁的三台白色机械臂
            CreateRobotArm(parent, new Vector3(10f, 0f, 32.75f), 0f, 0.4f);
            CreateRobotArm(parent, new Vector3(20f, 0f, 32.75f), 0f, 1.9f);
            CreateRobotArm(parent, new Vector3(30f, 0f, 32.75f), 0f, 3.3f);

            // 后墙监控大屏
            TwinMeshBatch screenBg = new TwinMeshBatch();
            TwinMeshBatch screenCyan = new TwinMeshBatch();
            TwinMeshBatch screenGreen = new TwinMeshBatch();
            TwinMeshBatch screenAmber = new TwinMeshBatch();
            AddMonitor(screenBg, screenCyan, screenGreen, screenAmber, new Vector3(22f, 5.8f, roomMaxZ - 0.12f), 7.6f, 2.7f, 0);
            AddMonitor(screenBg, screenCyan, screenGreen, screenAmber, new Vector3(10.2f, 5.9f, roomMaxZ - 0.12f), 5.2f, 2.0f, 1);
            AddMonitor(screenBg, screenCyan, screenGreen, screenAmber, new Vector3(33.8f, 5.9f, roomMaxZ - 0.12f), 5.2f, 2.0f, 2);
            screenBg.Build("MonitorBackgrounds", parent, TwinPalette.ScreenBg, false, false);
            screenCyan.Build("MonitorCyan", parent, TwinPalette.ScreenCyan, false, false);
            screenGreen.Build("MonitorGreen", parent, TwinPalette.ScreenGreen, false, false);
            screenAmber.Build("MonitorAmber", parent, TwinPalette.ScreenAmber, false, false);

            CreatePointLight(parent, "FillLightA", new Vector3(8f, 7.2f, 14f), 0.55f, 30f, new Color(0.82f, 0.92f, 1f));
            CreatePointLight(parent, "FillLightB", new Vector3(36f, 7.2f, 20f), 0.50f, 30f, new Color(1f, 0.90f, 0.78f));
        }

        public static void AddObstacle(
            ObstacleBatches b, MapObstacleDto obs, int index, float cellSize, Transform parent
        )
        {
            float x0 = obs.x * cellSize;
            float z0 = obs.y * cellSize;
            float w = obs.width * cellSize;
            float d = obs.height * cellSize;
            float cx = x0 + w * 0.5f;
            float cz = z0 + d * 0.5f;
            bool robotCell = (index % 3 == 2);

            if (robotCell)
            {
                b.yellow.AddFlatRectOutline(x0 + 0.10f, z0 + 0.10f, x0 + w - 0.10f, z0 + d - 0.10f, 0.08f, 0.030f);
                if (w >= d)
                {
                    AddConveyorLine(
                        b.conveyor, b.roller, b.cartonA, b.cartonB, b.tape,
                        new Vector3(x0 + 0.55f, 0f, cz - 0.65f),
                        new Vector3(x0 + w - 0.55f, 0f, cz - 0.65f),
                        1.20f, 200 + index
                    );
                    CreateRobotArm(parent, new Vector3(cx, 0f, cz + 0.78f), 180f, index * 0.8f);
                }
                else
                {
                    AddConveyorLine(
                        b.conveyor, b.roller, b.cartonA, b.cartonB, b.tape,
                        new Vector3(cx - 0.65f, 0f, z0 + 0.55f),
                        new Vector3(cx - 0.65f, 0f, z0 + d - 0.55f),
                        1.20f, 200 + index
                    );
                    CreateRobotArm(parent, new Vector3(cx + 0.78f, 0f, cz), -90f, index * 0.8f);
                }
            }
            else
            {
                AddRackIsland(b, x0 + 0.28f, x0 + w - 0.28f, z0 + 0.28f, z0 + d - 0.28f, 300 + index);
                b.yellow.AddFlatLine(new Vector3(x0 + 0.12f, 0f, z0 + 0.12f), new Vector3(x0 + w - 0.12f, 0f, z0 + 0.12f), 0.08f, 0.030f);
                b.yellow.AddFlatLine(new Vector3(x0 + 0.12f, 0f, z0 + d - 0.12f), new Vector3(x0 + w - 0.12f, 0f, z0 + d - 0.12f), 0.08f, 0.030f);
            }
        }

        public static void FinishObstacleBatches(ObstacleBatches b, Transform parent)
        {
            b.steel.Build("ObstacleSteel", parent, TwinPalette.RackSteel, true, true);
            b.shelf.Build("ObstacleShelves", parent, TwinPalette.RackShelf, true, true);
            b.cartonA.Build("ObstacleCartonsA", parent, TwinPalette.Carton, true, true);
            b.cartonB.Build("ObstacleCartonsB", parent, TwinPalette.CartonDark, true, true);
            b.tape.Build("ObstacleTape", parent, TwinPalette.Tape, false, true);
            b.label.Build("ObstacleLabels", parent, TwinPalette.Label, false, true);
            b.bin.Build("ObstacleBins", parent, TwinPalette.BlueBin, true, true);
            b.conveyor.Build("ObstacleConveyor", parent, TwinPalette.ConveyorFrame, true, true);
            b.roller.Build("ObstacleRollers", parent, TwinPalette.RollerSteel, true, true);
            b.yellow.Build("ObstacleYellow", parent, TwinPalette.YellowPaint, false, true);
        }

        private static void DisableShadowCasting(GameObject go)
        {
            Renderer renderer = go.GetComponent<Renderer>();
            if (renderer != null) renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private static void CreatePointLight(
            Transform parent, string name, Vector3 position, float intensity, float range, Color color
        )
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = position;
            Light light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.intensity = intensity;
            light.range = range;
            light.shadows = LightShadows.None;
        }

        private static void AddRackRow(
            TwinMeshBatch steel, TwinMeshBatch shelf,
            TwinMeshBatch cartonA, TwinMeshBatch cartonB,
            TwinMeshBatch tape, TwinMeshBatch label,
            TwinMeshBatch bin, TwinMeshBatch yellow,
            float frontX, float backX, float zStart, float zEnd,
            int levels, int seed, float sideSign
        )
        {
            float xCenter = (frontX + backX) * 0.5f;
            float depth = Mathf.Abs(backX - frontX);
            float postHeight = 0.38f + levels * 1.32f + 0.15f;
            int bays = Mathf.Max(1, Mathf.RoundToInt((zEnd - zStart) / 4.2f));
            float bayLength = (zEnd - zStart) / bays;

            for (int b = 0; b <= bays; b++)
            {
                float z = zStart + b * bayLength;
                steel.AddBox(new Vector3(frontX, postHeight * 0.5f, z), new Vector3(0.11f, postHeight, 0.11f));
                steel.AddBox(new Vector3(backX, postHeight * 0.5f, z), new Vector3(0.11f, postHeight, 0.11f));
            }

            System.Random rng = new System.Random(seed);
            for (int b = 0; b < bays; b++)
            {
                float zc = zStart + (b + 0.5f) * bayLength;
                for (int lv = 0; lv <= levels; lv++)
                {
                    float sy = 0.38f + lv * 1.32f;
                    steel.AddBox(new Vector3(frontX, sy - 0.08f, zc), new Vector3(0.10f, 0.16f, bayLength));
                    steel.AddBox(new Vector3(backX, sy - 0.08f, zc), new Vector3(0.10f, 0.16f, bayLength));
                    if (lv == levels) continue;

                    shelf.AddBox(new Vector3(xCenter, sy + 0.01f, zc), new Vector3(depth - 0.10f, 0.05f, bayLength - 0.12f));
                    for (int slot = 0; slot < 2; slot++)
                    {
                        if (rng.NextDouble() < 0.10) continue;
                        float boxLength = Mathf.Lerp(1.05f, 1.42f, (float)rng.NextDouble());
                        float boxWidth = Mathf.Lerp(depth * 0.54f, depth * 0.78f, (float)rng.NextDouble());
                        float boxHeight = Mathf.Lerp(0.72f, 1.12f, (float)rng.NextDouble());
                        float zOff = (slot == 0 ? -0.86f : 0.86f) + Mathf.Lerp(-0.10f, 0.10f, (float)rng.NextDouble());
                        float xOff = Mathf.Lerp(-0.18f, 0.18f, (float)rng.NextDouble());
                        Vector3 boxCenter = new Vector3(xCenter + xOff, sy + 0.035f + boxHeight * 0.5f, zc + zOff);
                        Quaternion boxRot = Quaternion.Euler(0f, Mathf.Lerp(-5f, 5f, (float)rng.NextDouble()), 0f);
                        bool dark = rng.NextDouble() < 0.35;
                        TwinMeshBatch boxBatch = dark ? cartonB : cartonA;
                        boxBatch.AddBox(boxCenter, new Vector3(boxWidth, boxHeight, boxLength), boxRot);
                        tape.AddBox(
                            boxCenter + boxRot * new Vector3(0f, boxHeight * 0.5f + 0.006f, 0f),
                            new Vector3(boxWidth * 0.16f, 0.012f, boxLength * 0.98f), boxRot
                        );
                        if (rng.NextDouble() < 0.60)
                        {
                            Vector3 labelCenter = boxCenter + boxRot * new Vector3(
                                sideSign * (boxWidth * 0.5f + 0.008f), boxHeight * 0.05f, 0f
                            );
                            label.AddBox(labelCenter, new Vector3(0.014f, boxHeight * 0.27f, boxLength * 0.30f), boxRot);
                        }
                    }

                    if (rng.NextDouble() < 0.16)
                    {
                        float binZ = zc + Mathf.Lerp(-0.82f, 0.82f, (float)rng.NextDouble());
                        bin.AddBox(
                            new Vector3(
                                xCenter + Mathf.Lerp(-0.12f, 0.12f, (float)rng.NextDouble()),
                                sy + 0.035f + 0.27f,
                                binZ
                            ),
                            new Vector3(depth * 0.62f, 0.54f, 0.95f)
                        );
                    }
                }
            }

            yellow.AddBox(new Vector3(frontX + sideSign * 0.12f, 0.55f, zStart - 0.15f), new Vector3(0.16f, 1.1f, 0.16f));
            yellow.AddBox(new Vector3(frontX + sideSign * 0.12f, 0.55f, zEnd + 0.15f), new Vector3(0.16f, 1.1f, 0.16f));
        }

        private static void AddRackIsland(
            ObstacleBatches b, float xMin, float xMax, float zMin, float zMax, int seed
        )
        {
            float w = xMax - xMin;
            float d = zMax - zMin;
            float cx = (xMin + xMax) * 0.5f;
            float cz = (zMin + zMax) * 0.5f;
            float postHeight = 3.95f;
            float[] shelfY = { 0.32f, 1.50f, 2.68f, 3.86f };

            List<Vector2> posts = new List<Vector2>
            {
                new Vector2(xMin, zMin), new Vector2(xMax, zMin),
                new Vector2(xMin, zMax), new Vector2(xMax, zMax)
            };
            if (w >= d)
            {
                posts.Add(new Vector2(cx, zMin));
                posts.Add(new Vector2(cx, zMax));
            }
            else
            {
                posts.Add(new Vector2(xMin, cz));
                posts.Add(new Vector2(xMax, cz));
            }
            for (int i = 0; i < posts.Count; i++)
            {
                b.steel.AddBox(new Vector3(posts[i].x, postHeight * 0.5f, posts[i].y), new Vector3(0.12f, postHeight, 0.12f));
            }

            System.Random rng = new System.Random(seed);
            for (int lv = 0; lv < shelfY.Length; lv++)
            {
                float sy = shelfY[lv];
                b.steel.AddBox(new Vector3(cx, sy - 0.08f, zMin), new Vector3(w, 0.16f, 0.10f));
                b.steel.AddBox(new Vector3(cx, sy - 0.08f, zMax), new Vector3(w, 0.16f, 0.10f));
                b.steel.AddBox(new Vector3(xMin, sy - 0.08f, cz), new Vector3(0.10f, 0.16f, d));
                b.steel.AddBox(new Vector3(xMax, sy - 0.08f, cz), new Vector3(0.10f, 0.16f, d));
                if (lv == shelfY.Length - 1) continue;

                b.shelf.AddBox(new Vector3(cx, sy + 0.01f, cz), new Vector3(w - 0.14f, 0.05f, d - 0.14f));
                bool longX = w >= d;
                int cols = longX ? Mathf.Max(2, Mathf.FloorToInt((w - 0.30f) / 1.25f)) : (w > 2.4f ? 2 : 1);
                int rows = longX ? (d > 2.4f ? 2 : 1) : Mathf.Max(2, Mathf.FloorToInt((d - 0.30f) / 1.25f));
                float slotW = (w - 0.35f) / cols;
                float slotD = (d - 0.35f) / rows;

                for (int c = 0; c < cols; c++)
                {
                    for (int r = 0; r < rows; r++)
                    {
                        if (rng.NextDouble() < 0.15) continue;
                        float x = xMin + 0.18f + (c + 0.5f) * slotW;
                        float z = zMin + 0.18f + (r + 0.5f) * slotD;
                        float bh = Mathf.Lerp(0.68f, 1.10f, (float)rng.NextDouble());
                        Vector3 size = new Vector3(
                            slotW * Mathf.Lerp(0.72f, 0.92f, (float)rng.NextDouble()),
                            bh,
                            slotD * Mathf.Lerp(0.72f, 0.92f, (float)rng.NextDouble())
                        );
                        Vector3 pos = new Vector3(x, sy + 0.035f + bh * 0.5f, z);
                        Quaternion rot = Quaternion.Euler(0f, Mathf.Lerp(-4f, 4f, (float)rng.NextDouble()), 0f);
                        bool dark = rng.NextDouble() < 0.35f;
                        TwinMeshBatch boxBatch = dark ? b.cartonB : b.cartonA;
                        boxBatch.AddBox(pos, size, rot);
                        b.tape.AddBox(
                            pos + rot * new Vector3(0f, bh * 0.5f + 0.006f, 0f),
                            new Vector3(size.x * 0.16f, 0.012f, size.z * 0.96f), rot
                        );
                        if (rng.NextDouble() < 0.55)
                        {
                            b.label.AddBox(
                                pos + rot * new Vector3(0f, size.y * 0.04f, -(size.z * 0.5f + 0.008f)),
                                new Vector3(size.x * 0.30f, size.y * 0.26f, 0.014f), rot
                            );
                        }
                    }
                }
            }
        }

        private static void AddConveyorLine(
            TwinMeshBatch frame, TwinMeshBatch roller,
            TwinMeshBatch cartonA, TwinMeshBatch cartonB, TwinMeshBatch tape,
            Vector3 start, Vector3 end, float width, int seed
        )
        {
            Vector3 delta = end - start;
            delta.y = 0f;
            float length = delta.magnitude;
            if (length < 1f) return;
            Vector3 forward = delta / length;
            Quaternion rotation = Quaternion.LookRotation(forward, Vector3.up);
            Vector3 mid = (start + end) * 0.5f;
            float topY = 0.78f;

            frame.AddBox(
                new Vector3(mid.x, topY - 0.09f, mid.z) + rotation * new Vector3(width * 0.5f, 0f, 0f),
                new Vector3(0.10f, 0.20f, length), rotation
            );
            frame.AddBox(
                new Vector3(mid.x, topY - 0.09f, mid.z) + rotation * new Vector3(-width * 0.5f, 0f, 0f),
                new Vector3(0.10f, 0.20f, length), rotation
            );

            int legs = Mathf.Max(2, Mathf.FloorToInt(length / 2.5f));
            for (int i = 0; i <= legs; i++)
            {
                float z = -length * 0.5f + length * i / legs;
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 legPos = new Vector3(mid.x, 0.36f, mid.z) + rotation * new Vector3(side * (width * 0.5f - 0.09f), 0f, z);
                    frame.AddBox(legPos, new Vector3(0.10f, 0.72f, 0.10f), rotation);
                }
            }

            int rollerCount = Mathf.Max(2, Mathf.FloorToInt(length / 0.52f));
            float rollerSpacing = length / rollerCount;
            Quaternion rollerRotation = rotation * Quaternion.Euler(0f, 0f, 90f);
            for (int i = 0; i <= rollerCount; i++)
            {
                float z = -length * 0.5f + i * rollerSpacing;
                Vector3 pos = new Vector3(mid.x, topY, mid.z) + rotation * new Vector3(0f, 0f, z);
                roller.AddCylinder(pos, 0.085f, width - 0.22f, rollerRotation, 12);
            }

            System.Random rng = new System.Random(seed);
            int boxes = Mathf.Max(2, Mathf.FloorToInt(length / 6f));
            for (int i = 0; i < boxes; i++)
            {
                float t = (i + 0.35f + (float)rng.NextDouble() * 0.30f) / boxes;
                float z = Mathf.Lerp(-length * 0.5f + 1.1f, length * 0.5f - 1.1f, t);
                float bw = Mathf.Lerp(0.72f, 0.98f, (float)rng.NextDouble());
                float bh = Mathf.Lerp(0.55f, 0.88f, (float)rng.NextDouble());
                float bl = Mathf.Lerp(0.82f, 1.10f, (float)rng.NextDouble());
                Vector3 local = new Vector3(
                    Mathf.Lerp(-0.10f, 0.10f, (float)rng.NextDouble()),
                    topY + 0.085f + bh * 0.5f,
                    z
                );
                Vector3 wp = mid + rotation * local;
                Quaternion brot = rotation * Quaternion.Euler(0f, Mathf.Lerp(-9f, 9f, (float)rng.NextDouble()), 0f);
                bool dark = rng.NextDouble() < 0.30;
                TwinMeshBatch boxBatch = dark ? cartonB : cartonA;
                boxBatch.AddBox(wp, new Vector3(bw, bh, bl), brot);
                tape.AddBox(
                    wp + brot * new Vector3(0f, bh * 0.5f + 0.006f, 0f),
                    new Vector3(bw * 0.17f, 0.012f, bl * 0.96f), brot
                );
            }
        }

        private static void AddMonitor(
            TwinMeshBatch bg, TwinMeshBatch cyan, TwinMeshBatch green, TwinMeshBatch amber,
            Vector3 center, float width, float height, int variant
        )
        {
            float frontZ = center.z - 0.075f;
            bg.AddBox(center, new Vector3(width, height, 0.10f));
            cyan.AddBox(
                new Vector3(center.x - width * 0.28f, center.y + height * 0.32f, frontZ),
                new Vector3(width * 0.28f, height * 0.075f, 0.025f)
            );
            for (int i = 0; i < 4; i++)
            {
                green.AddBox(
                    new Vector3(
                        center.x + width * 0.10f + i * width * 0.075f,
                        center.y + height * 0.32f,
                        frontZ
                    ),
                    new Vector3(width * 0.045f, height * 0.055f, 0.025f)
                );
            }

            int bars = Mathf.Max(6, Mathf.RoundToInt(width / 0.82f));
            float chartLeft = center.x - width * 0.40f;
            float chartRight = center.x + width * 0.40f;
            float barSlot = (chartRight - chartLeft) / bars;
            float baseY = center.y - height * 0.36f;
            for (int i = 0; i < bars; i++)
            {
                float frac = Mathf.Clamp01(0.30f + 0.45f * Mathf.Abs(Mathf.Sin((i + 1) * 1.3f + variant * 1.7f)));
                if (i == bars / 2) frac = 0.86f;
                float barH = height * 0.56f * frac;
                float bx = chartLeft + (i + 0.5f) * barSlot;
                TwinMeshBatch barBatch = (i == bars / 2) ? amber : ((i % 2 == 0) ? cyan : green);
                barBatch.AddBox(new Vector3(bx, baseY + barH * 0.5f, frontZ), new Vector3(barSlot * 0.62f, barH, 0.025f));
            }
            cyan.AddBox(
                new Vector3(center.x, center.y - height * 0.42f, frontZ),
                new Vector3(width * 0.80f, height * 0.035f, 0.025f)
            );
        }

        public static RobotArmAnimator CreateRobotArm(Transform parent, Vector3 position, float baseYaw, float phase)
        {
            GameObject root = new GameObject("RobotArm");
            root.transform.SetParent(parent, false);
            root.transform.position = position;

            TwinPrimitives.CreateCylinder(root.transform, "Pedestal", new Vector3(0f, 0.26f, 0f), new Vector3(1.15f, 0.26f, 1.15f), TwinPalette.RobotJoint);
            TwinPrimitives.CreateCylinder(root.transform, "BaseRing", new Vector3(0f, 0.54f, 0f), new Vector3(0.86f, 0.06f, 0.86f), TwinPalette.RobotWhite);

            GameObject turret = new GameObject("Turret");
            turret.transform.SetParent(root.transform, false);
            turret.transform.localPosition = new Vector3(0f, 0.58f, 0f);
            turret.transform.localRotation = Quaternion.Euler(0f, baseYaw, 0f);
            TwinPrimitives.CreateSphere(turret.transform, "TurretJoint", new Vector3(0f, 0.26f, 0f), new Vector3(0.58f, 0.58f, 0.58f), TwinPalette.RobotWhite);

            GameObject upperPivot = new GameObject("UpperArmPivot");
            upperPivot.transform.SetParent(turret.transform, false);
            upperPivot.transform.localPosition = new Vector3(0f, 0.26f, 0f);
            Vector3 elbowLocal = new Vector3(0f, 0.55f, 1.25f);
            CreateSegment(upperPivot.transform, "UpperArm", Vector3.zero, elbowLocal, 0.16f, TwinPalette.RobotWhite);
            CreateSegment(upperPivot.transform, "UpperArmAccent", new Vector3(0f, 0.30f, 0.68f), new Vector3(0f, 0.37f, 0.85f), 0.18f, TwinPalette.RobotAccent);
            TwinPrimitives.CreateSphere(upperPivot.transform, "ElbowJoint", elbowLocal, new Vector3(0.40f, 0.40f, 0.40f), TwinPalette.RobotJoint);

            GameObject forePivot = new GameObject("ForearmPivot");
            forePivot.transform.SetParent(upperPivot.transform, false);
            forePivot.transform.localPosition = elbowLocal;
            Vector3 wristLocal = new Vector3(0f, -0.35f, 1.30f);
            CreateSegment(forePivot.transform, "Forearm", Vector3.zero, wristLocal, 0.125f, TwinPalette.RobotWhite);
            TwinPrimitives.CreateSphere(forePivot.transform, "WristJoint", wristLocal, new Vector3(0.32f, 0.32f, 0.32f), TwinPalette.RobotJoint);
            TwinPrimitives.CreateCube(forePivot.transform, "GripperBody", wristLocal + new Vector3(0f, -0.10f, 0.12f), new Vector3(0.30f, 0.20f, 0.36f), TwinPalette.RobotJoint);
            TwinPrimitives.CreateCube(forePivot.transform, "FingerL", wristLocal + new Vector3(-0.16f, -0.26f, 0.24f), new Vector3(0.06f, 0.28f, 0.10f), TwinPalette.RobotAccent);
            TwinPrimitives.CreateCube(forePivot.transform, "FingerR", wristLocal + new Vector3(0.16f, -0.26f, 0.24f), new Vector3(0.06f, 0.28f, 0.10f), TwinPalette.RobotAccent);

            RobotArmAnimator animator = root.AddComponent<RobotArmAnimator>();
            animator.turret = turret.transform;
            animator.upperPivot = upperPivot.transform;
            animator.forePivot = forePivot.transform;
            animator.baseYaw = baseYaw;
            animator.baseUpperPitch = -22f;
            animator.baseForePitch = 62f;
            animator.phase = phase;
            return animator;
        }

        private static void CreateSegment(
            Transform parent, string name, Vector3 from, Vector3 to, float radius, Material material
        )
        {
            Vector3 direction = to - from;
            float length = direction.magnitude;
            if (length < 0.0001f) return;
            GameObject go = TwinPrimitives.CreateCylinder(
                parent, name, (from + to) * 0.5f,
                new Vector3(radius * 2f, length * 0.5f, radius * 2f), material
            );
            go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, direction / length);
        }
    }
}
