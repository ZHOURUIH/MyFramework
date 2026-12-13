using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using static UnityUtility;
using static MathUtility;
using static WidgetUtility;
using static FrameUtility;
using static FrameBaseHotFix;
using static FrameBaseUtility;

// UGUI窗口的基类
public class myUGUIObject : Transformable, IMouseEventCollect
{
	private static Comparison<Transform> mCompareDescend = compareZDecending;			// 避免GC的回调
	private static Comparison<myUGUIObject> mCompareSiblingIndex = compareSiblingIndex; // 避免GC的回调
	private static bool mAllowDestroyWindow = false;				// 是否允许销毁窗口,仅此类内部使用
	protected COMWindowUGUIInteractive mCOMWindowUGUIInteractive;	// UGUI的鼠标键盘响应逻辑的组件
	protected ComponentInteractive mCOMWindowInteractive;			// 鼠标键盘响应逻辑的组件
	protected COMWindowCollider mCOMWindowCollider;					// 碰撞逻辑组件
	protected List<myUGUIObject> mChildList;						// 子节点列表
	protected RectTransform mRectTransform;                         // UGUI的Transform
	protected GameLayout mLayout;									// 所属布局
	protected Canvas mCanvas;										// 缓存的Canvas组件,避免重复去获取,因为有些节点即使有Canvas也不会去创建myUGUICanvas类型,所以还是放到基类中
	protected myUGUIObject mParent;									// 父节点窗口
	protected int mID;												// 每个窗口的唯一ID
	protected bool mDestroyImmediately;								// 销毁窗口时是否立即销毁
	protected bool mReceiveLayoutHide;                              // 布局隐藏时是否会通知此窗口,默认不通知
	protected bool mChildOrderSorted;								// 子节点的顺序是否已经排序过了
	protected bool mIsNewObject;                                    // 是否是从空的GameObject创建的,一般都是会确认已经存在了对应组件,而不是要动态添加组件
	protected bool mNeedEnsureColliderSize;							// 是否需要每帧都检测是否将碰撞体设置为当前窗口大小,为了性能考虑,默认不开启
	protected int mMouseCastWindowCountInTree;                      // 自己和所有子节点中已注册到GlobalTouchSystem的UI数量,用于只让真正相关的UI变化触发MouseCast缓存失效
	protected bool mMouseCastTransformCallbackRegisted;             // 是否已经注册Transform变化回调
	protected static int mDefaultClickSound;						// 默认的点击音效,如果没有为某个对象设置点击音效,则使用这个默认的点击音效
	public myUGUIObject()
	{
		mID = makeID();
		mNeedUpdate = false;		// 出于效率考虑,窗口默认不启用更新,只有部分窗口和使用组件进行变化时才自动启用更新
		mHasDestroy = false;		// 由于一般myUGUIObject不会使用对象池来管理,所以构造时就设置当前对象为有效
	}
	public virtual void init()
	{
		initComponents();
		mLayout?.registerUIObject(this);
		if (mObject.TryGetComponent<BoxCollider>(out var boxCollider))
		{
			getCOMCollider().setBoxCollider(boxCollider);
		}
		// 因为在使用UGUI时,原来的Transform会被替换为RectTransform,所以需要重新设置Transform组件
		if (!mObject.TryGetComponent(out mRectTransform))
		{
			mRectTransform = mObject.AddComponent<RectTransform>();
		}
		mTransform = mRectTransform;
		if (mRectTransform == null)
		{
			if (mTransform != null)
			{
				logError("Transform不是RectTransform,name:" + mTransform.name);
			}
			else
			{
				logError("RectTransform为空");
			}
		}
		mCOMWindowCollider?.setColliderSize(mRectTransform);
		tryGetUnityComponent(out mCanvas);
	}
	public void onLayoutHide()
	{
		// 布局隐藏时需要将触点清除
		mCOMWindowUGUIInteractive?.clearMousePointer();
		getComponent<COMWindowInteractiveFade>()?.resetUIState();
	}
	// 将当前窗口的顶部对齐父节点的顶部,只改Y坐标
	public void setTopToParentTop()
	{
		setTopInParent(mParent.getTopInSelf());
	}
	// 将当前窗口的顶部中心对齐父节点的顶部中心,X和Y坐标都改
	public void setTopCenterToParentTopCenter()
	{
		setTopInParent(mParent.getTopInSelf());
		setInParentCenterX();
	}
	// 将当前窗口的底部对齐父节点的底部,只改变Y坐标
	public void setBottomToParentBottom()
	{
		setBottomInParent(mParent.getBottomInSelf());
	}
	// 将当前窗口的底部中心对齐父节点的底部中心,X和Y坐标都改
	public void setBottomCenterToParentBottomCenter()
	{
		setBottomInParent(mParent.getBottomInSelf());
		setInParentCenterX();
	}
	// 将当前窗口的左边界对齐父节点的左边界.只改X坐标
	public void setLeftToParentLeft()
	{
		setLeftInParent(mParent.getLeftInSelf());
	}
	// 将当前窗口的左边界中心对齐父节点的左边界中心,X和Y坐标都改
	public void setLeftCenterToParentLeftCenter()
	{
		setLeftInParent(mParent.getLeftInSelf());
		setInParentCenterY();
	}
	// 将当前窗口的右边界对齐父节点的右边界,只改X坐标
	public void setRightToParentRight()
	{
		setRightInParent(mParent.getRightInSelf());
	}
	// 将当前窗口的右边界中心对齐父节点的右边界中心,X和Y坐标都改
	public void setRightCenterToParentRightCenter()
	{
		setRightInParent(mParent.getRightInSelf());
		setInParentCenterY();
	}
	// 设置窗口在父节点中横向居中
	public void setInParentCenterX()					{ setPositionX(0.0f); }
	// 设置窗口在父节点中纵向居中
	public void setInParentCenterY()					{ setPositionY(0.0f); }
	// 设置窗口左边界在父节点中的X坐标
	public void setLeftInParent(float leftInParent)		{ setPositionX(leftInParent - getLeftInSelf()); }
	// 设置窗口右边界在父节点中的X坐标
	public void setRightInParent(float rightInParent)	{ setPositionX(rightInParent - getRightInSelf()); }
	// 设置窗口顶部在父节点中的Y坐标
	public void setTopInParent(float topInParent)		{ setPositionY(topInParent - getTopInSelf()); }
	// 设置窗口底部在父节点中的Y坐标
	public void setBottomInParent(float bottomInParent) { setPositionY(bottomInParent - getBottomInSelf()); }
	// 获得窗口左边界在父窗口中的X坐标
	public float getLeftInParent()						{ return getPosition().x + getLeftInSelf(); }
	// 获得窗口右边界在父窗口中的X坐标
	public float getRightInParent()						{ return getPosition().x + getRightInSelf(); }
	// 获得窗口顶部在父窗口中的Y坐标
	public float getTopInParent()						{ return getPosition().y + getTopInSelf(); }
	// 获得窗口底部在父窗口中的Y坐标
	public float getBottomInParent()					{ return getPosition().y + getBottomInSelf(); }
	// 获得窗口顶部在窗口中的相对于窗口pivot的Y坐标
	public float getTopInSelf()							{ return getSize().y * (1.0f - getPivot().y); }
	// 获得窗口底部在窗口中的相对于窗口pivot的Y坐标
	public float getBottomInSelf()						{ return -getSize().y * getPivot().y; }
	// 获得窗口左边界在窗口中的相对于窗口pivot的X坐标
	public float getLeftInSelf()						{ return -getSize().x * getPivot().x; }
	// 获得窗口右边界在窗口中的相对于窗口pivot的X坐标
	public float getRightInSelf()						{ return getSize().x * (1.0f - getPivot().x); }
	// 获取不考虑中心点偏移的坐标,也就是固定获取窗口中心的坐标
	// 由于pivot的影响,Transform.localPosition获得的坐标并不一定等于窗口中心的坐标
	public Vector3 getPositionNoPivot()					{ return mRectTransform.getPositionNoPivot(); }
	// 使当前窗口右边界对齐另外一个窗口的左边界,只修改x轴,仅限同一父节点下
	public void setRightToOtherLeft(myUGUIObject other, float interval = 0.0f)
	{
		if (other.getParent() != getParent())
		{
			logError("只有同一父节点下的节点才能对齐");
			return;
		}
		setPositionX(other.getPosition().x - other.getSize().x * 0.5f - getSize().x * 0.5f - interval);
	}
	// 使当前窗口左边界对齐另外一个窗口的右边界,只修改x轴,仅限同一父节点下
	public void setLeftToOtherRight(myUGUIObject other, float interval = 0.0f)
	{
		if (other.getParent() != getParent())
		{
			logError("只有同一父节点下的节点才能对齐");
			return;
		}
		setPositionX(other.getPosition().x + other.getSize().x * 0.5f + getSize().x * 0.5f + interval);
	}
	// 使当前窗口下边界对齐另外一个窗口的上边界,只修改y轴,仅限同一父节点下
	public void setBottomToOtherTop(myUGUIObject other, float interval = 0.0f)
	{
		if (other.getParent() != getParent())
		{
			logError("只有同一父节点下的节点才能对齐");
			return;
		}
		setPositionY(other.getPosition().y + other.getSize().y * 0.5f + getSize().y * 0.5f + interval);
	}
	// 使当前窗口上边界对齐另外一个窗口的下边界,只修改y轴,仅限同一父节点下
	public void setTopToOtherBottom(myUGUIObject other, float interval = 0.0f)
	{
		if (other.getParent() != getParent())
		{
			logError("只有同一父节点下的节点才能对齐");
			return;
		}
		setPositionY(other.getPosition().y - other.getSize().y * 0.5f - getSize().y * 0.5f - interval);
	}
	// 使当前窗口左边界对齐另外一个窗口的左边界,只修改x轴,仅限同一父节点下
	public void setLeftToOtherLeft(myUGUIObject other, float interval = 0.0f)
	{
		if (other.getParent() != getParent())
		{
			logError("只有同一父节点下的节点才能对齐");
			return;
		}
		setPositionX(other.getPosition().x - other.getSize().x * 0.5f + getSize().x * 0.5f + interval);
	}
	// 使当前窗口左边界对齐另外一个窗口的右边界,只修改x轴,仅限同一父节点下
	public void setRightToOtherRight(myUGUIObject other, float interval = 0.0f)
	{
		if (other.getParent() != getParent())
		{
			logError("只有同一父节点下的节点才能对齐");
			return;
		}
		setPositionX(other.getPosition().x + other.getSize().x * 0.5f - getSize().x * 0.5f - interval);
	}
	// 使当前窗口下边界对齐另外一个窗口的上边界,只修改y轴,仅限同一父节点下
	public void setTopToOtherTop(myUGUIObject other, float interval = 0.0f)
	{
		if (other.getParent() != getParent())
		{
			logError("只有同一父节点下的节点才能对齐");
			return;
		}
		setPositionY(other.getPosition().y + other.getSize().y * 0.5f - getSize().y * 0.5f - interval);
	}
	// 使当前窗口上边界对齐另外一个窗口的下边界,只修改y轴,仅限同一父节点下
	public void setBottomToOtherBottom(myUGUIObject other, float interval = 0.0f)
	{
		if (other.getParent() != getParent())
		{
			logError("只有同一父节点下的节点才能对齐");
			return;
		}
		setPositionY(other.getPosition().y - other.getSize().y * 0.5f + getSize().y * 0.5f + interval);
	}
	public Vector2 getPivot()							{ return mRectTransform.pivot; }
	public void setPivot(Vector2 pivot)
	{
		if (mRectTransform.pivot.isEqual(pivot))
		{
			return;
		}
		mRectTransform.pivot = pivot;
		notifyMouseCastTransformChanged();
	}
	public RectTransform getRectTransform()				{ return mRectTransform; }
	public List<myUGUIObject> getChildList()			{ return mChildList; }
	public static void setDefaultClickSound(int sound)	{ mDefaultClickSound = sound; }
	public static int getDefaultClickSound()			{ return mDefaultClickSound; }
	public void setWidth(float width)
	{
		if (mRectTransform.rect.size.x.isEqual(width))
		{
			return;
		}
		// 还是需要调用setSize,需要触发一些虚函数的调用
		setSize(getSize().replaceX(width));
	}
	public void setHeight(float height)
	{
		if (mRectTransform.rect.size.y.isEqual(height))
		{
			return;
		}
		// 还是需要调用setSize,需要触发一些虚函数的调用
		setSize(getSize().replaceY(height));
	}
	public void setSize(Vector2 size)
	{
		if (mRectTransform.rect.size.isEqual(size))
		{
			return;
		}
		mRectTransform.setRectSize(size);
		markSizeChanged();
	}
	public virtual void markSizeChanged()
	{
		ensureColliderSize();
		notifyMouseCastTransformChanged();
	}
	public void markPostionChanged()
	{
		notifyMouseCastTransformChanged();
	}
	public virtual Vector2 getSize(bool transformed = false)
	{
		return mRectTransform.getSize(transformed);
	}
	public override void setAlpha(float alpha){}
	public virtual void setAlphaWithChild(float alpha)
	{
		setAlpha(alpha);
		setUGUIChildAlpha(mObject, alpha);
	}
	public virtual void cloneFrom(myUGUIObject obj)
	{
		if (obj.GetType() != GetType())
		{
			logError("type is different, can not clone!, this:" + GetType() + ", source:" + obj.GetType());
			return;
		}
		setPosition(obj.getPosition());
		setRotation(obj.getRotationQuaternion());
		setScale(obj.getScale());
	}
	public void refreshChildDepthByPositionZ()
	{
		// z值越大的子节点越靠后
		using var a = new ListScope<Transform>(out var tempList);
		int childCount = getChildCount();
		for (int i = 0; i < childCount; ++i)
		{
			tempList.Add(mTransform.GetChild(i));
		}
		quickSort(tempList, mCompareDescend);
		int count = tempList.Count;
		for (int i = 0; i < count; ++i)
		{
			tempList[i].SetSiblingIndex(i);
		}
	}
	// 用于兼容UGUI的事件监测,用得比较少
	public void setUGUIClick(Action<PointerEventData, GameObject> callback)
	{
		getCOMUGUIInteractive().setUGUIClick(callback);
	}
	// 用于兼容UGUI的事件监测,用得比较少
	public void setUGUIMouseDown(Action<PointerEventData, GameObject> callback)
	{
		getCOMUGUIInteractive().setUGUIMouseDown(callback);
		// 因为点击事件会使用触点,为了确保触点的正确状态,所以需要在布局隐藏时清除触点
		setReceiveLayoutHide(true);
	}
	// 用于兼容UGUI的事件监测,用得比较少
	public void setUGUIMouseUp(Action<PointerEventData, GameObject> callback)
	{
		getCOMUGUIInteractive().setUGUIMouseUp(callback);
		// 因为点击事件会使用触点,为了确保触点的正确状态,所以需要在布局隐藏时清除触点
		setReceiveLayoutHide(true);
	}
	// 用于兼容UGUI的事件监测,用得比较少
	public void setUGUIMouseEnter(Action<PointerEventData, GameObject> callback)
	{
		getCOMUGUIInteractive().setUGUIMouseEnter(callback);
	}
	// 用于兼容UGUI的事件监测,用得比较少
	public void setUGUIMouseExit(Action<PointerEventData, GameObject> callback)
	{
		getCOMUGUIInteractive().setUGUIMouseExit(callback);
	}
	// 用于兼容UGUI的事件监测,用得比较少
	public void setUGUIMouseMove(Action<Vector2, Vector3> callback)
	{
		getCOMUGUIInteractive().setUGUIMouseMove(callback);
		// 如果设置了要监听鼠标移动,则需要激活当前窗口
		setNeedUpdate(true);
	}
	// 用于兼容UGUI的事件监测,用得比较少
	public void setUGUIMouseStay(Action<Vector3> callback)
	{
		getCOMUGUIInteractive().setUGUIMouseStay(callback);
		setNeedUpdate(true);
	}
	public override void destroy()
	{
		if (!mAllowDestroyWindow)
		{
			logError("can not call window's destroy()! use destroyWindow(myUGUIObject window, bool destroyReally) instead");
		}
		base.destroy();
		// 同样的,由于一般myUGUIObject不会使用对象池来管理,所以销毁时需要手动去标记为已销毁的状态
		mHasDestroy = true;
	}
	public static void destroyWindow(myUGUIObject window, bool destroyReally)
	{
		if (window == null)
		{
			return;
		}
		// 先销毁所有子节点,因为遍历中会修改子节点列表,所以需要复制一个列表
		if (!window.mChildList.isEmpty())
		{
			using var a = new ListScope<myUGUIObject>(out var childList, window.mChildList);
			foreach (myUGUIObject item in childList)
			{
				destroyWindow(item, destroyReally);
			}
		}
		window.getParent()?.removeChild(window);
		// 再销毁自己
		destroyWindowSingle(window, destroyReally);
	}
	public static void destroyWindowSingle(myUGUIObject window, bool destroyReally)
	{
		if (window == null)
		{
			return;
		}
		mGlobalTouchSystem?.unregisteCollider(window);
		if (window is IInputField inputField)
		{
			mInputSystem?.unregisteInputField(inputField);
		}
		window.mLayout?.unregisterUIObject(window);
		GameObject go = window.getGameObject();
		mAllowDestroyWindow = true;
		window.destroy();
		mAllowDestroyWindow = false;
		window.mLayout = null;
		if (destroyReally)
		{
			destroyUnityObject(go, window.mDestroyImmediately);
		}
	}
	public void removeChild(myUGUIObject child)
	{
		mChildList?.Remove(child);
	}
	public override void update(float elapsedTime)
	{
		// 纯窗口动画不需要遍历空组件或检查未监听的世界缩放。
		if (mComponentList != null || mWorldScaleModifyCallback?.Count > 0)
		{
			base.update(elapsedTime);
		}
		if (mNeedEnsureColliderSize)
		{
			ensureColliderSize();
		}
	}
	public override Collider getCollider(bool addIfNotExist = false)
	{
		var collider = tryGetUnityComponent<Collider>();
		// 由于Collider无法直接添加到GameObject上,所以只能默认添加BoxCollider
		if (addIfNotExist && collider == null)
		{
			collider = getOrAddUnityComponent<BoxCollider>();
			getCOMCollider().setBoxCollider(collider as BoxCollider);
			// 新加的碰撞盒需要设置大小
			ensureColliderSize();
		}
		return collider;
	}
	public void setAsLastSibling(bool refreshUIDepth = true)
	{
		if (mTransform.GetSiblingIndex() == mTransform.parent.childCount - 1)
		{
			return;
		}
		// SetSibling修改的是“父节点的子顺序”,不是当前节点自己的子节点顺序。
		// 旧逻辑把当前节点标记为dirty,导致refreshUIDepth时去扫描/重排Avatar内部子树,
		// 而真正需要同步mChildList的父节点反而仍然认为自己已排序。
		if (mParent != null)
		{
			mParent.mChildOrderSorted = false;
		}
		mTransform.SetAsLastSibling();
		if (refreshUIDepth)
		{
			mLayout.refreshUIDepth(mParent, true);
		}
	}
	public void setAsFirstSibling(bool refreshUIDepth = true)
	{
		if (mTransform.GetSiblingIndex() == 0)
		{
			return;
		}
		if (mParent != null)
		{
			mParent.mChildOrderSorted = false;
		}
		mTransform.SetAsFirstSibling();
		if (refreshUIDepth)
		{
			mLayout.refreshUIDepth(mParent, true);
		}
	}
	public bool setSibling(int index, bool refreshUIDepth = true)
	{
		if (mTransform.GetSiblingIndex() == index)
		{
			return false;
		}
		if (mParent != null)
		{
			mParent.mChildOrderSorted = false;
		}
		mTransform.SetSiblingIndex(index);
		if (refreshUIDepth)
		{
			mLayout.refreshUIDepth(mParent, true);
		}
		return true;
	}
	// 当自适应更新完以后调用
	public virtual void notifyAnchorApply() 		
	{
		markSizeChanged();
	}
	public int getSibling()							{ return mTransform.GetSiblingIndex(); }
	public string getDescription()					{ return mLayout?.getName(); }
	public int getID()								{ return mID; }
	public GameLayout getLayout()					{ return mLayout; }
	public virtual bool isReceiveScreenTouch()		{ return mCOMWindowInteractive?.getOnScreenTouchUp() != null; }
	public myUGUIObject getParent()					{ return mParent; }
	public override float getAlpha()				{ return 1.0f; }
	public virtual Color getColor()					{ return Color.white; }
	public UIDepth getDepth()						{ return getCOMInteractive().getDepth(); }
	public virtual bool isHandleInput()				{ return mCOMWindowCollider != null && mCOMWindowCollider.isHandleInput(); }
	public virtual bool isPassRay()					{ return mCOMWindowInteractive == null || mCOMWindowInteractive.isPassRay(); }
	public virtual bool isPassDragEvent()			{ return !isDraggable() || (mCOMWindowInteractive != null && mCOMWindowInteractive.isPassDragEvent()); }
	public virtual bool isDraggable()				{ return getActiveComponent<COMWindowDrag>() != null; }
	public bool isMouseHovered()					{ return mCOMWindowInteractive != null && mCOMWindowInteractive.isMouseHovered(); }
	public int getClickSound()						{ return mCOMWindowInteractive?.getClickSound() ?? 0; }
	public bool isDepthOverAllChild()				{ return mCOMWindowInteractive != null && mCOMWindowInteractive.isDepthOverAllChild(); }
	public float getLongPressLengthThreshold()		{ return mCOMWindowInteractive?.getLongPressLengthThreshold() ?? -1.0f; }
	public bool isReceiveLayoutHide()				{ return mReceiveLayoutHide; }
	public bool isColliderForClick()				{ return mCOMWindowInteractive != null && mCOMWindowInteractive.isColliderForClick(); }
	public bool isAllowGenerateDepth()				{ return mCOMWindowInteractive == null || mCOMWindowInteractive.isAllowGenerateDepth(); }
	// 是否可以计算深度,与mAllowGenerateDepth类似,都是计算深度的其中一个条件,只不过这个可以由子类重写
	public virtual bool canGenerateDepth()			{ return true; }
	public virtual bool isCulled()					{ return false; }
	public override bool raycastSelf(ref Ray ray, out RaycastHit hit, float maxDistance)
	{
		if (mCOMWindowCollider == null)
		{
			hit = new();
			return false;
		}
		return mCOMWindowCollider.raycast(ref ray, out hit, maxDistance);
	}
	public BoolCallback getPressCallback()								{ return getCOMInteractive().getPressCallback(); }
	public void setDepthOverAllChild(bool depthOver)					{ getCOMInteractive().setDepthOverAllChild(depthOver); }
	public void setDestroyImmediately(bool immediately)					{ mDestroyImmediately = immediately; }
	public void setAllowGenerateDepth(bool allowGenerate)				{ getCOMInteractive().setAllowGenerateDepth(allowGenerate); }
	public virtual void setColor(Color color) { }
	public void setPassRay(bool passRay)
	{
		if (isPassRay() == passRay)
		{
			return;
		}
		getCOMInteractive().setPassRay(passRay);
		notifyMouseCastTransformChanged();
	}
	public void setPassDragEvent(bool pass)								{ getCOMInteractive().setPassDragEvent(pass); }
	public void setDepth(UIDepth parentDepth, int orderInParent)
	{
		getCOMInteractive().setDepth(parentDepth, orderInParent);
		notifyMouseCastTransformChanged();
	}
	public void setLongPressLengthThreshold(float threshold)			{ getCOMInteractive().setLongPressLengthThreshold(threshold); }
	// 自己调用的callback,仅在启用自定义输入系统时生效
	public void setPreClickCallback(Action callback)					{ getCOMInteractive().setPreClickCallback(callback); }
	public void setPreClickDetailCallback(Vector3Callback callback)		{ getCOMInteractive().setPreClickDetailCallback(callback); }
	public void setClickCallback(Action callback)						{ getCOMInteractive().setClickCallback(callback); }
	public void setClickDetailCallback(Vector3Callback callback)		{ getCOMInteractive().setClickDetailCallback(callback); }
	public void setHoverCallback(BoolCallback callback)					{ getCOMInteractive().setHoverCallback(callback); }
	public void setHoverDetailCallback(Vector3BoolCallback callback)	{ getCOMInteractive().setHoverDetailCallback(callback); }
	public void setPressCallback(BoolCallback callback)					{ getCOMInteractive().setPressCallback(callback); }
	public void setPressDetailCallback(Vector3BoolCallback callback)	{ getCOMInteractive().setPressDetailCallback(callback); }
	public void setDoubleClickCallback(Action callback)					{ getCOMInteractive().setDoubleClickCallback(callback); }
	public void setDoubleClickDetailCallback(Vector3Callback callback)	{ getCOMInteractive().setDoubleClickDetailCallback(callback); }
	public void setOnReceiveDrag(ReceiveDragCallback callback)			{ getCOMInteractive().setOnReceiveDrag(callback); }
	public void setOnDragHover(DragHoverCallback callback)				{ getCOMInteractive().setOnDragHover(callback); }
	public void setOnTouchEnter(Vector3IntCallback callback)			{ getCOMInteractive().setOnTouchEnter(callback); }
	public void setOnTouchLeave(Vector3IntCallback callback)			{ getCOMInteractive().setOnTouchLeave(callback); }
	public void setOnTouchDown(Vector3IntCallback callback)				{ getCOMInteractive().setOnTouchDown(callback); }
	public void setOnTouchUp(Vector3IntCallback callback)				{ getCOMInteractive().setOnTouchUp(callback); }
	public void setOnTouchMove(TouchMoveCallback callback)				{ getCOMInteractive().setOnTouchMove(callback); }
	public void setOnTouchStay(Vector3IntCallback callback)				{ getCOMInteractive().setOnTouchStay(callback); }
	public void setOnScreenTouchUp(Vector3IntCallback callback)			{ getCOMInteractive().setOnScreenTouchUp(callback); }
	public void setColliderForClick(bool forClick)						{ getCOMInteractive().setColliderForClick(forClick); }
	public void setClickSound(int sound)								{ getCOMInteractive().setClickSound(sound); }
	public override void setNeedUpdate(bool enable)
	{
		if (mNeedUpdate == enable)
		{
			return;
		}
		base.setNeedUpdate(enable);
		mLayout?.notifyUIObjectIntrinsicNeedUpdate(this, enable);
	}
	public void setLayout(GameLayout layout)							{ mLayout = layout; }
	public void setReceiveLayoutHide(bool receive)
	{
		if (mReceiveLayoutHide == receive)
		{
			return;
		}
		mReceiveLayoutHide = receive;
		mLayout?.notifyUIObjectReceiveLayoutHide(this, receive);
	}
	public void setIsNewObject(bool isNew)								{ mIsNewObject = isNew; }
	public Canvas getCanvas()											{ return mCanvas; }
	public override void setObject(GameObject go)
	{
		setName(go.name);
		base.setObject(go);
		if (isEditor())
		{
			// 由于物体可能使克隆出来的,所以如果已经添加了调试组件,直接获取即可
			getOrAddUnityComponent<WindowDebug>().setWindow(this);
		}
	}
	public void setParent(myUGUIObject parent, bool refreshDepth)
	{
		if (mParent == parent)
		{
			return;
		}
		int mouseCastCount = mMouseCastWindowCountInTree;
		if (mouseCastCount > 0)
		{
			mParent?.modifyMouseCastWindowCountToRoot(-mouseCastCount);
		}
		// 从原来的父节点上移除
		mParent?.removeChild(this);
		// 设置新的父节点
		mParent = parent;
		if (mParent != null)
		{
			// 先设置Transform父节点,因为在addChild中会用到Transform的GetSiblingIndex
			if (mTransform.parent != mParent.getTransform())
			{
				mTransform.SetParent(mParent.getTransform());
			}
			mParent.addChild(this, refreshDepth);
			if (mouseCastCount > 0)
			{
				mParent.modifyMouseCastWindowCountToRoot(mouseCastCount);
			}
		}
		if (mouseCastCount > 0)
		{
			mGlobalTouchSystem?.notifyWindowChanged();
		}
		// Reparent同样可能改变activeInHierarchy,同步性能敏感布局的ActiveUpdateList。
		mLayout?.notifyUIObjectActiveChanged(this);
	}
	public void notifyMouseCastRegiste(bool registe)
	{
		modifyMouseCastWindowCountToRoot(registe ? 1 : -1);
	}
	public virtual void setHandleInput(bool enable)
	{
		bool oldEnable = isHandleInput();
		mCOMWindowCollider?.enableCollider(enable);
		if (oldEnable != isHandleInput())
		{
			notifyMouseCastTransformChanged();
		}
	}
	public void addLongPress(Action callback, float pressTime, FloatCallback pressingCallback = null)
	{
		getCOMInteractive().addLongPress(callback, pressTime, pressingCallback);
	}
	public void removeLongPress(Action callback)							{ mCOMWindowInteractive?.removeLongPress(callback); }
	public void clearLongPress()											{ mCOMWindowInteractive?.clearLongPress(); }
	public virtual void onTouchEnter(Vector3 touchPos, int touchID)			{ mCOMWindowInteractive?.onTouchEnter(touchPos, touchID); }
	public virtual void onTouchLeave(Vector3 touchPos, int touchID)			{ mCOMWindowInteractive?.onTouchLeave(touchPos, touchID); }
	// 鼠标左键在窗口内按下
	public virtual void onTouchDown(Vector3 touchPos, int touchID)			{ mCOMWindowInteractive?.onTouchDown(touchPos, touchID); }
	// 鼠标左键在窗口内放开
	public virtual void onTouchUp(Vector3 touchPos, int touchID)			{ mCOMWindowInteractive?.onTouchUp(touchPos, touchID); }
	// 触点在移动,此时触点是按下状态,且按下瞬间在窗口范围内
	public virtual void onTouchMove(Vector3 touchPos, Vector3 moveDelta, float moveTime, int touchID)
	{
		mCOMWindowInteractive?.onTouchMove(touchPos, moveDelta, moveTime, touchID);
	}
	// 触点没有移动,此时触点是按下状态,且按下瞬间在窗口范围内
	public virtual void onTouchStay(Vector3 touchPos, int touchID)			{ mCOMWindowInteractive?.onTouchStay(touchPos, touchID); }
	// 鼠标在屏幕上抬起
	public virtual void onScreenTouchUp(Vector3 touchPos, int touchID)		{ mCOMWindowInteractive?.onScreenTouchUp(touchPos, touchID); }
	// 鼠标在屏幕上按下
	public virtual void onScreenTouchDown(Vector3 touchPos, int touchID)	{ mCOMWindowInteractive?.onScreenTouchDown(touchPos, touchID); }
	// 有物体拖动到了当前窗口上
	public virtual void onReceiveDrag(IMouseEventCollect dragObj, Vector3 touchPos, ref bool continueEvent)
	{
		mCOMWindowInteractive?.onReceiveDrag(dragObj, touchPos, ref continueEvent);
	}
	// 有物体拖动到了当前窗口上
	public virtual void onDragHovered(IMouseEventCollect dragObj, Vector3 touchPos, bool hover)
	{
		mCOMWindowInteractive?.onDragHovered(dragObj, touchPos, hover);
	}
	// 判断屏幕坐标是否在当前UI节点矩形范围内
	// screenPos是以屏幕左下角为原点的屏幕坐标
	public bool isScreenPosInRect(Vector2 screenPos)
	{
		if (mRectTransform == null || !isActiveInHierarchy())
		{
			return false;
		}
		return RectTransformUtility.RectangleContainsScreenPoint(mRectTransform, screenPos, getUICamera());
	}
	// 界面已经按最终深度顺序显式调用SetSiblingIndex时,不应该再通过Transform.GetChild+字典查询
	// 把同一批子节点重新同步一次。orderedPrefix就是已经被移动到父节点最前面的最终顺序,其余未参与排序的子节点
	// 保持原有相对顺序即可。这样后续refreshUIDepth可以直接遍历mChildList,避免节点多时根节点单次sortChild达到10~20ms。
	public void syncChildOrderPrefix(List<myUGUIObject> orderedPrefix)
	{
		if (mChildList.count() <= 1)
		{
			mChildOrderSorted = true;
			return;
		}
		using var a = new HashSetScope<myUGUIObject>(out var prefixSet);
		using var b = new ListScope<myUGUIObject>(out var orderedList);
		foreach (myUGUIObject child in orderedPrefix.safe())
		{
			if (child != null && child.mParent == this && prefixSet.Add(child))
			{
				orderedList.Add(child);
			}
		}
		foreach (myUGUIObject child in mChildList)
		{
			orderedList.addIf(child, child != null && !prefixSet.Contains(child));
		}
		if (orderedList.Count == mChildList.Count)
		{
			mChildList.setRange(orderedList);
			mChildOrderSorted = true;
		}
		else
		{
			// 理论上不会发生;若父子关系正在异步变化,回退下一次正常sortChild以保证正确性。
			mChildOrderSorted = false;
		}
	}
	public void sortChild()
	{
		if (mChildOrderSorted || mChildList.count() <= 1)
		{
			return;
		}
		mChildOrderSorted = true;

		// refreshUIDepth之前经常已经通过SetSiblingIndex确定了真实Transform顺序。
		// 旧实现再次quickSort所有myUGUIObject,比较器每次都会跨C#/Unity边界调用GetSiblingIndex。
		// 怪物密集区AvatarRoot只有一次SortCalls也能耗5~10ms。若直接子节点全部有UI包装,
		// 按Transform当前顺序做O(N)同步即可,语义与按SiblingIndex排序完全一致。
		int childCount = mTransform != null ? mTransform.childCount : 0;
		if (mLayout != null && childCount == mChildList.Count)
		{
			// 不能一边校验一边覆盖mChildList: 若中途发现未包装节点再回退quickSort,
			// 已被部分覆盖的列表可能出现重复/丢元素。先放到池化临时列表,全部校验成功后一次替换。
			using var a = new ListScope<myUGUIObject>(out var orderedChildList);
			bool allWrapped = true;
			for (int i = 0; i < childCount; ++i)
			{
				myUGUIObject child = mLayout.getUIObject(mTransform.GetChild(i).gameObject);
				if (child == null || child.getParent() != this)
				{
					allWrapped = false;
					break;
				}
				orderedChildList.Add(child);
			}
			if (allWrapped)
			{
				mChildList.setRange(orderedChildList);
				return;
			}
		}

		// 存在未包装的直接Transform时回退原逻辑,保证兼容。
		quickSort(mChildList, mCompareSiblingIndex);
	}
	// registeEvent,这些函数只是用于简化注册碰撞体的操作
	public void registeCollider(Action clickCallback, Action preClick, bool passRay = false)
	{
		mGlobalTouchSystem.registeCollider(this, null);
		setClickCallback(clickCallback);
		setPreClickCallback(preClick);
		setPassRay(passRay);
		setNeedUpdate(true);
	}
	// 用于接收GlobalTouchSystem处理的输入事件
	public void registeCollider(Action clickCallback, BoolCallback hoverCallback, BoolCallback pressCallback, bool passRay)
	{
		mGlobalTouchSystem.registeCollider(this, null);
		setObjectCallback(clickCallback, hoverCallback, pressCallback);
		setPassRay(passRay);
		// 由碰撞体的窗口都需要启用更新,以便可以保证窗口大小与碰撞体大小一致
		setNeedUpdate(true);
	}
	public void registeCollider(Action clickCallback, BoolCallback hoverCallback, BoolCallback pressCallback, GameCamera camera)
	{
		mGlobalTouchSystem.registeCollider(this, camera);
		setObjectCallback(clickCallback, hoverCallback, pressCallback);
		setPassRay(false);
		setNeedUpdate(true);
	}
	public void registeCollider(Action clickCallback, BoolCallback hoverCallback, BoolCallback pressCallback)
	{
		mGlobalTouchSystem.registeCollider(this, null);
		setObjectCallback(clickCallback, hoverCallback, pressCallback);
		setPassRay(false);
		setNeedUpdate(true);
	}
	public void registeCollider(Action clickCallback, bool passRay)
	{
		mGlobalTouchSystem.registeCollider(this, null);
		setClickCallback(clickCallback);
		setPassRay(passRay);
		setNeedUpdate(true);
	}
	public void registeCollider(Vector3Callback clickCallback, bool passRay)
	{
		mGlobalTouchSystem.registeCollider(this, null);
		setClickDetailCallback(clickCallback);
		setPassRay(passRay);
		setNeedUpdate(true);
	}
	public void registeCollider(Action clickCallback, int clickSound)
	{
		mGlobalTouchSystem.registeCollider(this, null);
		setClickCallback(clickCallback);
		setPassRay(false);
		setNeedUpdate(true);
		setClickSound(clickSound);
	}
	public void registeCollider(Action clickCallback, bool passRay, int clickSound)
	{
		mGlobalTouchSystem.registeCollider(this, null);
		setClickCallback(clickCallback);
		setPassRay(passRay);
		setNeedUpdate(true);
		setClickSound(clickSound);
	}
	public void registeCollider(Vector3Callback clickCallback, int clickSound)
	{
		mGlobalTouchSystem.registeCollider(this, null);
		setClickDetailCallback(clickCallback);
		setPassRay(false);
		setNeedUpdate(true);
		setClickSound(clickSound);
	}
	public void registeCollider(Action clickCallback)
	{
		mGlobalTouchSystem.registeCollider(this, null);
		setClickCallback(clickCallback);
		setPassRay(false);
		setNeedUpdate(true);
	}
	public void registeCollider(Action clickCallback, GameCamera camera)
	{
		mGlobalTouchSystem.registeCollider(this, camera);
		setClickCallback(clickCallback);
		setPassRay(false);
		setNeedUpdate(true);
	}
	public void registeCollider(Vector3Callback clickCallback)
	{
		mGlobalTouchSystem.registeCollider(this, null);
		setClickDetailCallback(clickCallback);
		setPassRay(false);
		setNeedUpdate(true);
	}
	public void registeCollider(Vector3Callback clickCallback, GameCamera camera)
	{
		setClickDetailCallback(clickCallback);
		mGlobalTouchSystem.registeCollider(this, camera);
		setPassRay(false);
		setNeedUpdate(true);
	}
	public void registeCollider(bool passRay)
	{
		mGlobalTouchSystem.registeCollider(this, null);
		setPassRay(passRay);
		setNeedUpdate(true);
	}
	public void registeCollider()
	{
		mGlobalTouchSystem.registeCollider(this, null);
		setPassRay(false);
		setNeedUpdate(true);
	}
	public void unregisteCollider()
	{
		mGlobalTouchSystem?.unregisteCollider(this);
	}
	//------------------------------------------------------------------------------------------------------------------------------
	protected override void notifyLocalPositionChanged(Vector3 pos)
	{
		if (mMouseCastWindowCountInTree > 0)
		{
			mGlobalTouchSystem?.notifyWindowChanged();
		}
		if (mPositionModifyCallback != null)
		{
			base.notifyLocalPositionChanged(pos);
		}
	}
	protected override void notifyActiveChanged()
	{
		notifyMouseCastTransformChanged();
		// 维护真正可更新的ActiveUpdateList。父节点Active变化会影响整棵子树,
		// 由GameLayout在状态变化时一次性同步,避免每帧逐个查询GameObject.activeInHierarchy。
		mLayout?.notifyUIObjectActiveChanged(this);
	}
	protected override void notifyColliderChanged() { notifyMouseCastTransformChanged(); }
	protected void notifyMouseCastTransformChanged()
	{
		if (mMouseCastWindowCountInTree > 0)
		{
			mGlobalTouchSystem?.notifyWindowChanged();
		}
	}
	protected void modifyMouseCastWindowCountToRoot(int delta)
	{
		for (myUGUIObject cur = this; cur != null; cur = cur.mParent)
		{
			// 子树首次注册交互窗口时才需要监听变换。
			if (delta > 0 && !cur.mMouseCastTransformCallbackRegisted)
			{
				cur.mMouseCastTransformCallbackRegisted = true;
				cur.addRotationModifyCallback(cur.notifyMouseCastTransformChanged);
				cur.addScaleModifyCallback(cur.notifyMouseCastTransformChanged);
			}
			cur.mMouseCastWindowCountInTree += delta;
			if (cur.mMouseCastWindowCountInTree < 0)
			{
				logError("MouseCast窗口计数异常,name:" + cur.getName() + ", count:" + cur.mMouseCastWindowCountInTree);
				cur.mMouseCastWindowCountInTree = 0;
			}
		}
	}
	protected static int compareZDecending(Transform a, Transform b) { return (int)sign(b.localPosition.z - a.localPosition.z); }
	protected void ensureColliderSize()
	{
		// 确保RectTransform和BoxCollider一样大
		mCOMWindowCollider?.setColliderSize(generateColliderSize());
	}
	protected virtual Vector2 generateColliderSize()
	{
		return mRectTransform != null ? mRectTransform.rect.size : Vector2.zero;
	}
	protected COMWindowUGUIInteractive getCOMUGUIInteractive()
	{
		return mCOMWindowUGUIInteractive ??= addComponent<COMWindowUGUIInteractive>(true);
	}
	protected void addChild(myUGUIObject child, bool refreshDepth)
	{
		mChildList ??= new();
		if (!mChildList.addUnique(child))
		{
			return;
		}
		mChildOrderSorted = false;
		if (refreshDepth)
		{
			mLayout.refreshUIDepth(this, false);
		}
	}
	protected static int compareSiblingIndex(myUGUIObject child0, myUGUIObject child1)
	{
		return sign(child0.getTransform().GetSiblingIndex() - child1.getTransform().GetSiblingIndex());
	}
	protected ComponentInteractive getCOMInteractive()
	{
		return mCOMWindowInteractive ??= addComponent<ComponentInteractive>(true);
	}
	protected COMWindowCollider getCOMCollider()
	{
		return mCOMWindowCollider ??= addComponent<COMWindowCollider>(true);
	}
	protected void setObjectCallback(Action clickCallback, BoolCallback hoverCallback, BoolCallback pressCallback)
	{
		setClickCallback(clickCallback);
		setPressCallback(pressCallback);
		setHoverCallback(hoverCallback);
	}
}