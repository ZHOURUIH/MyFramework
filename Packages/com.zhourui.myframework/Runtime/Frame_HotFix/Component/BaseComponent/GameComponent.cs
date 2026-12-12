using System;

// 组件基类,只是使用了MonoBehaviour的组件思想
public abstract class GameComponent : ClassObject
{
	protected ComponentOwner mComponentOwner;   // 该组件的拥有者
	protected bool mIgnoreTimeScale;			// 更新时是否忽略时间缩放
	protected bool mDefaultActive;				// 默认的启用状态
	protected bool mActive;                     // 是否激活组件
	protected string mTypeName;					// 一般给Profiler传参用
	public GameComponent()
	{
		mActive = true;
	}
	public virtual void init(ComponentOwner owner) { mComponentOwner = owner; }
	public virtual void update(float elapsedTime){}
	public virtual void fixedUpdate(float elapsedTime){}
	public virtual void lateUpdate(float elapsedTime){}
	public override void destroy()
	{
		base.destroy();
		mComponentOwner = null;
	}
	internal void updateIfActive(float elapsedTime)
	{
		if (!mActive || mHasDestroy)
		{
			return;
		}
		if (mIgnoreTimeScale)
		{
			elapsedTime = FrameBaseHotFix.mGameFrameworkHotFix.getUnscaledTime();
		}
		if (GameFrameworkHotFix.mProfileComponents)
		{
			using var a = new ProfilerScope(getTypeName());
			update(elapsedTime);
			return;
		}
		update(elapsedTime);
	}
	internal bool canUpdate() { return mActive && !mHasDestroy; }
	public bool isActive() { return mActive; }
	public override void resetProperty() 
	{
		base.resetProperty();
		mComponentOwner = null;
		mIgnoreTimeScale = false;
		mDefaultActive = false;
		mActive = true;
		// mTypeName = null;
	}
	public string getTypeName()
	{
		mTypeName ??= GetType().Name;
		return mTypeName;
	}
	public virtual bool setActive(bool active) 
	{
		mActive = active;
		if (mActive)
		{
			mComponentOwner.notifyComponentStart(this);
		}
		return mActive;
	}
	public void setDefaultActive(bool active) { mDefaultActive = active; }
	public virtual void setIgnoreTimeScale(bool ignore) { mIgnoreTimeScale = ignore; }
	// 获得成员变量
	public ComponentOwner getOwner() { return mComponentOwner; }
	public bool isComponentActive() { return mActive; }
	public bool isIgnoreTimeScale() { return mIgnoreTimeScale; }
	public bool isDefaultActive() { return mDefaultActive; }
	public Type getType() { return GetType(); }
	// 通知
	public virtual void notifyOwnerActive(bool active) { }
}