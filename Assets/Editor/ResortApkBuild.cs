using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class ResortApkBuild
{
    [InitializeOnLoadMethod]
    private static void RegisterBuildHandler()
    {
        BuildPlayerWindow.RegisterBuildPlayerHandler(BuildFromWindow);
    }

    private static void BuildFromWindow(BuildPlayerOptions options)
    {
        if (options.target == BuildTarget.Android && IsApkPath(options.locationPathName))
            options.options = UseApkCompression(options.options);

        BuildPlayerWindow.DefaultBuildMethods.BuildPlayer(options);
    }

    // Batch mode: -buildTarget Android -executeMethod ResortApkBuild.Build
    public static void Build()
    {
        var outputPath = Environment.GetEnvironmentVariable("RESORT_EMPIRE_APK_PATH");
        if (!IsApkPath(outputPath))
            throw new BuildFailedException("Set RESORT_EMPIRE_APK_PATH to the output .apk path.");

        outputPath = Path.GetFullPath(outputPath);
        Directory.CreateDirectory(Path.GetDirectoryName(outputPath));

        var buildAppBundle = EditorUserBuildSettings.buildAppBundle;
        var exportGradleProject = EditorUserBuildSettings.exportAsGoogleAndroidProject;
        try
        {
            EditorUserBuildSettings.buildAppBundle = false;
            EditorUserBuildSettings.exportAsGoogleAndroidProject = false;

            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray(),
                locationPathName = outputPath,
                target = BuildTarget.Android,
                options = UseApkCompression(BuildOptions.None)
            });

            if (report.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException($"APK build {report.summary.result} with {report.summary.totalErrors} errors.");

            Debug.Log($"Built LZ4HC APK at {report.summary.outputPath}.");
        }
        finally
        {
            EditorUserBuildSettings.buildAppBundle = buildAppBundle;
            EditorUserBuildSettings.exportAsGoogleAndroidProject = exportGradleProject;
        }
    }

    private static bool IsApkPath(string path) =>
        string.Equals(Path.GetExtension(path), ".apk", StringComparison.OrdinalIgnoreCase);

    // Default ZIP packaging can stall startup on Pixel 9. LZ4HC passed the device check.
    private static BuildOptions UseApkCompression(BuildOptions options) =>
        (options & ~BuildOptions.CompressWithLz4) | BuildOptions.CompressWithLz4HC;
}
