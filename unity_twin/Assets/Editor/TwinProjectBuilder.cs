using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AgvTwin.EditorTools
{
    /// <summary>
    /// 一键生成 Twin.unity 场景并打包 Windows exe / WebGL。
    /// 菜单：AGV Twin / Rebuild Scene、Build Windows EXE、Build WebGL。
    /// 批处理：
    ///   -executeMethod AgvTwin.EditorTools.TwinProjectBuilder.SetupAndBuild
    ///   -executeMethod AgvTwin.EditorTools.TwinProjectBuilder.SetupAndBuildWebGL
    /// </summary>
    public static class TwinProjectBuilder
    {
        private const string ScenePath = "Assets/Scenes/Twin.unity";
        private const string WindowsOutArg = "-twinBuildOut";
        private const string WebGLOutArg = "-twinWebGLOut";

        [MenuItem("AGV Twin/Rebuild Scene")]
        public static void SetupScene()
        {
            Directory.CreateDirectory("Assets/Scenes");
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // 默认相机与灯光，方便在编辑器里直接看到视角；运行时 TwinSceneBuilder 还会再校准一次。
            GameObject cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.035f, 0.055f, 0.075f);
            camera.fieldOfView = 45f;
            camera.transform.position = new Vector3(22f, 32f, -13f);
            camera.transform.rotation = Quaternion.Euler(50f, 0f, 0f);
            cameraObject.AddComponent<AudioListener>();

            GameObject lightObject = new GameObject("Directional Light");
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
            light.shadows = LightShadows.Soft;
            lightObject.transform.rotation = Quaternion.Euler(50f, -35f, 0f);

            GameObject bootstrap = new GameObject("TwinBootstrap");
            TwinSceneBuilder builder = bootstrap.AddComponent<TwinSceneBuilder>();
            builder.backendUrl = "http://127.0.0.1:8000";
            builder.pollSeconds = 1.5f;
            builder.cellSize = 4.0f;
            builder.gridCols = 12;
            builder.gridRows = 8;

            bool saved = EditorSceneManager.SaveScene(scene, ScenePath);
            if (!saved)
            {
                throw new Exception("保存场景失败: " + ScenePath);
            }

            AssetDatabase.Refresh();
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            ConfigurePlayer();
            AssetDatabase.SaveAssets();
            Debug.Log("[TwinProjectBuilder] 场景已生成: " + ScenePath);
        }

        private static void ConfigurePlayer()
        {
            PlayerSettings.companyName = "AGV Twin";
            PlayerSettings.productName = "AGVTwin";
            PlayerSettings.defaultScreenWidth = 1600;
            PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;
        }

        [MenuItem("AGV Twin/Build Windows EXE")]
        public static void BuildWindows()
        {
            string outputPath = GetArgValue(WindowsOutArg);
            if (string.IsNullOrEmpty(outputPath))
            {
                outputPath = Path.GetFullPath(
                    Path.Combine(Application.dataPath, "../../unity_twin_build/AGVTwin.exe")
                );
            }

            string directory = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            BuildTarget target = BuildTarget.StandaloneWindows64;
            if (EditorUserBuildSettings.activeBuildTarget != target)
            {
                EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Standalone, target);
            }

            BuildPlayerOptions options = new BuildPlayerOptions();
            options.scenes = new[] { ScenePath };
            options.locationPathName = outputPath;
            options.target = target;
            options.options = BuildOptions.None;

            UnityEditor.Build.Reporting.BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            {
                throw new Exception(
                    "Windows 构建失败: " + report.summary.result +
                    "，错误数 " + report.summary.totalErrors
                );
            }

            Debug.Log(
                "[TwinProjectBuilder] 构建成功: " + outputPath +
                " (" + report.summary.totalSize + " bytes)"
            );
        }

        [MenuItem("AGV Twin/Build WebGL (frontend/public/unity-twin)")]
        public static void BuildWebGL()
        {
            string outputPath = GetArgValue(WebGLOutArg);
            if (string.IsNullOrEmpty(outputPath))
            {
                outputPath = Path.GetFullPath(
                    Path.Combine(Application.dataPath, "../../frontend/public/unity-twin")
                );
            }
            if (!Directory.Exists(outputPath))
            {
                Directory.CreateDirectory(outputPath);
            }

            ConfigureWebGL();

            BuildTarget target = BuildTarget.WebGL;
            if (EditorUserBuildSettings.activeBuildTarget != target)
            {
                EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.WebGL, target);
            }

            BuildPlayerOptions options = new BuildPlayerOptions();
            options.scenes = new[] { ScenePath };
            options.locationPathName = outputPath;
            options.target = target;
            options.options = BuildOptions.None;

            UnityEditor.Build.Reporting.BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            {
                throw new Exception(
                    "WebGL 构建失败: " + report.summary.result +
                    "，错误数 " + report.summary.totalErrors
                );
            }

            Debug.Log(
                "[TwinProjectBuilder] WebGL 构建成功: " + outputPath +
                " (" + report.summary.totalSize + " bytes)"
            );
        }

        private static void ConfigureWebGL()
        {
            // 使用项目自定义模板 Assets/WebGLTemplates/AgvTwin/index.html
            PlayerSettings.WebGL.template = "PROJECT:AgvTwin";
            // 本地演示使用不压缩输出，Vite 静态服务无需额外配置 Content-Encoding。
            PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
            PlayerSettings.WebGL.dataCaching = true;
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.FullWithoutStacktrace;
        }

        public static void SetupAndBuild()
        {
            SetupScene();
            BuildWindows();
        }

        public static void SetupAndBuildWebGL()
        {
            SetupScene();
            BuildWebGL();
        }

        private static string GetArgValue(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == name) return args[i + 1];
            }
            return null;
        }
    }
}
