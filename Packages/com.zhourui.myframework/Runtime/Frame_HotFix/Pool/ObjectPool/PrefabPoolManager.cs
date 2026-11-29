using System;
using UnityEngine;
using System.Collections.Generic;
using UObject = UnityEngine.Object;
using static UnityUtility;
using static FrameUtility;
using static FrameBaseHotFix;
using static FrameBaseUtility;

// 从prefab实例化的物体对象池
public class PrefabPoolManager : FrameSystem
{
	protected Dictionary<GameObject, GameObjectInfo> mInstanceList = new(); // 根据实例化的物体查找的列表
	protected SafeDictionary<string, PrefabPool> mPrefabPoolList = new();   // 已实例化对象的实例池列表
	protected HashSet<string> mDontUnloadPrefab = new();                    // 即使已经没有实例化对象了,也不会卸载的prefab
	protected Queue<(PrefabPool pool, long assignID)> mAsyncCreateQueue = new();
	protected HashSet<PrefabPool> mAsyncCreateSet = new();
	protected GameObject mAsyncInstantiateRoot; // 批量创建后尚未交付的实例暂存于隐藏节点
	protected int mAsyncCreateFrame = -1;
	protected int mAsyncCreateStepCount;
	protected double mAsyncCreateTime;
	protected bool mProcessingAsyncCreate;
	protected const int MAX_ASYNC_CREATE_STEPS = 16;
	protected const double ASYNC_CREATE_TIME_BUDGET = 0.002;
#if UNITY_6000_0_OR_NEWER
	protected float mOriginalIntegrationTime;
	protected float mIntegrationTime;
	protected const float ASYNC_INTEGRATION_TIME_MS = 1.0f;
#endif
	protected float mTimerInterval = 3.0f;                                  // 扫描间隔,默认3秒
	protected float mDestroyTimer;                                          // 扫描是否有需要卸载的资源的计时器
	public PrefabPoolManager()
	{
		mCreateObject = true;
	}
	public override void init()
	{
		base.init();
#if UNITY_6000_0_OR_NEWER
		// Unity的场景集成另有预算,框架回调预算无法约束这部分耗时。
		mOriginalIntegrationTime = AsyncInstantiateOperation.GetIntegrationTimeMS();
		mIntegrationTime = Math.Min(mOriginalIntegrationTime, ASYNC_INTEGRATION_TIME_MS);
		AsyncInstantiateOperation.SetIntegrationTimeMS(mIntegrationTime);
#endif
		if (isEditor())
		{
			mObject.AddComponent<ObjectPoolDebug>();
		}
		mResourceManager.addUnloadPathCallback((string path) =>
		{
			// 找到此路径中所有的Prefab,将PrefabPool销毁
			foreach (var item in mPrefabPoolList)
			{
				if (mPrefabPoolList.removeIf(item.Key, item.Key.startWith(path)))
				{
					// 需要将实例化列表中的属于此对象池的所有对象也一起销毁
					PrefabPool pool = item.Value;
					pool.getInuseList().For(obj => mInstanceList.Remove(obj.getObject()));
					pool.getUnuseList().For(obj => mInstanceList.Remove(obj.getObject()));
					UN_CLASS(ref pool);
				}
			}
		});
		mResourceManager.addUnloadObjectCallback((UObject obj) =>
		{
			// 找到对应的PrefabPool将其销毁
			if (obj is GameObject && mPrefabPoolList.getMainList().find((key, value) => value.getPrefab() == obj, out var item))
			{
				PrefabPool pool = item.Value;
				pool.getInuseList().For(instance => mInstanceList.Remove(instance.getObject()));
				pool.getUnuseList().For(instance => mInstanceList.Remove(instance.getObject()));
				mPrefabPoolList.remove(item.Key);
				UN_CLASS(ref pool);
			}
		});
	}
	public override void destroy()
	{
		mHasDestroy = true;
		mAsyncCreateQueue.Clear();
		mAsyncCreateSet.Clear();
		mInstanceList.Clear();
		UN_CLASS_LIST(mPrefabPoolList.getMainList());
		mPrefabPoolList.clear();
		base.destroy();
		mAsyncInstantiateRoot = null;
#if UNITY_6000_0_OR_NEWER
		if (AsyncInstantiateOperation.GetIntegrationTimeMS() == mIntegrationTime)
		{
			AsyncInstantiateOperation.SetIntegrationTimeMS(mOriginalIntegrationTime);
		}
#endif
	}
	public override void update(float elapsedTime)
	{
		base.update(elapsedTime);
		processAsyncCreateQueue();
		// 每隔一定时间销毁不再使用的对象池
		if (tickTimerLoop(ref mDestroyTimer, elapsedTime, mTimerInterval))
		{
			foreach (var item in mPrefabPoolList)
			{
				PrefabPool pool = item.Value;
				if (!pool.isEmptyInUse())
				{
					continue;
				}
				foreach (GameObjectInfo obj in pool.getUnuseList())
				{
					if (obj?.getObject() == null)
					{
						logWarning("object is null:" + obj?.getFileWithPath());
						continue;
					}
					mInstanceList.Remove(obj.getObject());
				}
				destroyPool(pool);
			}
		}
		if (isEditor())
		{
			foreach (var item in mInstanceList)
			{
				if (item.Value.getObject() == null)
				{
					logError("Object can not be destroy outside of PrefabPoolManager! filePath:" + item.Value.getFileWithPath());
				}
			}
		}
	}
	// 只有确实需要合并或预算不足的请求才排队,可复用对象仍可立即交付。
	public void scheduleAsyncCreate(PrefabPool pool)
	{
		if (!mHasDestroy && pool.hasAsyncCreateRequest() && mAsyncCreateSet.Add(pool))
		{
			mAsyncCreateQueue.Enqueue((pool, pool.getAssignID()));
		}
	}
	public void unscheduleAsyncCreate(PrefabPool pool) { mAsyncCreateSet.Remove(pool); }
	public Transform getAsyncInstantiateRoot()
	{
		if (mAsyncInstantiateRoot == null)
		{
			mAsyncInstantiateRoot = createGameObject("AsyncInstantiate", mObject);
			mAsyncInstantiateRoot.SetActive(false);
		}
		return mAsyncInstantiateRoot.transform;
	}
	public void processAsyncCreateImmediately(PrefabPool pool)
	{
		if (!mHasDestroy && !mProcessingAsyncCreate && pool.isAsyncCreateReady() && hasAsyncCreateBudget())
		{
			processAsyncCreateStep(pool);
		}
	}
	protected bool hasAsyncCreateBudget()
	{
		if (mAsyncCreateFrame != Time.frameCount)
		{
			mAsyncCreateFrame = Time.frameCount;
			mAsyncCreateStepCount = 0;
			mAsyncCreateTime = 0.0;
		}
		return mAsyncCreateStepCount < MAX_ASYNC_CREATE_STEPS && mAsyncCreateTime < ASYNC_CREATE_TIME_BUDGET;
	}
	protected void processAsyncCreateStep(PrefabPool pool)
	{
		++mAsyncCreateStepCount;
		double startTime = Time.realtimeSinceStartupAsDouble;
		mProcessingAsyncCreate = true;
		try { pool.processAsyncCreate(); }
		catch (Exception error) { logException(error); }
		finally
		{
			mAsyncCreateTime += Time.realtimeSinceStartupAsDouble - startTime;
			mProcessingAsyncCreate = false;
		}
	}
	protected void processAsyncCreateQueue()
	{
		if (mAsyncCreateQueue.Count == 0 || !hasAsyncCreateBudget()) return;
		double startTime = Time.realtimeSinceStartupAsDouble;
		double usedTime = mAsyncCreateTime;
		int idleCount = 0;
		try
		{
			while (mAsyncCreateQueue.Count > 0 && hasAsyncCreateBudget() &&
				usedTime + Time.realtimeSinceStartupAsDouble - startTime < ASYNC_CREATE_TIME_BUDGET)
			{
				var (pool, assignID) = mAsyncCreateQueue.Dequeue();
				// 旧条目不能操作已重新分配的池,也不能移除它的新调度标记。
				if (pool.getAssignID() != assignID || !mAsyncCreateSet.Remove(pool)) continue;
				if (!pool.hasAsyncCreateRequest()) continue;
				if (pool.isAsyncCreateReady())
				{
					processAsyncCreateStep(pool);
					idleCount = 0;
				}
				else
				{
					++idleCount;
				}
				if (!pool.isDestroy() && pool.getAssignID() == assignID)
				{
					scheduleAsyncCreate(pool);
				}
				// 所有池都在等待真实异步任务时结束本帧扫描。
				if (idleCount >= mAsyncCreateQueue.Count) break;
			}
		}
		finally
		{
			// 队列扫描开销也计入预算,避免大量等待中的池占用过长一帧。
			mAsyncCreateTime = usedTime + Time.realtimeSinceStartupAsDouble - startTime;
		}
	}
	public float getTimerInterval() { return mTimerInterval; }
	public void setTimerInterval(float interval) { mTimerInterval = interval; }
	public void addDontUnloadPrefab(string name) { mDontUnloadPrefab.Add(name); }
	// 异步预加载prefab,加载prefab文件,并实例化对象,fileWithPath是GameResource下的相对路径
	public CustomAsyncOperation initObjectToPoolAsync(string fileWithPath, int count, bool moveToHide, Action callback, int objectTag = 0)
	{
		if (mHasDestroy)
		{
			callback?.Invoke();
			return new CustomAsyncOperation().setFinish();
		}
		return getPrefabPool(fileWithPath).initToPoolAsync(objectTag, count, moveToHide, callback);
	}
	// 同步预加载prefab,加载prefab文件,并实例化对象,fileWithPath是GameResource下的相对路径
	public void initObjectToPool(string fileWithPath, int count, bool moveToHide, int objectTag = 0)
	{
		getPrefabPool(fileWithPath).initToPool(objectTag, count, moveToHide);
	}
	// 异步加载物体列表,当列表中的所有物体加载完成时才会调用回调,fileWithPath是GameResource下的相对路径
	public void createObjectGroupAsync(List<string> fileWithPath, CreateObjectGroupCallback callback, bool moveToHide, int objectTag = 0)
	{
		DIC_PERSIST<string, GameObject>(out var list);
		AsyncTaskGroup group = mAsyncTaskGroupManager.createGroup(() =>
		{
			callback?.Invoke(list);
			UN_DIC(ref list);
		});

		// 遍历所有需要创建的对象
		int count = fileWithPath.Count;
		for (int i = 0; i < count; ++i)
		{
			string fileName = fileWithPath[i];
			group.addTask(createObjectAsync(fileName, moveToHide, false, (GameObject go) => { list.Add(fileName, go); }, objectTag));
		}
	}
	// 异步创建物体,Unity6批量实例化,旧版本按帧预算同步实例化
	// fileWithPath是GameResource下的相对路径
	// failCallback的参数表示是否为资源加载失败而失败
	public CustomAsyncOperation createObjectAsyncSafe(IRecyclable relatedObj, string fileWithPath, bool moveToHide, bool active, GameObjectCallback callback, int objectTag = 0, BoolCallback failCallback = null)
	{
		if (mHasDestroy || fileWithPath.isEmpty())
		{
			return null;
		}
		using var a = new ProfilerScope(0);
		long assignID = relatedObj?.getAssignID() ?? 0;
		CustomAsyncOperation op = new();
		getPrefabPool(fileWithPath).getOneUnusedAsync(objectTag, (GameObjectInfo objInfo, bool poolDestroy) =>
		{
			using var a = new ProfilerScope(0);
			try
			{
				if (objInfo == null)
				{
					if (!poolDestroy)
					{
						string info = "prefab加载失败:" + fileWithPath + ",请确认文件存在,且带后缀名,且不能使用反斜杠\\";
						if (fileWithPath.Contains(' ') || fileWithPath.Contains('　'))
						{
							info += ",注意此文件名中带有空格";
						}
						logError(info);
					}
					// 资源加载失败而失败
					failCallback?.Invoke(true);
					return;
				}
				PrefabPool pool = getPrefabPool(fileWithPath);
				objInfo.setPool(pool);
				if (assignID != 0 && assignID != relatedObj.getAssignID())
				{
					pool.destroyObject(objInfo, false);
					// 因为关联对象被销毁而失败
					failCallback?.Invoke(false);
					return;
				}
				long objectAssignID = objInfo.getAssignID();
				postCreateObject(pool, objInfo, moveToHide, null, active);
				GameObject go = objInfo.getObject();
				// 挂接或激活可能触发销毁,交付前再次确认实例和关联对象。
				if (mHasDestroy || 
					objectAssignID != objInfo.getAssignID() || 
					objInfo.isDestroy() || 
					go == null ||
					(assignID != 0 && assignID != relatedObj.getAssignID()))
				{
					if (!mHasDestroy && objectAssignID == objInfo.getAssignID() && 
						!objInfo.isDestroy() &&
						!pool.isDestroy() && 
						objInfo.getPool() == pool)
					{
						if (!ReferenceEquals(go, null))
						{
							mInstanceList.Remove(go);
						}
						pool.destroyObject(objInfo, true);
					}
					failCallback?.Invoke(false);
					return;
				}
				callback?.Invoke(go);
			}
			finally
			{
				op.setFinish();
			}
		});
		return op;
	}
	// 异步创建物体,Unity6批量实例化,旧版本按帧预算同步实例化,fileWithPath是GameResource下的相对路径
	public CustomAsyncOperation createObjectAsync(string fileWithPath, bool moveToHide, bool active, GameObjectCallback callback, int objectTag = 0)
	{
		return createObjectAsyncSafe(null, fileWithPath, moveToHide, active, callback, objectTag, null);
	}
	// 同步创建物体,fileWithPath是GameResource下的相对路径
	public GameObject createObject(string fileWithPath, bool moveToHide, bool active, int objectTag = 0, GameObject parent = null)
	{
		using var a = new ProfilerScope(0);
		PrefabPool pool = getPrefabPool(fileWithPath);
		GameObjectInfo objInfo = pool.getOneUnused(objectTag);
		if (objInfo == null)
		{
			string info = "prefab加载失败:" + fileWithPath + ",请确认文件存在,且带后缀名,且不能使用反斜杠\\";
			if (fileWithPath.Contains(' ') || fileWithPath.Contains('　'))
			{
				info += ",注意此文件名中带有空格";
			}
			logError(info);
			return null;
		}
		postCreateObject(pool, objInfo, moveToHide, parent, active);
		return objInfo.getObject();
	}
	// 销毁指定tag的所有物体,会从内存中真正销毁,不会放回到池中
	public void destroyAllWithTag(int objectTag)
	{
		using var a = new ListScope<GameObjectInfo>(out var tempList);
		mInstanceList.For(item => tempList.addIf(item.Value, item.Value.getTag() == objectTag));
		tempList.For(item => destroyObject(item.getObject(), true));
	}
	public void destroyObject(GameObject obj, bool destroyReally)
	{
		destroyObject(ref obj, destroyReally);
	}
	// 销毁一个物体,destroyReally为true表示真正从内存中销毁,false表示仅仅只是放回到池中
	public void destroyObject(ref GameObject obj, bool destroyReally)
	{
		if (mHasDestroy || obj == null)
		{
			return;
		}
		if (!mInstanceList.Remove(obj, out GameObjectInfo info))
		{
			logError("can not find gameObject in ObjectPool! obj:" + obj.name + ", HashCode:" + obj.GetHashCode());
			return;
		}

		if (!mPrefabPoolList.tryGetValue(info.getFileWithPath(), out PrefabPool prefabPool))
		{
			logError("找不到此预设的对象池:" + info.getFileWithPath());
			return;
		}
		prefabPool.destroyObject(info, destroyReally);
		// 如果已经没有任何实例化对象,则销毁此对象池
		if (prefabPool.isEmpty())
		{
			destroyPool(prefabPool);
		}
		obj = null;
	}
	public bool isExistInPool(GameObject go) { return go != null && mInstanceList.ContainsKey(go); }
	public Dictionary<GameObject, GameObjectInfo> getInstanceList() { return mInstanceList; }
	public SafeDictionary<string, PrefabPool> getPrefabPoolList() { return mPrefabPoolList; }
	//------------------------------------------------------------------------------------------------------------------------------
	protected void destroyPool(PrefabPool pool)
	{
		if (!mDontUnloadPrefab.Contains(pool.getFileName()))
		{
			mPrefabPoolList.remove(pool.getFileName());
			UN_CLASS(ref pool);
		}
	}
	protected void postCreateObject(PrefabPool pool, GameObjectInfo objInfo, bool moveToHide, GameObject parent, bool active)
	{
		objInfo.setPool(pool);
		objInfo.setMoveToHide(moveToHide);
		GameObject go = objInfo.getObject();
		if (go == null)
		{
			return;
		}
		mInstanceList.TryAdd(go, objInfo);
		// 返回前先确保物体是挂接到预设管理器下的
		if (parent == null)
		{
			parent = mObject;
		}
		setNormalProperty(go, parent);
		if (go.activeSelf != active)
		{
			go.SetActive(active);
		}
	}
	// 根据名字获取一个对象池
	protected PrefabPool getPrefabPool(string fileWithPath)
	{
		if (fileWithPath.isEmpty())
		{
			logError("fileWithPath is empty");
		}
		if (!mPrefabPoolList.tryGetValue(fileWithPath, out PrefabPool prefabPool))
		{
			prefabPool = mPrefabPoolList.addClass(fileWithPath);
			prefabPool.setFileName(fileWithPath);
		}
		return prefabPool;
	}
}
