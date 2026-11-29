using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class FastSpriteComparisonBuild
{
	private const string SceneGuid = "d01a7a2f53e043f4a9ac4e6b7f1c609b";

	[MenuItem("FastGUI/Benchmark/Build Sprite Component Comparison (Windows)")]
	public static void build()
	{
		string folder = Path.GetFullPath(Path.Combine(Application.dataPath, "../Output/SpriteComponentComparison"));
		string target = Path.Combine(folder, "Player/FastSpriteComparison.exe");
		Directory.CreateDirectory(Path.GetDirectoryName(target));
		string scene = AssetDatabase.GUIDToAssetPath(SceneGuid);
		if (string.IsNullOrEmpty(scene))
		{
			throw new BuildFailedException("Import the Sprite Component Comparison sample before building it.");
		}
		BuildReport report = BuildPipeline.BuildPlayer(new[] { scene }, target, BuildTarget.StandaloneWindows64, BuildOptions.Development);
		if (report.summary.result != BuildResult.Succeeded)
		{
			throw new BuildFailedException("Sprite comparison build: " + report.summary.result);
		}
		File.WriteAllText(Path.Combine(folder, "RunComparison.cmd"),
			"@echo off\r\nstart \"\" \"%~dp0Player\\FastSpriteComparison.exe\" -force-d3d11 -force-d3d11-bitblt-model " +
			"-screen-fullscreen 0 -screen-width 1280 -screen-height 960 -spriteCompareOutput \"%~dp0Runs\"\r\n");
		Debug.Log("SPRITE_COMPARISON_PLAYER " + target);
	}
}
