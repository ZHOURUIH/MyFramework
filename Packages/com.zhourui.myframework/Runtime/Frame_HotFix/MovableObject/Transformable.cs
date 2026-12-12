using UnityEngine;
using System;
using System.Collections.Generic;
using static MathUtility;
using static UnityUtility;

// 可变换的物体,2D和3D物体都是可变换,也就是都会包含一个Transform
public class Transformable : ComponentOwner, ITransformable
{
	protected Transform mTransform;						// 变换组件
	protected GameObject mObject;						// 物体节点
	protected List<Action> mPositionModifyCallback;		// 使用注册回调的方式来代替虚函数重写
	protected List<Action> mRotationModifyCallback;		// 使用注册回调的方式来代替虚函数重写
	protected List<Action> mScaleModifyCallback;		// 使用注册回调的方式来代替虚函数重写
	protected List<Action> mWorldScaleModifyCallback;   // 使用注册回调的方式来代替虚函数重写
	protected Vector3 mLastWorldScale;                  // 上一次设置的世界缩放值
	protected bool mNeedUpdate = true;					// 是否启用更新,与Active共同控制是否执行更新
	protected bool mActive;								// 缓存的GameObject.activeSelf状态,用于避免频繁访问activeSelf属性
	public override void resetProperty()
	{
		base.resetProperty();
		mTransform = null;
		mObject = null;
		mPositionModifyCallback?.Clear();
		mRotationModifyCallback?.Clear();
		mScaleModifyCallback?.Clear();
		mWorldScaleModifyCallback?.Clear();
		mLastWorldScale = Vector3.zero;
		mNeedUpdate = true;
		mActive = false;
	}
	public override void update(float elapsedTime)
	{
		base.update(elapsedTime);
		// 检测世界缩放值是否有变化
		if (mWorldScaleModifyCallback?.Count > 0)
		{
			Vector3 worldScale = getWorldScale();
			if (!mLastWorldScale.isEqual(worldScale))
			{
				foreach (Action item in mWorldScaleModifyCallback)
				{
					item?.Invoke();
				}
				mLastWorldScale = worldScale;
			}
		}
	}
	protected virtual void notifyActiveChanged() { }
	protected virtual void notifyColliderChanged() { }
	public virtual void setObject(GameObject obj)
	{
		mObject = obj;
		if (mObject != null)
		{
			mTransform = mObject.transform;
			if (mName.isEmpty())
			{
				mName = mObject.name;
			}
			else if (mObject.name != mName)
			{
				mObject.name = mName;
			}
			mActive = mObject.activeSelf;
			mLastWorldScale = getWorldScale();
		}
		else
		{
			mTransform = null;
			mActive = false;
		}
	}
	public override bool setActive(bool active)
	{
		if (active == mActive)
		{
			return active;
		}
		if (mObject != null)
		{
			using var a = new ProfilerScope("active object");
			mObject.SetActive(active);
		}
		mActive = active;
		bool result = base.setActive(active);
		notifyActiveChanged();
		return result;
	}
	public void resetActive()
	{
		// 重新禁用再启用,可以重置状态
		mObject.SetActive(false);
		mObject.SetActive(true);
		mActive = true;
		notifyActiveChanged();
	}
	public void enableAllColliders(bool enable)
	{
		foreach (var collider in mObject.GetComponents<Collider>())
		{
			collider.enabled = enable;
		}
		notifyColliderChanged();
	}
	public Collider2D getCollider2DInChild()
	{
		return getUnityComponentInChild<Collider2D>(true);
	}
	public virtual Collider2D getCollider2D(bool addIfNotExist = false)
	{
		var collider = tryGetUnityComponent<Collider2D>();
		if (addIfNotExist && collider == null)
		{
			collider = getOrAddUnityComponent<BoxCollider2D>();
		}
		return collider;
	}
	// 返回第一个碰撞体,当前节点找不到,则会在子节点中寻找
	public Collider getColliderInChild() { return getUnityComponentInChild<Collider>(true); }
	// 返回第一个碰撞体,仅在当前节点中寻找,允许子类重写此函数,碰撞体可能不在当前节点,或者也不在此节点的子节点中
	public virtual Collider getCollider(bool addIfNotExist = false)
	{
		var collider = tryGetUnityComponent<Collider>();
		// 由于Collider无法直接添加到GameObject上,所以只能默认添加BoxCollider
		if (addIfNotExist && collider == null)
		{
			collider = getOrAddUnityComponent<BoxCollider>();
		}
		return collider;
	}
	public override void setName(string name)
	{
		base.setName(name);
		if (mObject != null && mObject.name != name)
		{
			mObject.name = name;
		}
	}
	public virtual bool raycastSelf(ref Ray ray, out RaycastHit hit, float maxDistance)
	{
		Collider collider = getCollider();
		if (collider == null)
		{
			hit = new();
			return false;
		}
		return collider.Raycast(ray, out hit, maxDistance);
	}
	public GameObject getGameObject() { return mObject; }
	public string getGameObjectPath() { return UnityUtility.getGameObjectPath(mObject); }
	public int getGameObjectInstanceID() { return getGameObjectID(mObject); }
	public bool isUnityComponentEnabled<T>() where T : Behaviour
	{
		T com = tryGetUnityComponent<T>();
		return com != null && com.enabled;
	}
	public void enableUnityComponent<T>(bool enable) where T : Behaviour
	{
		T com = tryGetUnityComponent<T>();
		if (com != null)
		{
			com.enabled = enable;
		}
	}
	public T tryGetUnityComponent<T>() where T : Component
	{
		if (mObject == null)
		{
			return null;
		}
		mObject.TryGetComponent(out T com);
		return com;
	}
	public bool tryGetUnityComponent<T>(out T com) where T : Component
	{
		if (mObject == null)
		{
			com = null;
			return false;
		}
		return mObject.TryGetComponent(out com);
	}
	public T getOrAddUnityComponent<T>() where T : Component
	{
		FrameBaseUtility.getOrAddComponent(mObject, out T com);
		return com;
	}
	// 从当前节点以及所有子节点中查找指定组件
	public void getUnityComponentsInChild<T>(bool includeInactive, List<T> list) where T : Component
	{
		if (mObject == null)
		{
			return;
		}
		mObject.GetComponentsInChildren(includeInactive, list);
	}
	// 从当前节点以及所有子节点中查找指定组件
	public T[] getUnityComponentsInChild<T>(bool includeInactive) where T : Component
	{
		if (mObject == null)
		{
			return null;
		}
		return mObject.GetComponentsInChildren<T>(includeInactive);
	}
	// 从当前节点以及所有子节点中查找指定组件,includeInactive默认为false
	public void getUnityComponentsInChild<T>(List<T> list) where T : Component
	{
		if (mObject == null)
		{
			return;
		}
		mObject.GetComponentsInChildren(list);
	}
	// 从当前节点以及所有子节点中查找指定组件,includeInactive默认为false
	public T[] getUnityComponentsInChild<T>() where T : Component
	{
		if (mObject == null)
		{
			return null;
		}
		return mObject.GetComponentsInChildren<T>();
	}
	// 从指定的子节点中查找指定组件
	public T getUnityComponentInChild<T>(string childName) where T : Component
	{
		GameObject go = FrameBaseUtility.findGameObject(childName, mObject);
		if (go == null)
		{
			return null;
		}
		go.TryGetComponent(out T com);
		return com;
	}
	// 从当前以及所有子节点中查找指定组件
	public T getUnityComponentInChild<T>(bool includeInactive = true) where T : Component
	{
		if (mObject == null)
		{
			return null;
		}
		return mObject.GetComponentInChildren<T>(includeInactive);
	}
	public GameObject getUnityObject() { return mObject; }
	public Transform getTransform() { return mTransform; }
	public Vector3 getLeft(bool ignoreY = false) { return ignoreY ? (-mTransform.right).resetY().normalize() : -mTransform.right; }
	public Vector3 getRight(bool ignoreY = false) { return ignoreY ? mTransform.right.resetY().normalize() : mTransform.right; }
	public Vector3 getBack(bool ignoreY = false) { return ignoreY ? (-mTransform.forward).resetY().normalize() : -mTransform.forward; }
	public Vector3 getForward(bool ignoreY = false) { return ignoreY ? mTransform.forward.resetY().normalize() : mTransform.forward; }
	public virtual bool isActive() { return mActive; }
	public virtual bool isActiveInHierarchy() { return mObject != null && mObject.activeInHierarchy; }
	public string getLayerName() { return LayerMask.LayerToName(mObject.layer); }
	public int getLayer() { return mObject.layer; }
	public virtual bool isNeedUpdate() { return mNeedUpdate; }
	public virtual void setNeedUpdate(bool enable) { mNeedUpdate = enable; }
	public void addPositionModifyCallback(Action callback) 
	{
		mPositionModifyCallback ??= new();
		mPositionModifyCallback.add(callback); 
	}
	public void removePositionModifyCallback(Action callback) { mPositionModifyCallback.Remove(callback); }
	public void addRotationModifyCallback(Action callback) 
	{
		mRotationModifyCallback ??= new();
		mRotationModifyCallback.add(callback); 
	}
	public void removeRotationModifyCallback(Action callback) { mRotationModifyCallback.Remove(callback); }
	public void addScaleModifyCallback(Action callback) 
	{
		mScaleModifyCallback ??= new();
		mScaleModifyCallback.add(callback); 
	}
	public void removeWorldScaleModifyCallback(Action callback) { mWorldScaleModifyCallback.Remove(callback); }
	public void addWorldScaleModifyCallback(Action callback) 
	{
		mWorldScaleModifyCallback ??= new();
		mWorldScaleModifyCallback.add(callback); 
	}
	public void removeScaleModifyCallback(Action callback) { mScaleModifyCallback.Remove(callback); }
	public Vector3 getPosition() { return mTransform.localPosition; }
	public Vector3 getRotation()
	{
		Vector3 vector3 = mTransform.localEulerAngles;
		vector3.z = vector3.z.adjustAngle180();
		return vector3;
	}
	public int getSiblingIndex() { return mTransform != null ? mTransform.GetSiblingIndex() : 0; }
	public int getChildCount() { return mTransform != null ? mTransform.childCount : 0; }
	public GameObject getChild(int index)
	{
		if (mTransform == null || index < 0 || index >= mTransform.childCount)
		{
			return null;
		}
		return mTransform.GetChild(index).gameObject;
	}
	public Vector3 getScale() { return mTransform != null ? mTransform.localScale : Vector3.zero; }
	public Vector3 getWorldPosition() { return mTransform != null ? mTransform.position : Vector3.zero; }
	public Vector3 getWorldScale() { return mTransform != null ? mTransform.lossyScale : Vector3.zero; }
	public Vector3 getWorldRotation() { return mTransform != null ? mTransform.rotation.eulerAngles : Vector3.zero; }
	public Vector3 getRotationRadian()
	{
		if (mTransform == null)
		{
			return Vector3.zero;
		}
		Vector3 vector3 = mTransform.localEulerAngles.toRadian();
		vector3.z = vector3.z.adjustRadian180();
		return vector3;
	}
	public Quaternion getRotationQuaternion() { return mTransform != null ? mTransform.localRotation : Quaternion.identity; }
	public Quaternion getWorldQuaternionRotation() { return mTransform != null ? mTransform.rotation : Quaternion.identity; }
	public void setPosition(Vector3 pos)
	{
		if (mTransform == null || mTransform.localPosition.isEqual(pos))
		{
			return;
		}
		applyPosition(pos);
	}
	// 由调用方独占位置并已判断变化的节点，无需再回读 Transform。
	public void setPositionDirect(Vector3 pos) { trySetPositionDirect(pos); }
	public bool trySetPositionDirect(Vector3 pos)
	{
		if (mTransform == null)
		{
			return false;
		}
		applyPosition(pos);
		return true;
	}
	private void applyPosition(Vector3 pos)
	{
		mTransform.localPosition = pos;
		notifyLocalPositionChanged(pos);
	}
	protected virtual void notifyLocalPositionChanged(Vector3 pos)
	{
		if (mPositionModifyCallback == null)
		{
			return;
		}
		if (mPositionModifyCallback.Count == 1)
		{
			mPositionModifyCallback[0]?.Invoke();
			return;
		}
		foreach (Action item in mPositionModifyCallback)
		{
			item?.Invoke();
		}
	}
	public void setScale(float scale)
	{
		setScale(new Vector3(scale, scale, scale));
	}
	public void setScale(Vector3 scale)
	{
		if (mTransform == null || mTransform.localScale.isEqual(scale))
		{
			return;
		}
		mTransform.localScale = scale;
		if (mScaleModifyCallback == null)
		{
			return;
		}
		foreach (Action item in mScaleModifyCallback)
		{
			item?.Invoke();
		}
	}
	// 角度制的欧拉角,分别是绕xyz轴的旋转角度
	public void setRotation(Vector3 rot)
	{
		if (mTransform == null || mTransform.localEulerAngles.isEqual(rot))
		{
			return;
		}
		mTransform.localEulerAngles = rot;
		foreach (Action item in mRotationModifyCallback.safe())
		{
			item?.Invoke();
		}
	}
	// 角度制的欧拉角,分别是绕xyz轴的旋转角度
	public void setRotation(Quaternion rot)
	{
		if (mTransform == null)
		{
			return;
		}
		mTransform.localRotation = rot;
		foreach (Action item in mRotationModifyCallback.safe())
		{
			item?.Invoke();
		}
	}
	public void setWorldPosition(Vector3 pos)
	{
		if (mTransform == null)
		{
			return;
		}
		mTransform.position = pos;
		notifyLocalPositionChanged(mTransform.localPosition);
	}
	public void setWorldRotation(Vector3 rot)
	{
		if (mTransform == null)
		{
			return;
		}
		mTransform.eulerAngles = rot;
		foreach (Action item in mRotationModifyCallback.safe())
		{
			item?.Invoke();
		}
	}
	public void setWorldRotation(Quaternion rot)
	{
		if (mTransform == null)
		{
			return;
		}
		mTransform.rotation = rot;
		foreach (Action item in mRotationModifyCallback.safe())
		{
			item?.Invoke();
		}
	}
	public void setWorldScale(Vector3 scale)
	{
		if (mTransform == null)
		{
			return;
		}
		if (mTransform.parent != null)
		{
			mTransform.localScale = scale.divide(mTransform.parent.lossyScale);
		}
		else
		{
			mTransform.localScale = scale;
		}
		foreach (Action item in mScaleModifyCallback.safe())
		{
			item?.Invoke();
		}
		foreach (Action item in mWorldScaleModifyCallback.safe())
		{
			item?.Invoke();
		}
	}
	public Vector3 localToWorld(Vector3 point) { return UnityUtility.localToWorld(mTransform, point); }
	public Vector3 worldToLocal(Vector3 point) { return UnityUtility.worldToLocal(mTransform, point); }
	public Vector3 localToWorldDirection(Vector3 direction) { return UnityUtility.localToWorldDirection(mTransform, direction); }
	public Vector3 worldToLocalDirection(Vector3 direction) { return UnityUtility.worldToLocalDirection(mTransform, direction); }
	public void setPositionX(float x) { setPosition(getPosition().replaceX(x)); }
	public void setPositionY(float y) { setPosition(getPosition().replaceY(y)); }
	public void setPositionZ(float z) { setPosition(getPosition().replaceZ(z)); }
	public void setRotationX(float rotX) { setRotation(mTransform.localEulerAngles.replaceX(rotX)); }
	public void setRotationY(float rotY) { setRotation(mTransform.localEulerAngles.replaceY(rotY)); }
	public void setRotationZ(float rotZ) { setRotation(mTransform.localEulerAngles.replaceZ(rotZ)); }
	public void setScaleX(float x) { setScale(mTransform.localScale.replaceX(x)); }
	public virtual void move(Vector3 moveDelta, Space space = Space.Self)
	{
		if (space == Space.Self)
		{
			moveDelta = moveDelta.rotate(getRotationQuaternion());
		}
		setPosition(getPosition() + moveDelta);
	}
	public void rotate(Vector3 rotation)
	{
		if (mTransform == null)
		{
			return;
		}
		mTransform.Rotate(rotation, Space.Self);
		foreach (Action item in mRotationModifyCallback.safe())
		{
			item?.Invoke();
		}
	}
	public void rotateWorld(Vector3 rotation)
	{
		if (mTransform == null)
		{
			return;
		}
		mTransform.Rotate(rotation, Space.World);
		foreach (Action item in mRotationModifyCallback.safe())
		{
			item?.Invoke();
		}
	}
	// 绕本地坐标系下某个轴原地旋转,angle为角度制
	public void rotateAround(Vector3 axis, float angle)
	{
		if (mTransform == null)
		{
			return;
		}
		mTransform.Rotate(axis, angle, Space.Self);
		foreach (Action item in mRotationModifyCallback.safe())
		{
			item?.Invoke();
		}
	}
	// 绕世界某条直线旋转
	public void rotateAround(Vector3 point, Vector3 axis, float angle)
	{
		if (mTransform == null)
		{
			return;
		}
		mTransform.RotateAround(point, axis, angle);
		notifyLocalPositionChanged(mTransform.localPosition);
		foreach (Action item in mRotationModifyCallback.safe())
		{
			item?.Invoke();
		}
	}
	public void rotateAroundWorld(Vector3 axis, float angle)
	{
		if (mTransform == null)
		{
			return;
		}
		mTransform.Rotate(axis, angle, Space.World);
		foreach (Action item in mRotationModifyCallback.safe())
		{
			item?.Invoke();
		}
	}
	public void lookAt(Vector3 direction)
	{
		if (direction.isZero())
		{
			return;
		}
		setRotation(getLookAtQuaternion(direction));
	}
	public void lookAtPoint(Vector3 point)
	{
		if (!point.isEqual(getPosition()))
		{
			setRotation(getLookAtQuaternion(point - getPosition()));
		}
	}
	public void yawPitch(float yaw, float pitch)
	{
		Vector3 curRot = getRotation();
		curRot.x += pitch;
		curRot.y += yaw;
		setRotation(curRot);
	}
	public void resetTransform()
	{
		if (mTransform == null)
		{
			return;
		}
		mTransform.localPosition = Vector3.zero;
		mTransform.localEulerAngles = Vector3.zero;
		mTransform.localScale = Vector3.one;
		notifyLocalPositionChanged(Vector3.zero);
		foreach (Action item in mRotationModifyCallback.safe())
		{
			item?.Invoke();
		}
		foreach (Action item in mScaleModifyCallback.safe())
		{
			item?.Invoke();
		}
	}
	public void setLayer(int layer)
	{
		if (mObject == null)
		{
			return;
		}
		mObject.layer = layer;
	}
	public void setParent(GameObject parent, bool resetTrans = true)
	{
		if (mTransform == null)
		{
			return;
		}
		Transform parentTrans = parent != null ? parent.transform : null;
		if (parentTrans != mTransform.parent)
		{
			mTransform.SetParent(parentTrans);
			if (resetTrans)
			{
				resetTransform();
			}
		}
	}
	public void copyObjectTransform(GameObject obj)
	{
		Transform objTrans = obj.transform;
		this.MOVE(objTrans.localPosition);
		this.ROTATE(objTrans.localEulerAngles);
		this.SCALE(objTrans.localScale);
	}
	public virtual bool isChildOf(IMouseEventCollect parent)
	{
		if (mTransform == null)
		{
			return false;
		}
		return parent is Transformable obj && mTransform.IsChildOf(obj.getTransform());
	}
	public virtual void setAlpha(float alpha)
	{
		using var a = new ListScope<Renderer>(out var renderers);
		getUnityComponentsInChild(true, renderers);
		foreach (Renderer renderer in renderers)
		{
			Material material = renderer.material;
			Color color = material.color;
			color.a = alpha;
			material.color = color;
		}
	}
	public virtual float getAlpha()
	{
		var renderer = tryGetUnityComponent<Renderer>();
		if (renderer == null)
		{
			return 1.0f;
		}
		return renderer.material.color.a;
	}
	public bool canUpdate() { return mNeedUpdate && mActive && isActiveInHierarchy(); }
}