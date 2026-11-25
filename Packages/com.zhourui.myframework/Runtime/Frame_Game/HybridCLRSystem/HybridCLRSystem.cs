using System;
using System.Collections;
using System.Reflection;
using System.Collections.Generic;
#if USE_HYBRID_CLR
using HybridCLR;
#endif
using static FileUtility;
using static FrameBaseDefine;
using static StringUtility;
using static UnityUtility;
using static FrameBaseUtility;
using static FrameBase;

// HybridCLR系统,用于启动HybridCLR热更
public class HybridCLRSystem
{
	protected static bool mHotFixLaunching;
	protected static bool mHotFixLaunched;
	protected static string mLastLaunchError;                           // 最近一次热更启动失败的原因
	protected static Assembly mLoadedHotFixAssembly;                     // 重试启动时复用已加载的热更程序集
#if USE_HYBRID_CLR
	protected static HashSet<string> mLoadedAOTMetadata = new();         // 已成功补充元数据的文件
#endif
	public static string getLastLaunchError() { return mLastLaunchError; }
	// 项目可在解密后解码压缩传输格式；未设置时使用原始 DLL。
	public static Func<byte[], byte[]> mDecodeHotFixAssembly;
	public static void launchHotFix(Action errorCallback = null)
	{
		if (mHotFixLaunched)
		{
			logErrorBase("已经启动了热更逻辑,无法再次启动");
			return;
		}
		if (mHotFixLaunching)
		{
			logErrorBase("热更逻辑正在启动中,无法重复启动");
			return;
		}
		// 上次启动可能在资源初始化中途失败,重试前先回收未完成的框架。
		mLastLaunchError = null;
		FrameCrossParam.mHotFixStartupFailed = false;
		mHotFixLaunching = true;
		FrameCrossParam.mHotFixStartupError = detail => { notifyLaunchFailed(errorCallback, detail); };
		try
		{
			GameEntryBase entry = GameEntryBase.getInstance();
			entry.getFrameworkHotFix()?.destroy();
			entry.setFrameworkHotFix(null);
		}
		catch (Exception e)
		{
			logExceptionBase(e);
			notifyLaunchFailed(errorCallback, $"清理上一次启动状态失败: {e.GetBaseException().Message}");
			return;
		}

		// 启动之前需要确认拷贝一下混淆密钥
		preLaunch(() =>
		{
			try
			{
				// 存储所有需要跨域的参数
				backupFrameParam();
				// 启动热更系统
				if (isEditor() || !isUseHybridCLR())
				{
					launchEditor(errorCallback);
				}
				else
				{
					launchRuntime(errorCallback);
				}
			}
			catch (Exception e)
			{
				logExceptionBase(e);
				notifyLaunchFailed(errorCallback, e.GetBaseException().Message);
			}
		}, errorCallback);
	}
	//------------------------------------------------------------------------------------------------------------------------------
	protected static void preLaunch(Action callback, Action errorCallback)
	{
#if !USE_OBFUZ
		callback?.Invoke();
		return;
#else
		if (isEditor())
		{
			callback?.Invoke();
			return;
		}
		if (!isEnableHotFix())
		{
			copyFileAsync(F_ASSET_BUNDLE_PATH + DYNAMIC_SECRET_FILE, F_PERSISTENT_ASSETS_PATH + DYNAMIC_SECRET_FILE, callback);
			return;
		}
		// 更新流程可能已提交新版本号,不能用版本相同判断缓存密钥仍与程序集匹配。
		// 密钥与DLL使用相同的资源选择策略,并校验实际文件内容。
		string sourcePath = availableReadPath(DYNAMIC_SECRET_FILE);
		string persistentPath = F_PERSISTENT_ASSETS_PATH + DYNAMIC_SECRET_FILE;
		GameFileInfo sourceInfo = sourcePath == persistentPath ?
			mAssetVersionSystem.getPersistentAssetsFile().get(DYNAMIC_SECRET_FILE) :
			mAssetVersionSystem.getStreamingAssetsFile().get(DYNAMIC_SECRET_FILE);
		if (sourcePath.isEmpty() || sourceInfo == null)
		{
			notifyLaunchFailed(errorCallback, "找不到当前资源版本的混淆密钥:" + DYNAMIC_SECRET_FILE);
			return;
		}
		byte[] persistentBytes = openFileSync(persistentPath, false);
		if (persistentBytes != null && 
			persistentBytes.LongLength == sourceInfo.mFileSize &&
			generateFileMD5(persistentBytes) == sourceInfo.mMD5)
		{
			logBase("热更启动:混淆密钥校验通过");
			callback?.Invoke();
			return;
		}
		if (sourcePath == persistentPath)
		{
			notifyLaunchFailed(errorCallback, "当前资源版本的缓存混淆密钥校验失败:" + DYNAMIC_SECRET_FILE);
			return;
		}
		copyFileAsync(sourcePath, persistentPath, () =>
		{
			try
			{
				// copyFileAsync没有返回拷贝结果,所以回调后必须重新读取目标文件确认拷贝确实成功.
				byte[] copiedBytes = openFileSync(F_PERSISTENT_ASSETS_PATH + DYNAMIC_SECRET_FILE, false);
				if (copiedBytes == null || 
					copiedBytes.LongLength != sourceInfo.mFileSize ||
					!string.Equals(generateFileMD5(copiedBytes), sourceInfo.mMD5, StringComparison.OrdinalIgnoreCase))
				{
					notifyLaunchFailed(errorCallback, "混淆密钥文件拷贝后校验失败:" + DYNAMIC_SECRET_FILE);
					return;
				}

				var persistAssetsFiles = mAssetVersionSystem.getPersistentAssetsFile();
				GameFileInfo persistInfo = persistAssetsFiles.get(DYNAMIC_SECRET_FILE);
				if (persistInfo == null)
				{
					persistInfo = new();
					persistAssetsFiles.add(DYNAMIC_SECRET_FILE, persistInfo);
				}
				persistInfo.mFileName = sourceInfo.mFileName;
				persistInfo.mFileSize = sourceInfo.mFileSize;
				persistInfo.mMD5 = sourceInfo.mMD5;
				// 拷贝完并校验通过以后才更新FileList
				if (!writeFileList(F_PERSISTENT_ASSETS_PATH, mAssetVersionSystem.generatePersistentAssetFileList()))
				{
					notifyLaunchFailed(errorCallback, "混淆密钥文件列表写入失败");
					return;
				}
				logBase("热更启动:混淆密钥同步并校验完成");
				callback?.Invoke();
			}
			catch (Exception e)
			{
				logExceptionBase(e);
				notifyLaunchFailed(errorCallback, e.GetBaseException().Message);
			}
		});
#endif
	}
	protected static void backupFrameParam()
	{
		FrameCrossParam.mLocalizationName = ResLocalizationText.mCurLanguage;
		FrameCrossParam.mDownloadURL = mResourceManager.getDownloadURL();
		FrameCrossParam.mStreamingAssetsVersion = mAssetVersionSystem.getStreamingAssetsVersion();
		FrameCrossParam.mPersistentDataVersion = mAssetVersionSystem.getPersistentDataVersion();
		FrameCrossParam.mRemoteVersion = mAssetVersionSystem.getRemoteVersion();
		FrameCrossParam.mStreamingAssetsFileList.setRange(mAssetVersionSystem.getStreamingAssetsFile());
		FrameCrossParam.mPersistentAssetsFileList.setRange(mAssetVersionSystem.getPersistentAssetsFile());
		FrameCrossParam.mRemoteAssetsFileList.setRange(mAssetVersionSystem.getRemoteAssetsFile());
		FrameCrossParam.mTotalDownloadedFiles.setRange(mAssetVersionSystem.getTotalDownloadedFiles());
		FrameCrossParam.mTotalDownloadByteCount = mAssetVersionSystem.getTotalDownloadedByteCount();
		FrameCrossParam.mAssetReadPath = mAssetVersionSystem.getAssetReadPath();
	}
	// 执行AOT补充元数据
	protected static void loadMetaDataForAOT(Action callback, Action errorCallback)
	{
#if USE_HYBRID_CLR
		Dictionary<string, byte[]> files = new();
		List<string> fileNames = new();
		foreach (string name in AOTGenericReferences.PatchedAOTAssemblyList)
		{
			string fileName = name + ".bytes";
			if (!mLoadedAOTMetadata.Contains(fileName))
			{
				fileNames.Add(fileName);
			}
		}
		loadRuntimeFiles(fileNames, files, () =>
		{
			try
			{
				foreach (string fileName in fileNames)
				{
					LoadImageErrorCode err = RuntimeApi.LoadMetadataForAOTAssembly(files.get(fileName), HomologousImageMode.SuperSet);
					if (err != LoadImageErrorCode.OK)
					{
						notifyLaunchFailed(errorCallback, $"AOT 元数据加载失败: {fileName} ({err})");
						return;
					}
					mLoadedAOTMetadata.Add(fileName);
				}
				callback?.Invoke();
			}
			catch (Exception e)
			{
				logExceptionBase(e);
				notifyLaunchFailed(errorCallback, e.GetBaseException().Message);
			}
		}, errorCallback);
#else
		callback?.Invoke();
#endif
	}
	protected static void launchRuntime(Action errorCallback)
	{
		if (mLoadedHotFixAssembly != null)
		{
			launchInternal(mLoadedHotFixAssembly, errorCallback);
			return;
		}
		loadMetaDataForAOT(() =>
		{
			Dictionary<string, byte[]> files = new();
			List<string> fileNames = new();
			foreach (string name in FrameSettings.getHotFixList())
			{
				fileNames.Add(name + ".dll.bytes");
			}
			loadRuntimeFiles(fileNames, files, () =>
			{
				string fileName = null;
				try
				{
					Assembly hotfix = null;
					foreach (var item in files)
					{
						fileName = item.Key;
						byte[] assemblyBytes = decryptAES(item.Value, FrameSettings.getAESKey(), FrameSettings.getAESIV());
						Assembly assembly = Assembly.Load(mDecodeHotFixAssembly != null ? mDecodeHotFixAssembly(assemblyBytes) : assemblyBytes);
						if (item.Key == "HotFix.dll.bytes")
						{
							hotfix = assembly;
						}
					}
					mLoadedHotFixAssembly = hotfix;
					launchInternal(hotfix, errorCallback);
				}
				catch (Exception e)
				{
					logExceptionBase(e);
					notifyLaunchFailed(errorCallback, $"{fileName}: {e.GetBaseException().Message}");
				}
			}, errorCallback);
		}, errorCallback);
	}
	protected static void loadRuntimeFiles(List<string> fileNames, Dictionary<string, byte[]> files, Action callback, Action errorCallback)
	{
		if (isWebGL() && !isEditor() && !isByteDance() && !isWeiXin() && !isOppo() && !isVivo())
		{
			GameEntryBase.startCoroutine(loadRuntimeFilesWebGL(fileNames, files, callback, errorCallback));
			return;
		}
		try
		{
			foreach (string name in fileNames)
			{
				byte[] bytes = openFileSync(availableReadPath(name), true);
				if (bytes == null)
				{
					notifyLaunchFailed(errorCallback, "读取热更文件失败:" + name);
					return;
				}
				files.add(name, bytes);
			}
			callback?.Invoke();
		}
		catch (Exception e)
		{
			logExceptionBase(e);
			notifyLaunchFailed(errorCallback, e.GetBaseException().Message);
		}
	}
	protected static IEnumerator loadRuntimeFilesWebGL(List<string> fileNames, Dictionary<string, byte[]> files, Action callback, Action errorCallback)
	{
		foreach (string name in fileNames)
		{
			byte[] bytes = null;
			yield return openFileAsyncInternal(availableReadPath(name), true, (byte[] data) => { bytes = data; });
			if (bytes == null)
			{
				notifyLaunchFailed(errorCallback, "读取热更文件失败:" + name);
				yield break;
			}
			files.add(name, bytes);
		}
		callback?.Invoke();
	}
	protected static void launchEditor(Action errorCallback)
	{
		try
		{
			Assembly hotFixAssembly = null;
			foreach (Assembly item in AppDomain.CurrentDomain.GetAssemblies())
			{
				if (item.GetName().Name == "HotFix")
				{
					hotFixAssembly = item;
					break;
				}
			}
			if (hotFixAssembly == null)
			{
				notifyLaunchFailed(errorCallback, "编辑器中找不到HotFix程序集");
				return;
			}
			launchInternal(hotFixAssembly, errorCallback);
		}
		catch (Exception e)
		{
			logExceptionBase(e);
			notifyLaunchFailed(errorCallback, e.GetBaseException().Message);
		}
	}
	protected static void launchInternal(Assembly hotFixAssembly, Action errorCallback)
	{
		if (hotFixAssembly == null)
		{
			notifyLaunchFailed(errorCallback, "加载热更程序集失败: HotFix");
			return;
		}
		Type type = hotFixAssembly.GetType("GameHotFix");
		if (type == null)
		{
			notifyLaunchFailed(errorCallback, "在热更程序集中找不到GameHotFix类");
			return;
		}
		if (type.BaseType?.Name != "GameHotFixBase`1")
		{
			notifyLaunchFailed(errorCallback, "GameHotFix类需要继承自GameHotFixBase");
			return;
		}
		Action preStartCallback = () =>
		{
			try
			{
				// 由于createHotFixInstance是在基类中的,而查找静态函数是不会自动去基类中查找的,所以这里需要手动去基类中查找
				MethodInfo methodCreate = type.BaseType.GetMethod("createHotFixInstance");
				if (methodCreate == null)
				{
					notifyLaunchFailed(errorCallback, "在GameHotFix类中找不到静态函数createHotFixInstance");
					return;
				}
				// 查找start函数,会自动从基类中查找
				MethodInfo methodStart = type.GetMethod("start");
				if (methodStart == null)
				{
					notifyLaunchFailed(errorCallback, "在GameHotFix类中找不到函数start");
					return;
				}
				// 执行热更的启动函数
				Action callback = () =>
				{
					if (!mHotFixLaunching)
					{
						return;
					}
					logBase("热更初始化完毕");
					// 到这里才表示热更真正启动成功
					mHotFixLaunching = false;
					mHotFixLaunched = true;
					FrameCrossParam.mHotFixStartupError = null;
					// 热更初始化完毕后将非热更层加载的所有资源都清除,这样避免中间的黑屏
					GameEntryBase.getInstance().getFrameworkAOT().destroy();
					GameEntryBase.getInstance().setFrameworkAOT(null);
				};
				// 使用createHotFixInstance创建一个HotFix的实例,然后调用此实例的start函数
				object hotFixInstance = methodCreate.Invoke(null, null);
				if (hotFixInstance == null)
				{
					notifyLaunchFailed(errorCallback, "createHotFixInstance创建热更实例失败");
					return;
				}
				methodStart.Invoke(hotFixInstance, new object[1] { callback });
			}
			catch (Exception e)
			{
				logExceptionBase(e);
				notifyLaunchFailed(errorCallback, e.GetBaseException().Message);
			}
		};
		try
		{
			MethodInfo methodPreStart = getMethodRecursive(type, "preStart", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
			if (methodPreStart == null)
			{
				notifyLaunchFailed(errorCallback, "在GameHotFix类或者父类中找不到静态函数preStart");
				return;
			}
			methodPreStart.Invoke(null, new object[1] { preStartCallback });
		}
		catch (Exception e)
		{
			logExceptionBase(e);
			notifyLaunchFailed(errorCallback, e.GetBaseException().Message);
		}
	}
	protected static void notifyLaunchFailed(Action errorCallback, string detail)
	{
		// 同一轮启动可能存在多个后续回调,失败以后只允许通知一次
		if (!mHotFixLaunching)
		{
			return;
		}
		mHotFixLaunching = false;
		mHotFixLaunched = false;
		mLastLaunchError = detail;
		FrameCrossParam.mHotFixStartupFailed = true;
		FrameCrossParam.mHotFixStartupError = null;
		logErrorBase("热更启动失败:" + detail);
		errorCallback?.Invoke();
	}
}
