using System.IO;
using UnityEngine;
using UnityEditor;
using UnityEngine.U2D;
using UnityEditor.U2D;
using static FrameDefine;
using static FrameUtility;
using static FileUtility;
using static StringUtility;
using static EditorCommonUtility;

public class AssetsImport : AssetPostprocessor
{
	//所有的资源的导入，删除，移动，都会调用此方法，注意，这个方法是static的
	public static void OnPostprocessAllAssets(string[] importedAsset, string[] deletedAssets, string[] movedAssets, string[] movedFromAssetPaths)
	{
		if (MenuAssetBundle.mIsPackingAssetBundle || BuildPipeline.isBuildingPlayer)
		{
			return;
		}
		foreach (string path in importedAsset)
		{
			checkChangedAsset(path);
		}
		foreach (string path in movedAssets)
		{
			checkChangedAsset(path);
			if (path.startWith(P_GAME_RESOURCES_PATH) && AssetDatabase.IsValidFolder(path))
			{
				foreach (string file in findFilesNonAlloc(projectPathToFullPath(path)))
				{
					if (!file.endWith(".meta"))
					{
						checkChangedAsset(fullPathToProjectPath(file));
					}
				}
			}
		}
	}
	private static void checkChangedAsset(string path)
	{
		if (!path.startWith(P_GAME_RESOURCES_PATH))
		{
			return;
		}
		if (path.Contains('　'))
		{
			Debug.LogError("文件名带中文的空格,可能会引起打包报错,file:" + path);
		}

		bool isScene = path.endWith(".unity", false);
		string scene = isScene ? path : path + ".unity";
		if (isScene ? AssetDatabase.IsValidFolder(removeSuffix(scene)) : AssetDatabase.IsValidFolder(path) && File.Exists(scene))
		{
			Debug.LogError("场景文件所在目录中有文件夹与场景重名,会导致打包失败,场景:" + scene, loadAsset(scene));
		}
		if (!path.endWith(SPRITE_ATLAS_SUFFIX, false))
		{
			return;
		}
		var atlas = loadAsset<SpriteAtlas>(path);
		if (atlas == null)
		{
			return;
		}
		SpriteAtlasPackingSettings settings = atlas.GetPackingSettings();
		if (settings.enableRotation)
		{
			Debug.LogError("SpriteAtlas不应该启用enableRotation:" + path + ",如果已经确认正确,则可以忽略", atlas);
		}
		if (settings.enableTightPacking)
		{
			Debug.LogError("SpriteAtlas不应该启用enableTightPacking:" + path + ",如果已经确认正确,则可以忽略", atlas);
		}
	}
	// 图片的导入
	public void OnPreprocessTexture()
	{
		if (MenuAssetBundle.mIsPackingAssetBundle || BuildPipeline.isBuildingPlayer)
		{
			return;
		}
		var textureImporter = assetImporter as TextureImporter;
		// 是否启用mipmaps
#if !PROJECT_2D
		textureImporter.mipmapEnabled = !FrameEditorSettings.getInstance().NoMipmapsPath.contains(path => textureImporter.assetPath.StartsWith(path));
#else
		textureImporter.mipmapEnabled = false;
#endif
		// 如果是属于一个SpriteAtlas的图片,则不进行压缩
		if (isSpriteInAtlas(textureImporter.assetPath))
		{
			textureImporter.textureCompression = TextureImporterCompression.Uncompressed;
			setPlatformUncompressed(textureImporter, "Android");
			setPlatformUncompressed(textureImporter, "iPhone");
			setPlatformUncompressed(textureImporter, "Standalone");
		}
		else
		{
			if (textureImporter.textureType == TextureImporterType.Sprite && textureImporter.spriteImportMode == SpriteImportMode.Multiple)
			{
				setPlatformMultiSpriteImport(textureImporter, "Android");
				setPlatformMultiSpriteImport(textureImporter, "iPhone");
				setPlatformMultiSpriteImport(textureImporter, "Standalone");
			}
		}
	}
	void setPlatformUncompressed(TextureImporter importer, string platform)
	{
		TextureImporterPlatformSettings settings = importer.GetPlatformTextureSettings(platform);
		settings.overridden = true;
		settings.format = TextureImporterFormat.RGBA32;
		settings.textureCompression = TextureImporterCompression.Uncompressed;
		importer.SetPlatformTextureSettings(settings);
	}
	void setPlatformMultiSpriteImport(TextureImporter importer, string platform)
	{
		TextureImporterPlatformSettings settings = importer.GetPlatformTextureSettings(platform);
		settings.overridden = true;
		settings.maxTextureSize = 4096;
		importer.SetPlatformTextureSettings(settings);
	}
	// 导入音频,由编辑器自动在导入音频资源时调用
	public void OnPostprocessAudio(AudioClip clip)
	{
		if (MenuAssetBundle.mIsPackingAssetBundle || BuildPipeline.isBuildingPlayer)
		{
			return;
		}
#if !UNITY_WEBGL
		var audioImporter = assetImporter as AudioImporter;
		AudioImporterSampleSettings settings = new();
		// 根据音频时长设置属性
		// 音频时间长度小于 1 秒
		if (clip.length < 1)
		{
			audioImporter.loadInBackground = false;
			settings.loadType = AudioClipLoadType.DecompressOnLoad;
			settings.compressionFormat = AudioCompressionFormat.ADPCM;
		}
		// 音频时间长度大于 1 秒 ，小于 3 秒
		else if (clip.length < 3)
		{
			audioImporter.loadInBackground = false;
			settings.loadType = AudioClipLoadType.CompressedInMemory;
			settings.compressionFormat = AudioCompressionFormat.ADPCM;
		}
		// 音频时间长度大于 3 秒 
		else
		{
			audioImporter.loadInBackground = true;
			settings.loadType = AudioClipLoadType.Streaming;
			settings.compressionFormat = AudioCompressionFormat.Vorbis;
			settings.quality = 0.7f;
		}
		settings.sampleRateSetting = AudioSampleRateSetting.OverrideSampleRate;
		settings.sampleRateOverride = 22050;
		settings.preloadAudioData = false;
		// 进行设置
		audioImporter.defaultSampleSettings = settings;
		audioImporter.forceToMono = true;
#endif
	}
	// 导入模型前调用
	public void OnPreprocessModel()
	{
		if (MenuAssetBundle.mIsPackingAssetBundle || BuildPipeline.isBuildingPlayer)
		{
			return;
		}
		var modelImporter = assetImporter as ModelImporter;
		modelImporter.materialImportMode = ModelImporterMaterialImportMode.None;
		modelImporter.sortHierarchyByName = true;
		modelImporter.importCameras = false;
		modelImporter.importLights = false;
		modelImporter.importBlendShapes = false;
		modelImporter.importVisibility = false;
		modelImporter.preserveHierarchy = true;
		modelImporter.meshCompression = ModelImporterMeshCompression.High;
		modelImporter.weldVertices = true;
		modelImporter.importBlendShapeNormals = ModelImporterNormals.None;
	}
}