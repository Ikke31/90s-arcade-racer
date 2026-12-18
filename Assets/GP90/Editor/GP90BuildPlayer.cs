using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace GP90.EditorTools
{
    /// <summary>Windows build of the game (menu GP90 > Build Windows Player, or -executeMethod for batch mode).</summary>
    public static class GP90BuildPlayer
    {
        public const string DefaultPath = "D:/Ripping/GP90s_Demo_Build/GP90s_Demo.exe";

        [MenuItem("GP90/Build Windows Player")]
        public static void Build()
        {
            string path = System.Environment.GetEnvironmentVariable("GP90_BUILD_PATH") ?? DefaultPath;
            var options = new BuildPlayerOptions
            {
                scenes = new[] { "Assets/TAKEOVER/scenes/Bonus_9OsGP.unity" },
                locationPathName = path,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None,
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            Debug.Log("[GP90] Build " + report.summary.result + ": " + path + " (" + (report.summary.totalSize / (1024 * 1024)) + " MB, "
                      + report.summary.totalErrors + " errors)");
            if (Application.isBatchMode) EditorApplication.Exit(report.summary.result == BuildResult.Succeeded ? 0 : 1);
        }
    }
}
