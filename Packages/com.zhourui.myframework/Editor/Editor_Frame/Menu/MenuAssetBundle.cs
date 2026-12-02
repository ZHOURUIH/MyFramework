using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEditor;
using static FrameBaseUtility;
using static StringUtility;
using static FileUtility;
using static FrameUtility;
using static FrameDefine;
using static EditorCommonUtility;
using static FrameBaseDefine;
using static EditorDefine;

public class MenuAssetBundle
{
	public const string MENU_NAME = MENU_ROOT_NAME + "AssetBundle/";
	public static bool mIsPackingAssetBundle;
	[MenuItem(MENU_NAME + "打包AssetBundle", false, 0)]
	public static void packAssetBundleMenu()
	{
		packAssetBundle(getBuildTarget(), F_ASSET_BUNDLE_PATH, true);
	}
	[MenuItem(MENU_NAME + "全量重建AssetBundle", false, 0)]
	public static void rebuildAssetBundleMenu()
	{
		packAssetBundle(getBuildTarget(), F_ASSET_BUNDLE_PATH, true, true);
	}
	[MenuItem(MENU_NAME + "刷新AssetBundle名字", false, 1)]
	public static void refreshAllAssetBundleName()
	{
		doRefreshAllAssetBundleName();
	}
	[MenuItem(MENU_NAME + "刷新选中资源的AssetBundle名字", false, 2)]
	public static void refreshSingleAssetBundleName()
	{
		Selection.objects.For(obj =>
		{
			string path = AssetDatabase.GetAssetPath(obj);
			if (path.startWith(P_GAME_RESOURCES_PATH))
			{
				refreshFileAssetBundleName(null, path, isForceSinglePath(projectPathToFullPath(path), FrameEditorSettings.getInstance().ForceSingleFolder));
			}
		});
	}
	// assetBundleName是StreamingAsset下的相对路径,带后缀
	[MenuItem(MENU_NAME + "查找AssetBundle依赖", false, 3)]
	public static void findDependencyMenu()
	{
		string selection = AssetDatabase.GetAssetPath(Selection.activeObject);
		if (!selection.EndsWith(ASSET_BUNDLE_SUFFIX))
		{
			showInfo("需要选中一个" + ASSET_BUNDLE_SUFFIX, true, true);
			return;
		}
		findAllDependencies(selection.removeStart(fullPathToProjectPath(F_ASSET_BUNDLE_PATH)));
	}
	[MenuItem(MENU_NAME + "清除AssetBundle名称", false, 4)]
	public static void clearAllAssetBundleName()
	{
		clearAssetBundleName();
	}
    [MenuItem(MENU_NAME + "AssetBundle依赖分析窗口")]
    public static void OpenAssetBundleDependencyWindow()
    {
        var window = EditorWindow.GetWindow<AssetBundleDependencyWindow>();
        window.titleContent = new GUIContent("AB依赖分析");
        window.minSize = new Vector2(1100.0f, 720.0f);
        window.Show();
    }
    [MenuItem(MENU_NAME + "检测已构建AssetBundle重复资源")]
    public static void OpenAssetBundleDuplicateAssetCheckWindow()
    {
        var window = EditorWindow.GetWindow<AssetBundleDuplicateAssetCheckWindow>();
        window.titleContent = new GUIContent("已构建AB重复资源");
        window.minSize = new Vector2(1080.0f, 700.0f);
        window.Show();
        window.setBundleRootFolder(F_ASSET_BUNDLE_PATH);
    }
    [MenuItem(MENU_NAME + "AssetBundle资源浏览器")]
    public static void OpenAssetBundleStudioWindow()
    {
        var window = EditorWindow.GetWindow<AssetBundleStudioWindow>();
        window.titleContent = new GUIContent("AB资源浏览器");
        window.minSize = new Vector2(1080.0f, 700.0f);
        window.Show();
    }
    //------------------------------------------------------------------------------------------------------------------------------
	public static bool packAssetBundle(BuildTarget target, string outputPath, bool showMessageBox)
	{
		return packAssetBundle(target, outputPath, showMessageBox, false);
	}
	public static bool packAssetBundle(BuildTarget target, string outputPath, bool showMessageBox, bool forceRebuild)
	{
		Debug.Log("打包全部AssetBundle");
		mIsPackingAssetBundle = true;
		try
		{
			if (!generateAltasPathConfig())
			{
				return false;
			}
			DateTime time0 = DateTime.Now;
			clearUnPackAssetBundleName(findFilesNonAlloc(F_GAME_RESOURCES_PATH), FrameEditorSettings.getInstance().UnpackFolder);
			Dictionary<string, BuildAssetBundleInfo> assetBundleMap = doRefreshAllAssetBundleName();
			var option = BuildAssetBundleOptions.StrictMode | BuildAssetBundleOptions.ChunkBasedCompression;
#if WEIXINMINIGAME
			option |= BuildAssetBundleOptions.AppendHashToAssetBundleName;
#endif
			DirectoryInfo output = new(outputPath);
			// 保留 AB 和 manifest 供 Unity 增量构建，避免把 manifest 放进发布目录。
			string cachePath = $"Library/AssetBundleBuild/{Application.unityVersion}/{target}/{(int)option}/{output.Name}/";
			Directory.CreateDirectory(cachePath);
			if (forceRebuild)
			{
				option |= BuildAssetBundleOptions.ForceRebuildAssetBundle;
			}
			var manifest = BuildPipeline.BuildAssetBundles(cachePath, option, target);
			if (manifest == null || !loadAndReadAssetBundleManifest(cachePath, assetBundleMap, null, showMessageBox, true))
			{
				return false;
			}

			output.Create();
			HashSet<string> outputEntries = new() { output.Name, STREAMING_ASSET_FILE };
			bool changed = copyChangedBundle(cachePath, output.FullName, output.Name);
			foreach (string bundle in manifest.GetAllAssetBundles())
			{
				string relative = bundle.rightToLeft();
				outputEntries.Add(relative);
				for (string folder = Path.GetDirectoryName(relative).rightToLeft(); !string.IsNullOrEmpty(folder);
					folder = Path.GetDirectoryName(folder).rightToLeft())
				{
					if (!outputEntries.Add(folder))
					{
						break;
					}
				}
				changed |= copyChangedBundle(cachePath, output.FullName, relative);
			}
			changed |= removeObsoleteOutput(output, "", outputEntries);

			SerializerWrite serializer = new();
			serializer.write(assetBundleMap.Count);
			foreach (BuildAssetBundleInfo bundleInfo in assetBundleMap.Values)
			{
				serializer.writeString(bundleInfo.mBundleName);
				serializer.writeList(bundleInfo.mAssetNames);
				serializer.writeList(bundleInfo.mDependencies);
			}
			string indexPath = Path.Combine(output.FullName, STREAMING_ASSET_FILE);
			byte[] buffer = serializer.getBuffer();
			int size = serializer.getDataSize();
			if (!File.Exists(indexPath) || !File.ReadAllBytes(indexPath).AsSpan().SequenceEqual(buffer.AsSpan(0, size)))
			{
				using (FileStream stream = File.Create(indexPath))
				{
					stream.Write(buffer, 0, size);
				}
				changed = true;
			}
			if (changed)
			{
				AssetDatabase.Refresh();
			}
			showInfo("资源打包结束! 耗时 : " + (DateTime.Now - time0), showMessageBox, false);
			return true;
		}
		finally
		{
			mIsPackingAssetBundle = false;
		}
	}
	private static bool copyChangedBundle(string cachePath, string outputPath, string relative)
	{
		FileInfo source = new(Path.Combine(cachePath, relative));
		FileInfo destination = new(Path.Combine(outputPath, relative));
		if (destination.Exists && source.Length == destination.Length)
		{
			if (source.LastWriteTimeUtc == destination.LastWriteTimeUtc)
			{
				return false;
			}
			using var hash = System.Security.Cryptography.SHA256.Create();
			using var first = source.OpenRead();
			using var second = destination.OpenRead();
			if (hash.ComputeHash(first).AsSpan().SequenceEqual(hash.ComputeHash(second)))
			{
				return false;
			}
		}
		destination.Directory.Create();
		source.CopyTo(destination.FullName, true);
		File.SetLastWriteTimeUtc(destination.FullName, source.LastWriteTimeUtc);
		return true;
	}
	private static bool removeObsoleteOutput(DirectoryInfo directory, string prefix, HashSet<string> outputEntries)
	{
		bool changed = false;
		foreach (FileSystemInfo entry in directory.EnumerateFileSystemInfos())
		{
			if ((prefix.Length == 0 && isKeepFolderOrMeta(entry.Name)) || (entry.Attributes & FileAttributes.ReparsePoint) != 0)
			{
				continue;
			}
			string relative = prefix + entry.Name;
			if (entry is DirectoryInfo child)
			{
				changed |= removeObsoleteOutput(child, relative + "/", outputEntries);
				if (!outputEntries.Contains(relative) && !System.Linq.Enumerable.Any(child.EnumerateFileSystemInfos()))
				{
					child.Delete();
					changed = true;
				}
			}
			else if (!outputEntries.Contains(relative) && !(relative.EndsWith(".meta", StringComparison.Ordinal) &&
				outputEntries.Contains(relative[..^5])))
			{
				entry.Delete();
				changed = true;
			}
		}
		return changed;
	}
	public static bool generateAltasPathConfig()
	{
		// 收集所有图集,然后将信息写入到图集路径的配置文件中,这个文件会在AtlasManager中用到
		List<string> pathList = new();
		HashSet<string> fileNameList = new();
		foreach (string file in findFilesNonAlloc(F_GAME_RESOURCES_PATH, SPRITE_ATLAS_SUFFIX))
		{
			pathList.Add(file.removeStart(F_GAME_RESOURCES_PATH));
			if (!fileNameList.Add(getFileNameNoSuffixNoDir(file)))
			{
				Debug.LogError("存在重名的图集文件:" + getFileNameNoSuffixNoDir(file));
				return false;
			}
		}
		writeTxtFile(F_MISC_PATH + ATLAS_PATH_CONFIG, pathList.stringsToString("\r\n"));
		AssetDatabase.Refresh();
		return true;
	}
	protected static void findAllDependencies(string assetBundleName)
	{
		Debug.Log("开始查找" + assetBundleName + "的依赖项");
		Dictionary<string, HashSet<string>> dependencyList = new();
		if (!loadAndReadAssetBundleManifest(F_ASSET_BUNDLE_PATH, null, dependencyList, true, false))
		{
			showInfo("加载资源清单文件失败", true, true);
			return;
		}
		// List<string>表示这个依赖项的依赖链
		Dictionary<string, List<string>> allDepList = new();
		findAllDependenciesRecursive(dependencyList, assetBundleName, allDepList);
		Debug.Log("开始查找" + assetBundleName + "的所有递归依赖项,共" + allDepList.Count.IToS() + "个");
		foreach (var item in allDepList)
		{
			string chain = EMPTY;
			item.Value.For(item0 => chain += item0 + "->");
			Debug.Log(colorString("00FF00FF", item.Key) + ",依赖链:" + chain.removeEnd("->"));
		}
		Debug.Log("查找" + assetBundleName + "的所有递归依赖项完成");
	}
	protected static void findAllDependenciesRecursive(Dictionary<string, HashSet<string>> dependencyList, string assetBundleName, Dictionary<string, List<string>> allDepList)
	{
		if (!dependencyList.TryGetValue(assetBundleName, out var depList))
		{
			return;
		}
		List<string> curChain = allDepList.get(assetBundleName);
		foreach (string dep in depList)
		{
			List<string> chain = new();
			chain.addRange(curChain);
			chain.Add(assetBundleName);
			allDepList.TryAdd(dep, chain);
			findAllDependenciesRecursive(dependencyList, dep, allDepList);
		}
	}
	// 所有所有AssetBundle的直接依赖项
	protected static bool loadAndReadAssetBundleManifest(string manifestPath, Dictionary<string, BuildAssetBundleInfo> assetBundleMap, Dictionary<string, HashSet<string>> dependencyList, bool showErrorMessageBox, bool checkDep)
	{
		AssetBundle assetBundle = AssetBundle.LoadFromFile(manifestPath + getFolderName(manifestPath));
		if (assetBundle == null)
		{
			showInfo("加载AssetBundleManifest失败", showErrorMessageBox, true);
			return false;
		}
		bool result = true;
		if (checkDep)
		{
			result = checkDependency(assetBundle, showErrorMessageBox);
		}
		Dictionary<string, HashSet<string>> tempDepList = dependencyList;
		tempDepList ??= new();
		result = result && readAssetBundleManifest(assetBundle, assetBundleMap, tempDepList, showErrorMessageBox);
		assetBundle.Unload(true);
		return result;
	}
	protected static bool checkDependency(AssetBundle assetBundle, bool showErrorMessageBox)
	{
		Dictionary<string, HashSet<string>> tempDepList = new();
		var manifest = assetBundle.LoadAsset<AssetBundleManifest>("AssetBundleManifest");
		// 先检查一次是否有互相依赖的资源
		foreach (string bundle in manifest.GetAllAssetBundles())
		{
			string bundleName = bundle.rightToLeft();
			// 遍历当前AB的所有依赖项
			foreach (string dep in manifest.GetAllDependencies(bundleName))
			{
				// 查找依赖项中是否有依赖当前AssetBundle的
				if (tempDepList.TryGetValue(dep, out var depList) && depList.Contains(bundleName))
				{
					showInfo("AssetBundle dependency error! " + dep + ", " + bundleName, showErrorMessageBox, true);
					return false;
				}
			}
		}
		return true;
	}
	protected static bool readAssetBundleManifest(AssetBundle assetBundle, Dictionary<string, BuildAssetBundleInfo> assetBundleMap, Dictionary<string, HashSet<string>> tempDepList, bool showErrorMessageBox)
	{
		var manifest = assetBundle.LoadAsset<AssetBundleManifest>("AssetBundleManifest");
		// 遍历所有AB
		foreach (string bundle in manifest.GetAllAssetBundles())
		{
			string bundleName = bundle.rightToLeft();
			BuildAssetBundleInfo bundleInfo = null;
			if (assetBundleMap != null && !assetBundleMap.TryGetValue(bundleName, out bundleInfo))
			{
				continue;
			}
			HashSet<string> dependencySet = new();
			// 遍历当前AB的所有依赖项
			foreach (string dep in manifest.GetDirectDependencies(bundleName))
			{
				string depName = dep.rightToLeft();
				bundleInfo?.AddDependence(depName);
				dependencySet.Add(depName);
				// 查找依赖项中是否有依赖当前AssetBundle的
				if (tempDepList.TryGetValue(depName, out var depList) && depList.Contains(bundleName))
				{
					showInfo("AssetBundle dependency error! " + depName + ", " + bundleName, showErrorMessageBox, true);
					return false;
				}
			}
			if (!tempDepList.TryAdd(bundleName, dependencySet))
			{
				showInfo("已经存在一个名为:" + bundleName + "的AssetBundle", showErrorMessageBox, true);
				return false;
			}
		}
		return true;
	}
	// 显示一个提示信息
	protected static void showInfo(string str, bool showBox, bool isError)
	{
		if (isError)
		{
			Debug.LogError(str);
		}
		else
		{
			Debug.Log(str);
		}
		if (showBox)
		{
			displayDialog(isError ? "错误" : "提示", str, "确认");
		}
	}
	// 刷新指定文件的所属AssetBundle名字
	protected static string refreshFileAssetBundleName(Dictionary<string, BuildAssetBundleInfo> assetBundleMap, string file, bool forceSingle = false)
	{
		AssetImporter importer = AssetImporter.GetAtPath(file);
		if (importer == null)
		{
			return EMPTY;
		}
		// Unity禁止对脚本资源调用SetAssetBundleNameAndVariant,
		// 即使只是使用null清除AssetBundle名也会报错
		if (importer is MonoImporter)
		{
			return EMPTY;
		}

		string fileName = file.rightToLeft();
		bool atlasSource = fileName.endWith(".png", false) && isUnpackPath(fileName, FrameEditorSettings.getInstance().AtlasSourceFolder);
		string bundleName = atlasSource ? EMPTY : generateFileAssetBundleName(fileName, forceSingle);
		if (bundleName.isEmpty())
		{
			if (!importer.assetBundleName.isEmpty() || !importer.assetBundleVariant.isEmpty())
			{
				importer.SetAssetBundleNameAndVariant(null, null);
			}
			return EMPTY;
		}
		if (importer.assetBundleName != bundleName)
		{
			importer.assetBundleName = bundleName;
		}
		if (assetBundleMap != null)
		{
			// 存储bundleInfo
			if (!assetBundleMap.TryGetValue(bundleName, out BuildAssetBundleInfo bundleInfo))
			{
				bundleInfo = new(bundleName);
				assetBundleMap.Add(bundleName, bundleInfo);
			}
			// 去除Asset/GameResources/前缀,只保留GameResources下相对路径,并且需要是小写的
			bundleInfo.mAssetNames.Add(fileName.removeStart(P_GAME_RESOURCES_PATH).ToLower());
		}
		return bundleName;
	}
	// 判断一个路径是否是不需要打包的路径
	protected static bool isUnpackPath(string path, List<string> unpackList)
	{
		string pathUnderResources = path.removeStart(P_GAME_RESOURCES_PATH, false).ensureSuffix("/").rightToLeft();
		return unpackList.contains(name => pathUnderResources.startWith(name, false));
	}
	// 判断一个路径是否是不需要打包的路径
	protected static bool isForceSinglePath(string path, List<string> singlePathList)
	{
		return singlePathList.contains(path.removeStart(P_GAME_RESOURCES_PATH, false).ensureSuffix("/").rightToLeft());
	}
	// fullPath是以Asset开头的路径
	protected static bool refreshAssetBundleNames(string fullPath, Dictionary<string, BuildAssetBundleInfo> assetBundleMap, bool showErrorMessageBox)
	{
		if (isUnpackPath(fullPath, FrameEditorSettings.getInstance().UnpackFolder))
		{
			return true;
		}
		string[] files = Directory.GetFiles(fullPath);
		if (files.isEmpty())
		{
			return true;
		}
		bool isForceSingle = isForceSinglePath(fullPath, FrameEditorSettings.getInstance().ForceSingleFolder);
		foreach (string file in files)
		{
			if (!file.endWith(".meta") && refreshFileAssetBundleName(assetBundleMap, file.rightToLeft(), isForceSingle) == null)
			{
				showInfo("生成AssetBundle名字失败:" + file, showErrorMessageBox, true);
				return false;
			}
		}
		return true;
	}
	protected static Dictionary<string, BuildAssetBundleInfo> doRefreshAllAssetBundleName()
	{
		Dictionary<string, BuildAssetBundleInfo> assetBundleMap = new();
		foreach (string dir in getAllSubResDirs(P_GAME_RESOURCES_PATH))
		{
			if (!refreshAssetBundleNames(dir, assetBundleMap, true))
			{
				break;
			}
		}
		EditorUtility.UnloadUnusedAssetsImmediate();
		AssetDatabase.Refresh();
		return assetBundleMap;
	}
	// 递归获取所有子目录文件夹
	protected static List<string> getAllSubResDirs(string fullPath)
	{
		List<string> dirList = new();
		getAllSubResDirsInternal(fullPath, dirList);
		return dirList;
	}
	// 递归获取所有子目录文件夹
	protected static void getAllSubResDirsInternal(string fullPath, List<string> dirList)
	{
		if (dirList == null || fullPath.isEmpty())
		{
			return;
		}
		foreach (string dir in Directory.GetDirectories(fullPath).safe())
		{
			getAllSubResDirsInternal(dir.rightToLeft(), dirList);
		}
		dirList.Add(fullPath);
	}
	// 创建和清理输出目录
	protected static void createOrClearOutPath(string outputPath)
	{
		if (!Directory.Exists(outputPath))
		{
			Directory.CreateDirectory(outputPath);
			return;
		}

		// 查找目录下的所有第一级子目录
		foreach (string dir in Directory.GetDirectories(outputPath))
		{
			// 只删除不需要保留的目录
			if (!isKeepFolderOrMeta(getFileNameWithSuffix(dir)))
			{
				Directory.Delete(dir, true);
			}
		}
		// 查找目录下的所有第一级文件
		foreach (string file in Directory.GetFiles(outputPath))
		{
			if (!isKeepFolderOrMeta(getFileNameWithSuffix(file)))
			{
				File.Delete(file);
			}
		}
	}
	protected static bool isKeepFolderOrMeta(string name)
	{
		return FrameEditorSettings.getInstance().KeepFolder.contains(folder => folder == name || folder + ".meta" == name);
	}
	// 清理之前设置的bundleName
	protected static void clearAssetBundleName()
	{
		foreach (string file in findFilesNonAlloc(F_GAME_RESOURCES_PATH))
		{
			string fileName = fullPathToProjectPath(file);
			if (fileName.endWith(".meta"))
			{
				continue;
			}
			AssetImporter importer = AssetImporter.GetAtPath(fileName);
			if (importer != null)
			{
				importer.assetBundleName = EMPTY;
			}
		}
		AssetDatabase.RemoveUnusedAssetBundleNames();
		AssetDatabase.Refresh();
	}
	// 清除所有不需要打包AB的资源meta中记录的AB名
	protected static void clearUnPackAssetBundleName(List<string> fileList, List<string> unpackList)
	{
		foreach (string file in fileList)
		{
			if (file.endWith(".meta"))
			{
				continue;
			}
			string projectFileName = fullPathToProjectPath(file);
			string fileName = projectFileName.removeStart(P_GAME_RESOURCES_PATH, false);
			foreach (string unpack in unpackList)
			{
				if (!fileName.startWith(unpack, false))
				{
					continue;
				}
				AssetImporter importer = AssetImporter.GetAtPath(projectFileName);
				if (importer != null && !importer.assetBundleName.isEmpty())
				{
					importer.assetBundleName = EMPTY;
				}
				break;
			}
		}
		AssetDatabase.Refresh();
	}
}