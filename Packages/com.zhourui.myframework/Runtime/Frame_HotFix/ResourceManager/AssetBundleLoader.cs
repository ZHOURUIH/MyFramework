using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using static FileUtility;
using static FrameBaseDefine;
using static FrameBaseHotFix;
using static FrameBaseUtility;
using static FrameDefine;
using static FrameUtility;
using static ResourceUtility;
using static StringUtility;
using static UnityUtility;
using UObject = UnityEngine.Object;

// 从AssetBundle中加载资源
// 管理所有AB的加载、依赖解析、资源对象到AB的映射,提供同步/异步加载和卸载接口
public class AssetBundleLoader
{
	protected Dictionary<UObject, AssetBundleInfo> mAssetToAssetBundleInfo = new(); // 根据加载的Asset查找所属AssetBundle的列表
	protected Dictionary<string, AssetBundleInfo> mAssetBundleInfoList = new();     // 根据名字查找AssetBundle的列表,此名字不含后缀
	protected Dictionary<string, AssetInfo> mAssetToBundleInfo = new();             // 根据资源文件名查找Asset信息的列表,初始化时就会填充此列表
	protected HashSet<Coroutine> mCoroutineList = new();                            // 当前的协程列表
	protected HashSet<string> mDontUnloadAssetBundle = new();                       // 即使没有引用也不会调用卸载的AssetBundle
	protected List<AssetBundleInfo> mDelayUnloadAssetBundleList = new();             // 当前正在等待延迟卸载的AssetBundle,只有这些AssetBundle需要每帧更新
	protected string mDownloadURL;                                                  // 资源包下载的地址
	protected bool mAutoLoad = true;                                                // 当资源可用时是否自动初始化AssetBundle
	protected bool mInited;                                                         // AssetBundleLoader是否已经初始化
	public void initAssets(Action callback)
	{
		if (!mAutoLoad)
		{
			callback?.Invoke();
			return;
		}

		// 卸载所有已加载的AssetBundle
		unloadAll();
		// 加载AssetBundle的配置文件
		GameEntryBase.startCoroutine(loadStreamingAssetsConfig(callback));
	}
	public void setAutoLoad(bool autoLoad) { mAutoLoad = autoLoad; }
	public void update(float elapsedTime)
	{
		if (!mInited)
		{
			return;
		}

		// 只更新正在等待延迟卸载的资源包,避免每帧遍历全部AssetBundleInfo
		// 倒序遍历允许AssetBundleInfo在update->unload->notifyChildUnload过程中将新的父节点追加到列表
		for (int i = mDelayUnloadAssetBundleList.Count - 1; i >= 0; --i)
		{
			if (!mDelayUnloadAssetBundleList[i].update(elapsedTime))
			{
				mDelayUnloadAssetBundleList.RemoveAt(i);
			}
		}
	}
	public void destroy()
	{
		unloadAll();
	}
	// StreamingAssets下的相对路径,带后缀,会自动转换为小写
	public void addDontUnloadAssetBundle(string bundleFileName)
	{
		mDontUnloadAssetBundle.Add(bundleFileName.ToLower());
	}
	public bool isDontUnloadAssetBundle(string bundleFileName) { return mDontUnloadAssetBundle.Contains(bundleFileName); }
	public void unloadAll()
	{
		// StopCoroutine期间协程可能进入finally并尝试从mCoroutineList移除自己,
		// 所以不能直接遍历mCoroutineList停止协程。
		// 使用ListScope从List对象池取得临时列表,避免这里产生临时GC。
		using var a = new ListScope<Coroutine>(out var coroutineList);
		coroutineList.AddRange(mCoroutineList);
		mCoroutineList.Clear();
		foreach (Coroutine item in coroutineList)
		{
			if (item != null)
			{
				GameEntryBase.getInstance().StopCoroutine(item);
			}
		}
		mAssetToAssetBundleInfo.Clear();
		foreach (var item in mAssetBundleInfoList)
		{
			item.Value.unload();
		}
		// unload过程中可能因为依赖关系重新加入延迟卸载列表,全部卸载完成后统一清空
		mDelayUnloadAssetBundleList.Clear();
	}
	public bool unloadAsset(UObject asset, bool showError)
	{
		if (asset == null)
		{
			return false;
		}
		// 查找对应的AssetBundle
		if (!mAssetToAssetBundleInfo.Remove(asset, out AssetBundleInfo info))
		{
			if (showError)
			{
				logWarning("卸载失败,资源可能已经卸载,asset:" + asset.name);
			}
			return false;
		}
		if (!info.unloadAsset(asset))
		{
			return false;
		}
		return true;
	}
	public bool isInited() { return mInited; }
	public Dictionary<string, AssetBundleInfo> getAssetBundleInfoList() { return mAssetBundleInfoList; }
	public void setDownloadURL(string url) { mDownloadURL = url; }
	public string getDownloadURL() { return mDownloadURL; }
	// 因为在初始化过程中需要调用该函数,所以此处不检测是否初始化完成
	public AssetBundleInfo getAssetBundleInfo(string name) { return mAssetBundleInfoList.get(name); }
	public void unloadAssetBundle(string bundleName)
	{
        bundleName = bundleName.removeEnd(ASSET_BUNDLE_SUFFIX);
        if (!mAssetBundleInfoList.TryGetValue(bundleName.ToLower(), out AssetBundleInfo info))
		{
			return;
		}
		foreach (var item in info.getAssetList())
		{
			mAssetToAssetBundleInfo.Remove(item.Value.getAsset());
		}
		info.unload();
	}
	// 卸载指定路径中的所有资源包
	public void unloadPath(string path)
	{
		path = path.ToLower();
		foreach (var item in mAssetBundleInfoList)
		{
			if (!item.Key.startWith(path))
			{
				continue;
			}
			item.Value.unload();
		}
	}
	// 得到文件夹中的所有文件,文件夹被打包成一个AssetBundle,返回AssetBundle中的所有资源名
	public void getFileList(string path, List<string> list)
	{
		if (!mInited)
		{
			logError("AssetBundleLoader is not inited!");
			return;
		}
		removeEndSlash(ref path);
		list.Clear();
		// 该文件夹被打包成一个AssetBundle
		foreach (var item in mAssetBundleInfoList)
		{
			if (!item.Key.startWith(path))
			{
				continue;
			}
			foreach (var asset in item.Value.getAssetList())
			{
				list.Add(removeSuffix(asset.Key));
			}
		}
	}
	// 资源是否已经加载,文件名称带后缀,GameResources下的相对路径
	public bool isAssetLoaded<T>(string fileName) where T : UObject
	{
		if (!mInited)
		{
			logError("AssetBundleLoader is not inited!");
			return false;
		}
		// 找不到资源则直接返回
		string fileNameLower = fileName.ToLower();
		if (!mAssetToBundleInfo.TryGetValue(fileNameLower, out AssetInfo asset))
		{
			logError("can not find resource : " + fileName + ",请确认文件存在,且带后缀名,且不能使用反斜杠\\," + (fileName.Contains(' ') || fileName.Contains('　') ? "注意此文件名中带有空格" : ""));
			return false;
		}
		AssetBundleInfo bundleInfo = asset.getAssetBundle();
		return bundleInfo.getLoadState() == LOAD_STATE.LOADED && bundleInfo.getAssetInfo(fileNameLower).isLoaded();
	}
	// 获得资源,如果资源包未加载,则返回空,文件名称带后缀,GameResources下的相对路径
	public T getAsset<T>(string fileName) where T : UObject
	{
		if (!mInited)
		{
			logError("AssetBundleLoader is not inited!");
			return null;
		}
		// 只返回第一个找到的资源
		string fileNameLower = fileName.ToLower();
		return mAssetToBundleInfo.get(fileNameLower)?.getAssetBundle().getAssetInfo(fileNameLower).getAsset() as T;
	}
	// 检查指定的已加载的AssetBundle的依赖项是否有未加载的情况,如果有未加载的则同步加载,不含后缀
    public void checkAssetBundleDependenceLoaded(string bundleName)
	{
		if (!mInited)
		{
			return;
		}
		bundleName = bundleName.removeEnd(ASSET_BUNDLE_SUFFIX);
		mAssetBundleInfoList.get(bundleName.ToLower())?.checkAssetBundleDependenceLoaded();
	}
	// 异步加载资源包,如果资源包未下载,则会先开始下载,不含后缀
	public void loadAssetBundleAsync(string bundleName, AssetBundleCallback callback)
	{
		if (!mInited)
		{
			logError("AssetBundleLoader is not inited!");
			callback?.Invoke(null);
			return;
		}
		bundleName = bundleName.removeEnd(ASSET_BUNDLE_SUFFIX);
		if (!mAssetBundleInfoList.TryGetValue(bundleName.ToLower(), out AssetBundleInfo info))
		{
			logError("can not find AssetBundle : " + bundleName);
			FrameCrossParam.mHotFixStartupError?.Invoke("资源清单中找不到资源包: " + bundleName);
			callback?.Invoke(null);
			return;
		}
		info.loadAssetBundleAsync(callback);
	}
	// 同步加载资源包,不含后缀
	public void loadAssetBundle(string bundleName, List<UObject> assetList)
	{
		if (!mInited)
		{
			logError("AssetBundleLoader is not inited!");
			return;
		}
		bundleName = bundleName.removeEnd(ASSET_BUNDLE_SUFFIX);
		if (mAssetBundleInfoList.TryGetValue(bundleName.ToLower(), out AssetBundleInfo bundleInfo))
		{
			if (bundleInfo.getLoadState() == LOAD_STATE.DOWNLOADING ||
				bundleInfo.getLoadState() == LOAD_STATE.LOADING ||
				bundleInfo.getLoadState() == LOAD_STATE.WAIT_FOR_LOAD)
			{
				logError("asset bundle is loading or waiting for load, can not load again! name : " + bundleName);
				return;
			}
			// 如果还未加载,则加载资源包
			if (bundleInfo.getLoadState() == LOAD_STATE.NONE)
			{
				bundleInfo.loadAssetBundle();
			}
			// 加载完毕,返回资源列表
			if (bundleInfo.getLoadState() == LOAD_STATE.LOADED)
			{
				if (assetList == null)
				{
					return;
				}
				foreach (var item in bundleInfo.getAssetList())
				{
					assetList.addIf(item.Value.getAsset(), item.Value.isLoaded());
				}
				return;
			}
		}
		return;
	}
	// 同步加载资源,文件名称带后缀,GameResources下的相对路径
	public UObject[] loadSubAsset<T>(string fileName, out UObject mainAsset) where T : UObject
	{
		mainAsset = null;
		if (!mInited)
		{
			logError("AssetBundleLoader is not inited!");
			return null;
		}
		// 只加载第一个找到的资源,所以不允许有重名的同类资源
		string fileNameLower = fileName.ToLower();
		return mAssetToBundleInfo.get(fileNameLower)?.getAssetBundle().loadSubAssets(fileNameLower, out mainAsset);
	}
	// 同步加载资源,文件名称带后缀,GameResources下的相对路径
	public T loadAsset<T>(string fileName) where T : UObject
	{
		if (!mInited)
		{
			logError("AssetBundleLoader is not inited!");
			return null;
		}
		string fileNameLower = fileName.ToLower();
		return mAssetToBundleInfo.get(fileNameLower)?.getAssetBundle().loadAsset<T>(fileNameLower);
	}
	// 异步加载资源,文件名称带后缀,GameResources下的相对路径
	public CustomAsyncOperation loadAssetAsync<T>(string fileName, bool errorIfNull, AssetLoadCallback doneCallback) where T : UObject
	{
		if (!mInited)
		{
			logError("AssetBundleLoader is not inited!");
			doneCallback?.Invoke(null, null, null, fileName);
			return null;
		}
		string fileNameLower = fileName.ToLower();
		if (!mAssetToBundleInfo.TryGetValue(fileNameLower, out AssetInfo asset))
		{
			if (errorIfNull)
			{
				logError("can not find resource : " + fileName + ",请确认文件存在,且带后缀名,且不能使用反斜杠\\," + (fileName.Contains(' ') || fileName.Contains('　') ? "注意此文件名中带有空格" : ""));
			}
			doneCallback?.Invoke(null, null, null, fileName);
			return null;
		}
		return asset.getAssetBundle().loadAssetAsync(fileNameLower, doneCallback, fileName);
	}
	// 请求异步加载资源包
	public void requestLoadAssetBundle(AssetBundleInfo bundleInfo)
	{
		if (!mInited)
		{
			logError("AssetBundleLoader is not inited!");
			return;
		}
		startTrackedCoroutine(loadAssetBundleCoroutine(bundleInfo));
	}
	// AssetBundle进入延迟卸载状态时加入更新列表,该操作发生频率很低,使用Contains避免额外维护HashSet
	public void requestDelayUnloadAssetBundle(AssetBundleInfo bundleInfo)
	{
		if (bundleInfo != null && !mDelayUnloadAssetBundleList.Contains(bundleInfo))
		{
			mDelayUnloadAssetBundleList.Add(bundleInfo);
		}
	}
	public void requestLoadAsset(AssetBundleInfo bundleInfo, string fileNameWithSuffix)
	{
		if (!mInited)
		{
			logError("AssetBundleLoader is not inited!");
			return;
		}
		startTrackedCoroutine(loadAssetCoroutine(bundleInfo, fileNameWithSuffix));
	}
	public void notifyAssetLoaded(UObject asset, AssetBundleInfo bundle)
	{
		// 保存加载出的资源与资源包的信息
		if (asset != null)
		{
			mAssetToAssetBundleInfo.TryAdd(asset, bundle);
		}
	}
	// 下载资源,实际下载的是资源所属的资源包,fileName为带后缀,GameResources下的相对路径
	public void downloadAsset(string fileName, BytesCallback callback)
	{
		if (!mInited)
		{
			logError("AssetBundleLoader is not inited!");
			callback?.Invoke(null);
			return;
		}
		string fileNameLower = fileName.ToLower();
		if (!mAssetToBundleInfo.TryGetValue(fileNameLower, out AssetInfo asset))
		{
			logError("can not find resource : " + fileName + ",请确认文件存在,且带后缀名,且不能使用反斜杠\\," + (fileName.Contains(' ') || fileName.Contains('　') ? "注意此文件名中带有空格" : ""));
			return;
		}
		startTrackedCoroutine(downloadAssetBundleCoroutine(asset.getAssetBundle(), callback));
	}
	//------------------------------------------------------------------------------------------------------------------------------
	// 启动并追踪一个资源协程。
	// mCoroutineList只保存仍在执行中的Coroutine,协程正常完成、yield break或抛异常时都会自动移除。
	protected void startTrackedCoroutine(IEnumerator routine)
	{
		if (routine == null)
		{
			return;
		}

		Coroutine coroutine = null;
		bool finishedBeforeStartReturned = false;
		coroutine = GameEntryBase.startCoroutine(trackCoroutine(routine, () =>
		{
			finishedBeforeStartReturned = true;
			if (coroutine != null)
			{
				mCoroutineList.Remove(coroutine);
			}
		}));

		// StartCoroutine会立即执行到第一个yield。
		// 如果协程在StartCoroutine返回前已经执行完,finally已经执行过,此时不能再把句柄加入集合。
		if (!finishedBeforeStartReturned && coroutine != null)
		{
			mCoroutineList.Add(coroutine);
		}
	}
	// 包装原协程,确保结束时释放追踪引用。
	// 主动驱动原IEnumerator而不是简单yield return routine,
	// 这样原协程本身MoveNext抛异常时也会经过本层finally。
	protected IEnumerator trackCoroutine(IEnumerator routine, Action onFinish)
	{
		try
		{
			while (routine.MoveNext())
			{
				yield return routine.Current;
			}
		}
		finally
		{
			if (routine is IDisposable disposable)
			{
				disposable.Dispose();
			}
			onFinish?.Invoke();
		}
	}

	//------------------------------------------------------------------------------------------------------------------------------
	// 下载资源包的协程
	protected IEnumerator downloadAssetBundleCoroutine(AssetBundleInfo bundleInfo, BytesCallback callback)
	{
		if (mDownloadURL == null)
		{
			logError("资源下载地址未设置,无法动态下载资源文件");
			callback?.Invoke(null);
			yield break;
		}

		// 已经正在下载,则只是加入到回调列表
		if (bundleInfo.getLoadState() == LOAD_STATE.DOWNLOADING)
		{
			CustomAsyncOperation op = new();
			bundleInfo.addDownloadCallback((AssetBundleInfo info, byte[] bytes) =>
			{
				callback?.Invoke(bytes);
				op.setFinish();
			});
			yield return op;
		}
		// 没有正在下载,开始下载
		else
		{
			bundleInfo.setLoadState(LOAD_STATE.DOWNLOADING);
			string bundleFileName = bundleInfo.getBundleFileName();
			string downloadError = null;
			yield return loadFileWithURL(mDownloadURL + bundleFileName, (_, _, bytes, _) =>
			{
				GameFileInfo expected = mAssetVersionSystem.getRemoteFileInfo(bundleFileName);
				string md5 = bytes != null ? generateFileMD5(bytes) : null;
				if (bytes != null && expected != null && (bytes.Length != expected.mFileSize ||
					!string.Equals(md5, expected.mMD5, StringComparison.OrdinalIgnoreCase)))
				{
					logError("下载资源校验失败:" + bundleFileName);
					downloadError = "资源包大小或 MD5 校验失败";
					bytes = null;
				}
				if (bytes != null)
				{
					// 写入到本地,并且更新资源列表
					writeFile(F_PERSISTENT_ASSETS_PATH + bundleFileName, bytes);
					GameFileInfo fileInfo = new()
					{
						mFileName = bundleFileName,
						mFileSize = bytes.Length,
						mMD5 = md5
					};
					mAssetVersionSystem.addPersistentFile(fileInfo);
					// 更新本地的文件列表
					writeFileList(F_PERSISTENT_ASSETS_PATH, mAssetVersionSystem.generatePersistentAssetFileList());
				}
				if (bytes == null && downloadError != null)
				{
					FrameCrossParam.mHotFixStartupError?.Invoke($"{bundleFileName}\n{downloadError}");
				}
				bundleInfo.notifyAssetBundleDownloaded(bytes);
				callback?.Invoke(bytes);
			}, null, error => { downloadError = error; });
		}
	}
	// 加载资源包的协程
	protected IEnumerator loadAssetBundleCoroutine(AssetBundleInfo bundleInfo)
	{
		if (isDevOrEditor())
		{
			log(bundleInfo.getBundleFileName() + " start load bundle");
		}
		while (!bundleInfo.isAllParentLoaded())
		{
			string failedParent = bundleInfo.getFailedParentBundle();
			if (failedParent != null)
			{
				bundleInfo.notifyAssetBundleAsyncLoaded(null, "依赖资源包加载失败: " + failedParent);
				yield break;
			}
			yield return null;
		}
		string bundleFileName = bundleInfo.getBundleFileName();
		string fullPath = availableReadPath(bundleFileName);
		bundleInfo.setLoadState(LOAD_STATE.LOADING);
		AssetBundleCreateRequest createRequest;
		if (fullPath != null && (isWindows() || ((isAndroid() || isIOS()) && !fullPath.Contains("://"))))
		{
			// 普通本地文件直接加载,避免整包读入byte[],APK内路径仍使用原有读取方式。
			createRequest = AssetBundle.LoadFromFileAsync(fullPath);
		}
		else
		{
			byte[] assetBundleBytes = null;
			// 返回空表示本地没有此文件,需要先下载
			if (fullPath == null)
			{
				yield return downloadAssetBundleCoroutine(bundleInfo, (byte[] bytes) => { assetBundleBytes = bytes; });
			}
			else
			{
				yield return openFileAsyncInternal(fullPath, true, (byte[] bytes)=> { assetBundleBytes = bytes; });
			}
			if (assetBundleBytes == null || assetBundleBytes.Length == 0)
			{
				bundleInfo.notifyAssetBundleAsyncLoaded(null, fullPath == null ? "未能下载资源包" : "读取本地资源包失败");
				yield break;
			}
			// Android 动态包已校验并写入缓存，直接从文件加载，避免再次复制整包。
			createRequest = fullPath == null && isAndroid() ?
				AssetBundle.LoadFromFileAsync(F_PERSISTENT_ASSETS_PATH + bundleFileName) : AssetBundle.LoadFromMemoryAsync(assetBundleBytes);
		}
		yield return createRequest;
		AssetBundle assetBundle = createRequest.assetBundle;
		if (isDevOrEditor() && assetBundle != null)
		{
			log(bundleFileName + " load bundle done");
		}
		if (assetBundle == null)
		{
			logError("can not load asset bundle async : " + fullPath);
		}
		// 资源包已加载完成,立即通知,不再额外等待一帧。
		// 通知AssetBundleInfo
		try
		{
			bundleInfo.notifyAssetBundleAsyncLoaded(assetBundle);
		}
		catch (Exception e)
		{
			logException(e);
		}
	}
	// 加载资源包内单个资源的协程
	protected IEnumerator loadAssetCoroutine(AssetBundleInfo bundle, string fileNameWithSuffix)
	{
		// 只有等资源所属的AssetBundle加载完毕以后才能开始加载其中的单个资源
		if (bundle.getLoadState() != LOAD_STATE.LOADED)
		{
			logError("asset bundle is not loaded, can not load asset async!");
			yield break;
		}

		// 异步从资源包中加载资源
		bundle.getAssetInfo(fileNameWithSuffix).setLoadState(LOAD_STATE.LOADING);
		AssetBundleRequest assetRequest = bundle.getAssetBundle().LoadAssetWithSubAssetsAsync(P_GAME_RESOURCES_PATH + fileNameWithSuffix);
		if (assetRequest == null)
		{
			bundle.notifyAssetLoaded(fileNameWithSuffix, null);
			logError("can not load asset async : " + fileNameWithSuffix);
			yield break;
		}
		yield return assetRequest;
		try
		{
			bundle.notifyAssetLoaded(fileNameWithSuffix, assetRequest.allAssets);
		}
		catch (Exception e)
		{
			logException(e);
		}
	}
	protected IEnumerator loadStreamingAssetsConfig(Action callback)
	{
		string filePath = availableReadPath(STREAMING_ASSET_FILE);
		if (filePath.isEmpty())
		{
			if (mDownloadURL.isEmpty())
			{
				finishAssetConfig(null, STREAMING_ASSET_FILE, callback, "本地资源包清单缺失，当前无法下载资源");
				yield break;
			}
			string downloadError = null;
			yield return loadFileWithURL(mDownloadURL + STREAMING_ASSET_FILE, (_, _, bytes, _) =>
			{
				// webgl没法写到本地
				if (bytes != null)
				{
					// 写入到本地,并且更新资源列表
					writeFile(F_PERSISTENT_ASSETS_PATH + STREAMING_ASSET_FILE, bytes);
					GameFileInfo fileInfo = new()
					{
						mFileName = STREAMING_ASSET_FILE,
						mFileSize = bytes.Length,
						mMD5 = generateFileMD5(bytes)
					};
					mAssetVersionSystem.addPersistentFile(fileInfo);
					// 更新本地的文件列表
					writeFileList(F_PERSISTENT_ASSETS_PATH, mAssetVersionSystem.generatePersistentAssetFileList());
				}

				finishAssetConfig(bytes, mDownloadURL + STREAMING_ASSET_FILE, callback, downloadError);
			}, null, error => { downloadError = error; });
		}
		else
		{
			openFileAsync(filePath, true, (byte[] fileBuffer) =>
			{
				finishAssetConfig(fileBuffer, filePath, callback);
			});
		}
	}
	protected void finishAssetConfig(byte[] fileBuffer, string filePath, Action callback, string error = null)
	{
		try
		{
			initAssetConfig(fileBuffer, filePath);
		}
		catch (Exception e)
		{
			logException(e);
			error = e.GetBaseException().Message;
		}
		if (!mInited)
		{
			FrameCrossParam.mHotFixStartupError?.Invoke($"{STREAMING_ASSET_FILE}\n{error ?? "资源包清单读取失败"}");
			return;
		}
		callback?.Invoke();
	}
	protected void initAssetConfig(byte[] fileBuffer, string filePath)
	{
		mInited = false;
		if (fileBuffer == null || fileBuffer.Length == 0)
		{
			logError(STREAMING_ASSET_FILE + "描述文件加载失败,路径:" + filePath);
			return;
		}
		mDelayUnloadAssetBundleList.Clear();
		mAssetBundleInfoList.Clear();
		mAssetToBundleInfo.Clear();
		Span<byte> tempStringBuffer = stackalloc byte[256];
		using var a = new ClassScope<SerializerRead>(out var serializer);
		serializer.init(fileBuffer);
		serializer.read(out int assetBundleCount);
		for (int i = 0; i < assetBundleCount; ++i)
		{
			// AssetBundle名字
			serializer.readString(tempStringBuffer, tempStringBuffer.Length);
			string bundleName = removeSuffix(tempStringBuffer.bytesToString());
			if (!mAssetBundleInfoList.TryGetValue(bundleName, out AssetBundleInfo bundleInfo))
			{
				bundleInfo = mAssetBundleInfoList.add(bundleName, new(bundleName));
			}
			// AssetBundle包含的所有Asset的名字
			serializer.read(out int assetCount);
			for (int k = 0; k < assetCount; ++k)
			{
				serializer.readString(tempStringBuffer, tempStringBuffer.Length);
				string assetName = tempStringBuffer.bytesToString();
				bundleInfo.addAssetName(assetName);
				mAssetToBundleInfo.Add(assetName, bundleInfo.getAssetInfo(assetName));
			}
			// AssetBundle的所有依赖项
			serializer.read(out int depCount);
			for (int j = 0; j < depCount; ++j)
			{
				serializer.readString(tempStringBuffer, tempStringBuffer.Length);
				bundleInfo.addParent(removeSuffix(tempStringBuffer.bytesToString()));
			}
		}
		// 配置清单解析完毕后,为每个AssetBundleInfo查找对应的依赖项
		mAssetBundleInfoList.forValue(item => item.findAllDependence());
		mInited = true;
		log("AssetBundle初始化完成, AssetBundle count : " + mAssetBundleInfoList.Count);
	}
}
