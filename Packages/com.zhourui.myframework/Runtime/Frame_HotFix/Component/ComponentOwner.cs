using System;
using System.Collections.Generic;
using static UnityUtility;
using static FrameUtility;
using static FrameBaseHotFix;

// 组件拥有者,只有继承了组件拥有者的类才能够添加组件
public abstract class ComponentOwner : CommandReceiver
{
	private static readonly Dictionary<Type, bool> mLateUpdateTypes = new();
	private List<GameComponent> mLateUpdateList;
	private List<GameComponent> mBreakableList;
	protected List<ClassObjectCallback> mDestroyCallbackList;				// 监听对象销毁的列表
	protected SafeDictionary<Type, GameComponent> mAllComponentTypeList;	// 组件类型列表,first是组件的类型名
	protected SafeList<GameComponent> mComponentList;						// 组件列表,保存着组件之间的更新顺序
	protected List<Type> mDontAutoCreateType;								// 不需要自动添加的组件类型
	protected List<Type> mDisableTypeList;									// 不需要更新的组件类型,为了不需要关心组件的添加或者销毁,只是想禁用部分组件的更新
	protected string mTypeName;												// 一般用于给Profiler传参用
	protected bool mIgnoreTimeScale;                                        // 是否忽略时间缩放
	protected bool mDestroying;												// 是否正在销毁中,避免销毁时执行无用的操作
	public override void destroy()
	{
		mDestroying = true;
		if (mAllComponentTypeList != null)
		{
			UN_CLASS_LIST(mAllComponentTypeList.getMainList());
			mAllComponentTypeList.clear();
		}
		mComponentList?.clear();
		mLateUpdateList?.Clear();
		mBreakableList?.Clear();
		mDontAutoCreateType?.Clear();
		mDisableTypeList?.Clear();
		mDestroying = false;
		foreach (ClassObjectCallback callback in mDestroyCallbackList.safe())
		{
			callback?.Invoke(this);
		}
		mDestroyCallbackList?.Clear();
		base.destroy();
	}
	public string GetTypeName()
	{
		mTypeName ??= GetType().Name;
		return mTypeName;
	}
	public void addDestroyCallback(ClassObjectCallback callback)
	{
		mDestroyCallbackList ??= new();
		mDestroyCallbackList.Add(callback);
	}
	public void removeDestroyCallback(ClassObjectCallback callback)
	{
		mDestroyCallbackList?.Remove(callback);
	}
	public virtual bool setActive(bool active)
	{
		if (mDestroying)
		{
			return false;
		}
		if (mAllComponentTypeList != null)
		{
			foreach (var item in mAllComponentTypeList)
			{
				item.Value?.notifyOwnerActive(active);
			}
		}
		return active;
	}
	// 更新正常更新的组件
	public virtual void update(float elapsedTime)
	{
		if (mComponentList == null)
		{
			return;
		}
		// 组件只会追加，销毁时整表清空。固定本轮上限，新组件从下一轮开始更新。
		var list = mComponentList.getMainList();
		int count = list.Count;
		long assignID = mAssignID;
		for (int i = 0; i < count && i < list.Count && !mHasDestroy && mAssignID == assignID; ++i)
		{
			GameComponent com = list[i];
			if (com != null && com.canUpdate() && (mDisableTypeList == null || !mDisableTypeList.Contains(com.getType())))
			{
				float time = com.isIgnoreTimeScale() ? mGameFrameworkHotFix.getUnscaledTime() : elapsedTime;
				if (GameFrameworkHotFix.mProfileComponents)
				{
					using var b = new ProfilerScope(com.getTypeName());
					com.update(time);
				}
				else
				{
					com.update(time);
				}
			}
		}
	}
	// 后更新
	public virtual void lateUpdate(float elapsedTime)
	{
		if (mLateUpdateList == null)
		{
			return;
		}
		int count = mLateUpdateList.Count;
		long assignID = mAssignID;
		for (int i = 0; i < count && i < mLateUpdateList.Count && !mHasDestroy && mAssignID == assignID; ++i)
		{
			GameComponent com = mLateUpdateList[i];
			if (com.canUpdate() && (mDisableTypeList == null || !mDisableTypeList.Contains(com.getType())))
			{
				com.lateUpdate(com.isIgnoreTimeScale() ? mGameFrameworkHotFix.getUnscaledTime() : elapsedTime);
			}
		}
	}
	// 物理更新
	public virtual void fixedUpdate(float elapsedTime)
	{
		if (mComponentList == null || mComponentList.count() == 0)
		{
			return;
		}
		foreach (GameComponent com in mComponentList)
		{
			if (com != null && com.isActive() && (mDisableTypeList == null || !mDisableTypeList.Contains(com.getType())))
			{
				com.fixedUpdate(com.isIgnoreTimeScale() ? mGameFrameworkHotFix.getUnscaledTime() : elapsedTime);
			}
		}
	}
	public virtual void notifyAddComponent(GameComponent com) { }
	public GameComponent addComponent(Type type, bool active)
	{
		// 不能创建重名的组件
		if (mAllComponentTypeList != null && mAllComponentTypeList.containsKey(type))
		{
			logError("已经存在相同类型的组件了:" + type);
			return null;
		}
		if (CLASS(type) is not GameComponent com)
		{
			logError("组件类型错误,不是GameComponent类型," + type);
			return null;
		}
		com.init(this);
		// 将组件加入列表
		addComponentToList(com);
		// 通知创建了组件
		notifyAddComponent(com);
		com.setActive(active);
		com.setDefaultActive(active);
		return com;
	}
	public T addComponent<T>(bool active) where T : GameComponent, new()
	{
		// 不能创建重名的组件
		if (mAllComponentTypeList != null && mAllComponentTypeList.containsKey(typeof(T)))
		{
			logError("已经存在相同类型的组件了:" + typeof(T));
			return null;
		}
		T com = CLASS<T>();
		if (com == null)
		{
			return null;
		}
		com.init(this);
		// 将组件加入列表
		addComponentToList(com);
		// 通知创建了组件
		notifyAddComponent(com);
		com.setActive(active);
		com.setDefaultActive(active);
		return com;
	}
	public void addComponent<T>(out T component, bool active) where T : GameComponent, new()
	{
		component = addComponent<T>(active);
	}
	public GameComponent addInitComponent(Type type, bool active)
	{
		if (mDontAutoCreateType.contains(type))
		{
			return null;
		}
		return addComponent(type, active);
	}
	public T addInitComponent<T>(bool active) where T : GameComponent, new()
	{
		if (mDontAutoCreateType.contains(typeof(T)))
		{
			return null;
		}
		return addComponent<T>(active);
	}
	public void addInitComponent<T>(out T component, bool active) where T : GameComponent, new()
	{
		if (mDontAutoCreateType.contains(typeof(T)))
		{
			component = null;
			return;
		}
		component = addComponent<T>(active);
	}
	public SafeDictionary<Type, GameComponent> getAllComponent() { return mAllComponentTypeList; }
	// 获取组件,如果没有此组件,则会添加组件
	public T getOrAddComponent<T>() where T : GameComponent
	{
		return getOrAddComponent(typeof(T)) as T;
	}
	public T getOrAddComponent<T>(out T com) where T : GameComponent
	{
		return com = getOrAddComponent(typeof(T)) as T;
	}
	public GameComponent getOrAddComponent(Type type)
	{
		if (mAllComponentTypeList != null && mAllComponentTypeList.tryGetValue(type, out GameComponent com))
		{
			return com;
		}
		return addComponent(type, true);
	}
	// 只获取激活的组件
	public T getActiveComponent<T>() where T : GameComponent
	{
		return getActiveComponent(typeof(T)) as T;
	}
	public T getActiveComponent<T>(out T com) where T : GameComponent
	{
		return com = getActiveComponent(typeof(T)) as T;
	}
	public GameComponent getActiveComponent(Type type)
	{
		if (mAllComponentTypeList != null &&
			mAllComponentTypeList.tryGetValue(type, out GameComponent com) &&
			com.isActive())
		{
			return com;
		}
		return null;
	}
	// 获取指定类型的组件
	public T getComponent<T>() where T : GameComponent
	{
		return getComponent(typeof(T)) as T;
	}
	public T getComponent<T>(out T com) where T : GameComponent
	{
		return com = getComponent(typeof(T)) as T;
	}
	public GameComponent getComponent(Type type)
	{
		if (mAllComponentTypeList != null && mAllComponentTypeList.tryGetValue(type, out GameComponent com))
		{
			return com;
		}
		return null;
	}
	public void removeDisableComponent<T>() where T : GameComponent
	{
		mDisableTypeList?.Remove(typeof(T));
	}
	public void removeDisableComponent(Type type)
	{
		mDisableTypeList?.Remove(type);
	}
	public void addDisableComponent<T>() where T : GameComponent
	{
		mDisableTypeList ??= new();
		mDisableTypeList.Add(typeof(T));
	}
	public void addDisableComponent(Type type)
	{
		mDisableTypeList ??= new();
		mDisableTypeList.Add(type);
	}
	public void activeComponent<T>(bool active = true) where T : GameComponent
	{
		getComponent(typeof(T))?.setActive(active);
	}
	public void activeComponent(Type type, bool active = true)
	{
		getComponent(type)?.setActive(active);
	}
	public void notifyComponentStart(GameComponent com)
	{
		// 没有其他可打断组件时，无需逐项匹配变换接口。
		if (mDestroying || mBreakableList == null || (mBreakableList.Count == 1 && mBreakableList[0] == com))
		{
			return;
		}
		if (com is IComponentModifyAlpha)
		{
			breakComponent<IComponentModifyAlpha>(com);
		}
		if (com is IComponentModifyColor)
		{
			breakComponent<IComponentModifyColor>(com);
		}
		if (com is IComponentModifyPosition)
		{
			breakComponent<IComponentModifyPosition>(com);
		}
		if (com is IComponentModifyRotation)
		{
			breakComponent<IComponentModifyRotation>(com);
		}
		if (com is IComponentModifyScale)
		{
			breakComponent<IComponentModifyScale>(com);
		}
	}
	public SafeList<GameComponent> getComponentList() { return mComponentList; }
	public bool isIgnoreTimeScale() { return mIgnoreTimeScale; }
	// componentOnly表示是否只设置组件不受时间缩放影响,如果只有组件受影响,则Owner本身还是受到时间缩放影响的
	public virtual void setIgnoreTimeScale(bool ignore, bool componentOnly = false)
	{
		if (!componentOnly)
		{
			mIgnoreTimeScale = ignore;
		}
		foreach (GameComponent item in (mComponentList?.getMainList()).safe())
		{
			item.setIgnoreTimeScale(ignore);
		}
	}
	public void addDontAutoCreate<T>() where T : GameComponent
	{
		mDontAutoCreateType ??= new();
		mDontAutoCreateType.Add(typeof(T));
	}
	public void addDontAutoCreate(Type type)
	{
		mDontAutoCreateType ??= new();
		mDontAutoCreateType.Add(type);
	}
	public override void resetProperty()
	{
		base.resetProperty();
		mDestroyCallbackList?.Clear();
		mAllComponentTypeList?.clear();
		mComponentList?.clear();
		mLateUpdateList?.Clear();
		mBreakableList?.Clear();
		mDontAutoCreateType?.Clear();
		mDisableTypeList?.Clear();
		//mTypeName = null;
		mIgnoreTimeScale = false;
		mDestroying = false;
	}
	//------------------------------------------------------------------------------------------------------------------------------
	// 此函数由子类调用
	protected virtual void initComponents() { }
	protected void addComponentToList(GameComponent com)
	{
		mComponentList ??= new();
		mComponentList.add(com);
		mAllComponentTypeList ??= new();
		Type type = com.GetType();
		mAllComponentTypeList.add(type, com);
		if (com is IComponentBreakable)
		{
			mBreakableList ??= new();
			mBreakableList.Add(com);
		}
		// 只有重写了后更新的组件需要第二次遍历，注册时按类型判断一次。
		if (!mLateUpdateTypes.TryGetValue(type, out bool late))
		{
			late = new Action<float>(com.lateUpdate).Method.DeclaringType != typeof(GameComponent);
			mLateUpdateTypes.Add(type, late);
		}
		if (late)
		{
			mLateUpdateList ??= new();
			mLateUpdateList.Add(com);
		}
	}
	protected void breakComponent<T>(GameComponent exceptComponent)
	{
		// 和 update 一样固定本轮上限，回调中新添加的组件不参与本轮中断。
		int count = mBreakableList.Count;
		long assignID = mAssignID;
		for (int i = 0; i < count && i < mBreakableList.Count && !mHasDestroy && mAssignID == assignID; ++i)
		{
			GameComponent com = mBreakableList[i];
			if (com != exceptComponent && com is T && com.isActive())
			{
				((IComponentBreakable)com).notifyBreak();
				com.setActive(false);
			}
		}
	}
}