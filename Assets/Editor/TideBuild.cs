using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class TideBuild
{
    private const string OutputPath = "Builds/StarTide/StarTide.exe";

    [MenuItem("StarTide/Build Windows")]
    public static void QueueBuild() => EditorApplication.delayCall += Windows;

    [MenuItem("StarTide/Close QA", true)]
    public static bool IsBatch() => Application.isBatchMode;

    [MenuItem("StarTide/Close QA")]
    public static void EndQA()
    {
        if (Application.isBatchMode) EditorApplication.delayCall += () => EditorApplication.Exit(0);
    }

    public static void Windows()
    {
        string[] scenes = EditorBuildSettings.scenes
            .Where(scene => scene.enabled && !string.IsNullOrWhiteSpace(scene.path))
            .Select(scene => scene.path)
            .ToArray();

        if (scenes.Length == 0)
        {
            throw new InvalidOperationException("No enabled scenes found in EditorBuildSettings.scenes.");
        }

        foreach (string scenePath in scenes)
        {
            if (!File.Exists(scenePath))
            {
                throw new FileNotFoundException(
                    $"Enabled build scene does not exist: '{scenePath}'.",
                    scenePath);
            }
        }

        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
        {
            bool switched = EditorUserBuildSettings.SwitchActiveBuildTarget(
                BuildTargetGroup.Standalone,
                BuildTarget.StandaloneWindows64);
            if (!switched)
            {
                throw new InvalidOperationException(
                    "Failed to switch active build target to StandaloneWindows64.");
            }
        }

        if (PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone) != ScriptingImplementation.Mono2x)
        {
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
        }

        string outputDir = Path.GetDirectoryName(OutputPath);
        if (!string.IsNullOrEmpty(outputDir))
        {
            Directory.CreateDirectory(outputDir);
        }

        BuildPlayerOptions buildOptions = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = OutputPath,
            targetGroup = BuildTargetGroup.Standalone,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        };

        BuildReport report = BuildPipeline.BuildPlayer(buildOptions);
        if (report == null)
        {
            throw new InvalidOperationException("BuildPipeline.BuildPlayer returned a null BuildReport.");
        }

        BuildSummary summary = report.summary;
        if (summary.result != BuildResult.Succeeded)
        {
            throw new InvalidOperationException(
                $"Windows x64 Mono build failed: result={summary.result}, " +
                $"totalErrors={summary.totalErrors}, totalWarnings={summary.totalWarnings}, " +
                $"outputPath='{summary.outputPath}'.");
        }

        if (!File.Exists(OutputPath))
        {
            throw new FileNotFoundException(
                $"Build reported Succeeded, but output executable is missing at '{OutputPath}'.",
                OutputPath);
        }

        Debug.Log(
            $"Windows x64 Mono build succeeded: outputPath='{summary.outputPath}', " +
            $"totalSize={summary.totalSize} bytes, totalTime={summary.totalTime}, " +
            $"totalWarnings={summary.totalWarnings}.");
    }
}
