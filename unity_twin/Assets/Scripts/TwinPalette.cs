using UnityEngine;

namespace AgvTwin
{
    /// <summary>全场景共享材质，保证同材质网格可以批量合批。</summary>
    public static class TwinPalette
    {
        public static Material Floor;
        public static Material LaneAsphalt;
        public static Material WhitePaint;
        public static Material YellowPaint;
        public static Material EdgeLine;
        public static Material EdgeGuide;

        public static Material WallBack;
        public static Material WallSide;
        public static Material BeamSteel;
        public static Material LightPanel;
        public static Material WindowGlow;

        public static Material RackSteel;
        public static Material RackShelf;
        public static Material Carton;
        public static Material CartonDark;
        public static Material Tape;
        public static Material Label;
        public static Material BlueBin;
        public static Material WoodPallet;

        public static Material ConveyorFrame;
        public static Material RollerSteel;
        public static Material RobotWhite;
        public static Material RobotJoint;
        public static Material RobotAccent;

        public static Material ScreenBg;
        public static Material ScreenCyan;
        public static Material ScreenAmber;
        public static Material ScreenGreen;
        public static Material ScreenWhite;

        public static Material AgvBlack;
        public static Material AgvWhite;
        public static Material AgvRubber;
        public static Material AgvCyan;
        public static Material AgvOrange;

        public static Material NodePickup;
        public static Material NodeDropoff;
        public static Material NodeParking;
        public static Material NodeCharging;
        public static Material NodeIntersection;
        public static Material StationRing;
        public static Material RouteDeadhead;

        private static bool initialized;

        public static void Init()
        {
            if (initialized) return;
            initialized = true;

            Floor = TwinMaterials.Lit(new Color(0.73f, 0.75f, 0.77f), 0.18f, 0.82f);
            LaneAsphalt = TwinMaterials.Lit(new Color(0.40f, 0.44f, 0.47f), 0.14f, 0.66f);
            WhitePaint = TwinMaterials.Unlit(new Color(0.88f, 0.90f, 0.90f));
            YellowPaint = TwinMaterials.Unlit(new Color(0.95f, 0.69f, 0.14f));
            EdgeLine = TwinMaterials.Unlit(new Color(0.27f, 0.33f, 0.39f));
            EdgeGuide = TwinMaterials.Unlit(new Color(0.90f, 0.95f, 0.98f));

            WallBack = TwinMaterials.Lit(new Color(0.76f, 0.79f, 0.82f), 0.0f, 0.22f);
            WallSide = TwinMaterials.Lit(new Color(0.69f, 0.73f, 0.77f), 0.0f, 0.22f);
            BeamSteel = TwinMaterials.Lit(new Color(0.20f, 0.25f, 0.30f), 0.55f, 0.45f);
            LightPanel = TwinMaterials.Emissive(new Color(0.86f, 0.95f, 1.0f), 1.35f);
            WindowGlow = TwinMaterials.Emissive(new Color(0.62f, 0.82f, 0.97f), 0.95f);

            RackSteel = TwinMaterials.Lit(new Color(0.46f, 0.52f, 0.58f), 0.55f, 0.50f);
            RackShelf = TwinMaterials.Lit(new Color(0.58f, 0.63f, 0.68f), 0.45f, 0.45f);
            Carton = TwinMaterials.Lit(new Color(0.72f, 0.50f, 0.28f), 0.0f, 0.18f);
            CartonDark = TwinMaterials.Lit(new Color(0.61f, 0.40f, 0.21f), 0.0f, 0.18f);
            Tape = TwinMaterials.Lit(new Color(0.83f, 0.69f, 0.48f), 0.0f, 0.30f);
            Label = TwinMaterials.Lit(new Color(0.88f, 0.87f, 0.80f), 0.0f, 0.20f);
            BlueBin = TwinMaterials.Lit(new Color(0.10f, 0.27f, 0.44f), 0.12f, 0.45f);
            WoodPallet = TwinMaterials.Lit(new Color(0.42f, 0.30f, 0.18f), 0.0f, 0.15f);

            ConveyorFrame = TwinMaterials.Lit(new Color(0.22f, 0.25f, 0.28f), 0.62f, 0.50f);
            RollerSteel = TwinMaterials.Lit(new Color(0.72f, 0.76f, 0.79f), 0.85f, 0.72f);
            RobotWhite = TwinMaterials.Lit(new Color(0.88f, 0.90f, 0.92f), 0.15f, 0.68f);
            RobotJoint = TwinMaterials.Lit(new Color(0.11f, 0.13f, 0.16f), 0.40f, 0.55f);
            RobotAccent = TwinMaterials.Emissive(new Color(0.20f, 0.55f, 0.95f), 0.95f);

            ScreenBg = TwinMaterials.Unlit(new Color(0.025f, 0.06f, 0.10f));
            ScreenCyan = TwinMaterials.Unlit(new Color(0.23f, 0.85f, 0.85f));
            ScreenAmber = TwinMaterials.Unlit(new Color(0.95f, 0.66f, 0.25f));
            ScreenGreen = TwinMaterials.Unlit(new Color(0.35f, 0.86f, 0.50f));
            ScreenWhite = TwinMaterials.Unlit(new Color(0.88f, 0.94f, 0.98f));

            AgvBlack = TwinMaterials.Lit(new Color(0.07f, 0.085f, 0.10f), 0.35f, 0.58f);
            AgvWhite = TwinMaterials.Lit(new Color(0.88f, 0.90f, 0.91f), 0.12f, 0.72f);
            AgvRubber = TwinMaterials.Lit(new Color(0.035f, 0.04f, 0.045f), 0.0f, 0.22f);
            AgvCyan = TwinMaterials.Emissive(new Color(0.25f, 0.72f, 1.0f), 1.0f);
            AgvOrange = TwinMaterials.Emissive(new Color(1.0f, 0.48f, 0.12f), 1.0f);

            NodePickup = TwinMaterials.Lit(new Color(0.20f, 0.77f, 0.44f), 0.10f, 0.55f);
            NodeDropoff = TwinMaterials.Lit(new Color(0.95f, 0.66f, 0.20f), 0.10f, 0.55f);
            NodeParking = TwinMaterials.Lit(new Color(0.40f, 0.59f, 0.72f), 0.10f, 0.55f);
            NodeCharging = TwinMaterials.Lit(new Color(0.58f, 0.36f, 0.86f), 0.10f, 0.55f);
            NodeIntersection = TwinMaterials.Unlit(new Color(0.70f, 0.80f, 0.84f));
            StationRing = TwinMaterials.Unlit(new Color(0.93f, 0.96f, 0.98f));
            RouteDeadhead = TwinMaterials.Unlit(new Color(0.38f, 0.44f, 0.50f));
        }
    }
}
