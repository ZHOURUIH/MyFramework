using System.Collections.Generic;
using UnityEngine;
using UObject = UnityEngine.Object;
using static UnityUtility;
using static FrameUtility;
using static FrameBaseHotFix;
using static FrameDefine;
using static FrameBaseUtility;
using static FrameBaseDefine;
using static FileUtility;

// AssetBundle的信息,存储了AssetBundle中相关的所有数据
// 维护父子依赖关系(引用链)、资源列表和加载回调,AssetBundleLoader通过此类管理AB的加载与卸载
public class AssetBundleInfo : ClassObject
{
	protected Dictionary<string, AssetBundleInfo> mChildren = new();		// 依赖自己的AssetBundle列表,即引用了自己的AssetBundle
	protected Dictionary<string, AssetBundleInfo> mParents = new();			// 依赖的AssetBundle列表,即自己引用的AssetBundle,包含所有的直接和间接的依赖项
	protected Dictionary<UObject, AssetInfo> mObjectToAsset = new();		// 通过Object查找AssetInfo的列表
	protected Dictionary<string, AssetInfo> mAssetList = new();				// 资源包中的所有资源,初始化时就会填充此列表
	protected List<AssetBundleCallback> mLoadCallbackList = new();			// 资源包加载完毕后的回调列表
	protected List<AssetBundleBytesCallback> mDownloadCallbackList = new(); // 资源包下载完毕后的回调列表
	protected HashSet<AssetInfo> mLoadAsyncList = new();					// AssetBundle还未加载完时请求的异步加载的资源列表
	protected AssetBundle mAssetBundle;										// 资源包内存镜像
	protected LOAD_STATE mLoadState = LOAD_STATE.NONE;						// 资源包加载状态
	protected string mBundleFileName;										// 资源所在的AssetBundle名,相对于StreamingAsset,含后缀
	protected string mBundleName;											// 资源所在的AssetBundle名,相对于StreamingAsset,不含后缀
	protected float mWillUnloadTime = -1.0f;								// 引用计数变为0时的计时,小于0表示还有引用,不会被卸载,大于等于0表示计数为0,即将在一定时间后卸载
	protected const float UNLOAD_DELAY_TIME = 5.0f;							// 没有引用时延迟5秒卸载
	public AssetBundleInfo(string bundleName)
	{
		mBundleName = bundleName;
		mBundleFileName = mBundleName + ASSET_BUNDLE_SUFFIX;
	}
	public override void resetProperty()
	{
		base.resetProperty();
		mChildren.Clear();
		mParents.Clear();
		mObjectToAsset.Clear();
		mAssetList.Clear();
		mLoadCallbackList.Clear();
		mDownloadCallbackList.Clear();
		mLoadAsyncList.Clear();
		mAssetBundle = null;
		mLoadState = LOAD_STATE.NONE;
		// mBundleName,mBundleFileName不重置
		// mBundleFileName = null;
		// mBundleName = null;
		mWillUnloadTime = -1.0f;
	}
	// 返回true表示仍然需要继续更新,false表示已经不再等待延迟卸载
	public bool update(float elapsedTime)
	{
		if (mWillUnloadTime < 0.0f)
		{
			return false;
		}
		if (!tickTimerOnce(ref mWillUnloadTime, elapsedTime))
		{
			return true;
		}
		// 计时结束后需要再次确认是否仍然满足卸载条件
		if (canUnload())
		{
			unload();
		}
		return false;
	}
	// 卸载整个资源包
	public void unload()
	{
		// 无论是否真正执行卸载,都结束当前延迟卸载计时
		mWillUnloadTime = -1.0f;
		if (mResourceManager.isDontUnloadAssetBundle(mBundleFileName))
		{
			return;
		}
		if (mAssetBundle != null)
		{
			// 为true表示会卸载掉LoadAsset加载的资源,并不影响该资源实例化的物体
			// 只支持参数为true,如果是false,则是只卸载AssetBundle镜像,但是加载资源包中时会需要使用内存镜像
			// 其他资源包中的资源引用到此资源时,也会自动从此AssetBundle内存镜像中加载需要的资源
			// 所以卸载镜像,将会造成这些自动加载失败,仅在当前资源包内已经没有任何资源在使用了,并且
			// 其他资源包中的资源实例没有对当前资源包进行引用时才会卸载
			mAssetBundle.Unload(true);
			mAssetBundle = null;
		}
		mObjectToAsset.Clear();
		mAssetList.forValue(item => item.clear());
		mLoadState = LOAD_STATE.NONE;
		// 通知依赖项,自己被卸载了
		mParents.forValue(item => item?.notifyChildUnload());
	}
	// 卸载包中单个资源
	public bool unloadAsset(UObject obj)
	{
		if (!mObjectToAsset.Remove(obj, out AssetInfo info))
		{
			logError("object doesn't exist! name:" + obj.name + ", can not unload!");
			return false;
		}
		// 预设类型不真正进行卸载,否则在AssetBundle内存镜像重新加载之前,无法再次从AssetBundle加载此资源
		if (obj is GameObject || obj is Component)
		{
			// UObject.DestroyImmediate(obj, true);
		}
		// 其他独立资源可以使用此方式卸载,使用Resources.UnloadAsset及时卸载资源
		// 可以减少Resources.UnloadUnusedAssets的耗时
		else
		{
			Resources.UnloadAsset(obj);
		}
		info.clear();
		if (canUnload())
		{
			startUnloadTimer();
		}
		return true;
	}
	public Dictionary<string, AssetBundleInfo> getParents()		{ return mParents; }
	public Dictionary<string, AssetBundleInfo> getChildren()	{ return mChildren; }
	public Dictionary<string, AssetInfo> getAssetList()			{ return mAssetList; }
	public string getBundleName()								{ return mBundleName; }
	public string getBundleFileName()							{ return mBundleFileName; }
	public LOAD_STATE getLoadState()							{ return mLoadState; }
	public AssetBundle getAssetBundle()							{ return mAssetBundle; }
	public void setLoadState(LOAD_STATE state)					{ mLoadState = state; }
	public void addAssetName(string fileNameWithSuffix)
	{
		if (mAssetList.ContainsKey(fileNameWithSuffix))
		{
			logError("there is asset in asset bundle, asset : " + fileNameWithSuffix + ", asset bundle : " + mBundleFileName);
			return;
		}
		AssetInfo info = mAssetList.add(fileNameWithSuffix, new());
		info.setAssetBundleInfo(this);
		info.setAssetName(fileNameWithSuffix);
	}
	public AssetInfo getAssetInfo(string fileNameWithSuffix) { return mAssetList.get(fileNameWithSuffix); }
	// 添加依赖项
	public void addParent(string dep)
	{
		mParents.TryAdd(dep, null);
	}
	// 通知有其他的AssetBundle依赖了自己
	public void addChild(AssetBundleInfo other)
	{
		mChildren.TryAdd(other.mBundleName, other);
	}
	// 有一个引用了自己的AssetBundle被卸载了,尝试检查当前AssetBundle是否可以被卸载
	public void notifyChildUnload()
	{
		if (canUnload())
		{
			startUnloadTimer();
		}
	}
	// 查找所有依赖项
	public void findAllDependence()
	{
		using var a = new ListScope<string>(out var tempList);
		foreach (string depName in tempList.setRangeKeys(mParents))
		{
			AssetBundleInfo info = mResourceManager.getAssetBundleInfo(depName);
			// 找到自己的父节点
			mParents.set(depName, info);
			// 并且通知父节点添加自己为子节点
			info.addChild(this);
		}
	}
	// 所有依赖项是否都已经加载完成
	public bool isAllParentLoaded()
	{
		foreach (var item in mParents)
		{
			if (item.Value != null && item.Value.mLoadState != LOAD_STATE.LOADED)
			{
				return false;
			}
		}
		return true;
	}
	internal string getFailedParentBundle()
	{
		foreach (var item in mParents)
		{
			if (item.Value != null && item.Value.mLoadState == LOAD_STATE.NONE)
			{
				return item.Value.getBundleFileName();
			}
		}
		return null;
	}
	// 同步加载资源包
	public void loadAssetBundle()
	{
		if (mAssetBundle != null)
		{
			return;
		}
		if (mLoadState != LOAD_STATE.NONE)
		{
			logError("资源包正在异步加载,无法开始同步加载." + mBundleFileName);
			return;
		}
		// 先确保所有依赖项已经加载
		foreach (var item in mParents)
		{
			item.Value?.loadAssetBundle();
		}
		if (!isAllParentLoaded())
		{
			return;
		}
#if UNITY_WEBGL
		if (isWebGL())
		{
			if (isWeiXin() || isByteDance() || isOppo() || isVivo())
			{
				byte[] bytes = openFileSync(availableReadPath(mBundleFileName), true);
				mAssetBundle = bytes != null ? AssetBundle.LoadFromMemory(bytes) : null;
			}
			else
			{
				string path = availableReadPath(mBundleFileName);
				if (path != null && path.startWith(F_PERSISTENT_ASSETS_PATH))
				{
					mAssetBundle = AssetBundle.LoadFromFile(path);
				}
				else
				{
					logError("普通WebGL仅支持同步加载持久目录中的AssetBundle:" + mBundleFileName);
				}
			}
		}
		else
#endif
		{
			string path = availableReadPath(mBundleFileName);
			mAssetBundle = !path.isEmpty() ? AssetBundle.LoadFromFile(path) : null;
		}
		if (mAssetBundle == null)
		{
			logError("can not load asset bundle : " + mBundleFileName);
			FrameCrossParam.mHotFixStartupError?.Invoke("无法加载资源包: " + mBundleFileName);
			return;
		}
		mLoadState = LOAD_STATE.LOADED;
		mWillUnloadTime = -1.0f;
	}
	// 异步加载所有依赖项,确认依赖项即将加载或者已加载
	public void loadParentAsync()
	{
		foreach (var item in mParents)
		{
			item.Value?.loadAssetBundleAsync(null);
		}
	}
	public void checkAssetBundleDependenceLoaded()
	{
		// 先确保所有依赖项已经加载
		mParents.forValue(item => item?.checkAssetBundleDependenceLoaded());
		if (mLoadState == LOAD_STATE.NONE)
		{
			loadAssetBundle();
		}
	}
	// 异步加载资源包
	public void loadAssetBundleAsync(AssetBundleCallback callback)
	{
		mWillUnloadTime = -1.0f;
		// 加载完毕,直接调用回调
		if (mLoadState == LOAD_STATE.LOADED)
		{
			callback?.Invoke(this);
			return;
		}
		// 还未加载完成时,则加入等待列表
		mLoadCallbackList.addNotNull(callback);
		// 如果还未开始加载,则加载资源包
		if (mLoadState == LOAD_STATE.NONE)
		{
			// 先确保所有依赖项已经加载
			loadParentAsync();
			mLoadState = LOAD_STATE.WAIT_FOR_LOAD;
			// 通知AssetBundleLoader请求异步加载AssetBundle,只在真正开始异步加载时才标记为正在加载状态,此处只是加入等待列表
			mResourceManager.requestLoadAssetBundle(this);
		}
	}
	// 同步加载资源
	public T loadAsset<T>(string fileNameWithSuffix) where T : UObject
	{
		mWillUnloadTime = -1.0f;
		// 如果AssetBundle还没有加载,则先加载AssetBundle
		if (mLoadState != LOAD_STATE.LOADED)
		{
			loadAssetBundle();
		}
		if (mLoadState != LOAD_STATE.LOADED)
		{
			return null;
		}
		AssetInfo info = mAssetList.get(fileNameWithSuffix);
		T asset = info?.loadAsset<T>();
		if (asset != null)
		{
			mObjectToAsset.TryAdd(asset, info);
			mResourceManager.notifyAssetLoaded(asset, this);
		}
		return asset;
	}
	// 同步加载资源的子集
	public UObject[] loadSubAssets(string fileNameWithSuffix, out UObject mainAsset)
	{
		mWillUnloadTime = -1.0f;
		// 如果AssetBundle还没有加载,则先加载AssetBundle
		if (mLoadState != LOAD_STATE.LOADED)
		{
			loadAssetBundle();
		}
		if (mLoadState != LOAD_STATE.LOADED)
		{
			mainAsset = null;
			return null;
		}
		AssetInfo info = mAssetList.get(fileNameWithSuffix);
		UObject[] objs = info?.loadAsset();
		UObject asset = objs.get(0);
		mainAsset = asset;
		if (asset != null)
		{
			mObjectToAsset.TryAdd(asset, info);
			mResourceManager.notifyAssetLoaded(asset, this);
		}
		return objs;
	}
	// 同步加载所有子集
	public void loadAllSubAssets()
	{
		foreach (var item in mAssetList)
		{
			AssetInfo assetInfo = item.Value;
			// 确认是否正常加载完成,如果当前资源包已经卸载,则无法完成加载资源
			if (mLoadState != LOAD_STATE.NONE)
			{
				assetInfo.loadAsset();
				UObject asset = assetInfo.getAsset();
				if (asset != null)
				{
					mObjectToAsset.TryAdd(asset, assetInfo);
					mResourceManager.notifyAssetLoaded(asset, this);
				}
			}
			assetInfo.callbackAll();
		}
	}
	// 异步加载资源
	public CustomAsyncOperation loadAssetAsync(string fileNameWithSuffix, AssetLoadCallback callback, string loadPath)
	{
		mWillUnloadTime = -1.0f;
		CustomAsyncOperation op = new();
		AssetInfo info = mAssetList.get(fileNameWithSuffix);
		info.addCallback((UObject asset, UObject[] assets, byte[] bytes, string loadPath) =>
		{
			callback?.Invoke(asset, assets, bytes, loadPath);
			op.setFinish();
		}, loadPath);

		// 如果资源包已经加载,则可以直接异步加载资源
		if (mLoadState == LOAD_STATE.LOADED)
		{
			info.loadAssetAsync();
		}
		// 如果当前资源包还未加载完毕,则需要等待资源包加载完以后才能加载资源
		else
		{
			// AssetBundle未加载完成时,记录下需要异步加载的资源名,等待AssetBundle加载完毕后再加载Asset
			mLoadAsyncList.Add(info);
			// 还没有开始加载则开始加载AssetBundle
			if (mLoadState == LOAD_STATE.NONE)
			{
				loadAssetBundleAsync(null);
			}
		}
		return op;
	}
	// 资源异步加载完成
	public void notifyAssetLoaded(string fileNameWithSuffix, UObject[] assets)
	{
		AssetInfo assetInfo = mAssetList.get(fileNameWithSuffix);
		// 确认是否正常加载完成,如果当前资源包已经卸载,则无法完成加载资源
		if (mLoadState != LOAD_STATE.NONE)
		{
			assetInfo.setSubAssets(assets);
			UObject asset = assetInfo.getAsset();
			if (asset != null)
			{
				mObjectToAsset.TryAdd(asset, assetInfo);
				mResourceManager.notifyAssetLoaded(asset, this);
			}
		}
		assetInfo.callbackAll();
	}
	// 资源包异步加载完成
	public void notifyAssetBundleAsyncLoaded(AssetBundle assetBundle, string error = null)
	{
		using var a = new ListScope<AssetBundleCallback>(out var callbacks);
		mLoadCallbackList.moveTo(callbacks);
		mAssetBundle = assetBundle;
		if (assetBundle == null)
		{
			mLoadState = LOAD_STATE.NONE;
			FrameCrossParam.mHotFixStartupError?.Invoke($"{mBundleFileName}\n{error ?? "无法加载资源包"}");
			using var failedAssets = new ListScope<AssetInfo>(out var assets);
			assets.AddRange(mLoadAsyncList);
			mLoadAsyncList.Clear();
			foreach (AssetInfo item in assets)
			{
				item.setLoadState(LOAD_STATE.NONE);
				item.callbackAll();
			}
		}
		else if (mLoadState != LOAD_STATE.NONE)
		{
			mLoadState = LOAD_STATE.LOADED;
			// 异步加载请求的资源
			foreach (AssetInfo item in mLoadAsyncList)
			{
				mAssetList.get(item.getAssetName()).loadAssetAsync();
			}
			mLoadAsyncList.Clear();
		}
		// 加载状态为已卸载,表示在异步加载过程中,资源包被卸载掉了
		else
		{
			logWarning("资源包异步加载完成,但是异步加载过程中被卸载");
			unload();
		}
		AssetBundleInfo result = assetBundle != null && mLoadState == LOAD_STATE.LOADED ? this : null;
		foreach (AssetBundleCallback callback in callbacks)
		{
			callback(result);
		}
	}
	public void addDownloadCallback(AssetBundleBytesCallback callback)
	{
		mDownloadCallbackList.addNotNull(callback);
	}
	public void notifyAssetBundleDownloaded(byte[] bytes)
	{
		using var a = new ListScope<AssetBundleBytesCallback>(out var callbacks);
		foreach (AssetBundleBytesCallback callback in mDownloadCallbackList.moveTo(callbacks))
		{
			callback(this, bytes);
		}
	}
	//------------------------------------------------------------------------------------------------------------------------------
	// 开始延迟卸载计时,只在第一次进入等待状态时通知AssetBundleLoader加入更新列表
	protected void startUnloadTimer()
	{
		if (mWillUnloadTime >= 0.0f)
		{
			return;
		}
		mWillUnloadTime = UNLOAD_DELAY_TIME;
		mResourceManager.requestDelayUnloadAssetBundle(this);
	}
	// 尝试卸载AssetBundle,卸载需要满足两个条件
	// 当前AssetBundle内的所有资源已经没有正在使用
	// 已经没有其他的正在使用的AssetBundle引用了自己
	protected bool canUnload()
	{
		if (mLoadState != LOAD_STATE.LOADED)
		{
			return false;
		}
		// 如果资源包的资源已经没有在使用中,则卸载当前资源包
		foreach (var item in mAssetList)
		{
			if (item.Value.getLoadState() != LOAD_STATE.NONE)
			{
				return false;
			}
		}
		// 如果已经没有资源被引用了,则卸载AssetBundle
		// 当前已经没有正在使用的AssetBundle引用了自己时才可以卸载
		foreach (var item in mChildren)
		{
			if (item.Value.getLoadState() != LOAD_STATE.NONE)
			{
				return false;
			}
		}
		return true;
	}
}