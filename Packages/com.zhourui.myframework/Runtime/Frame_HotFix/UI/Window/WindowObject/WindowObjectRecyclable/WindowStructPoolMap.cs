using System;
using System.Collections.Generic;
using UnityEngine;
using static UnityUtility;
using static FrameUtility;
using static FrameBaseUtility;

// 可通过Key索引的复杂窗口对象池
[CommonWindowPool]
public class WindowStructPoolMap<Key, T> : WindowStructPoolBase where T : WindowObjectBase, IRecyclableUI
{
	protected Dictionary<Key, T> mUsedItemList = new(); // 正在使用的列表
	protected Stack<T> mUnusedItemList = new();         // 未使用列表
	private List<myUGUIObject> mCanvasList; // 按创建顺序分组的展示节点
	public WindowStructPoolMap(IWindowObjectOwner parent) : base(parent) { }
	public override void destroy()
	{
		base.destroy();
		unuseAll();
		foreach (T item in mUnusedItemList)
		{
			item.destroy();
		}
		mUnusedItemList.Clear();
		if (mCanvasList != null)
		{
			foreach (var canvas in mCanvasList)
			{
				LayoutScript.destroyObject(canvas);
			}
			mCanvasList.Clear();
		}
	}
	public override void init()
	{
		base.init();
		init(mTemplate.getParent(), typeof(T), true);
	}
	public void For(Action<KeyValuePair<Key, T>> action)
	{
		mUsedItemList.For(action);
	}
	public bool hasKey(Key key) { return mUsedItemList.ContainsKey(key); }
	public T getItem(Key key) { return mUsedItemList.get(key); }
	public Dictionary<Key, T> getUsedList() { return mUsedItemList; }
	public T newItem(Key key) { return newItem(mItemParent, key); }
	// 固定层级的展示窗口按顺序分批，复用时仍留在原来的分组中。
	public T newItemInCanvas(Key key, int capacity, myUGUIObject root = null)
	{
		root ??= mItemParent;
		if (mNewItemMoveToLast || capacity <= 0 || !mInited)
		{
			return newItem(root, key);
		}
		myUGUIObject previous = null;
		if (mUnusedItemList.Count > 0 && mUnusedItemList.Peek() is WindowRecyclableUGUI item)
		{
			previous = item.getRoot().getParent();
			if (previous?.getParent() == root && mCanvasList?.Contains(previous) == true)
			{
				return newItem(previous, key);
			}
		}
		mCanvasList ??= new();
		myUGUIObject parent = mCanvasList.Count > 0 ? mCanvasList[^1] : null;
		// 其他窗口插入后开始新的一批，避免改变原有的前后遮挡关系。
		if (parent == null || parent.getParent() != root || parent.getChildCount() >= capacity ||
			parent.getSibling() != root.getChildCount() - 1)
		{
			GameObject go = new(mPreName + "Canvas", typeof(RectTransform), typeof(Canvas));
			setNormalProperty(go, root.getGameObject());
			go.layer = root.getGameObject().layer;
			mScript.newObject(out parent, root, go);
			RectTransform rect = parent.getRectTransform();
			rect.pivot = root.getRectTransform().pivot;
			rect.anchorMin = Vector2.zero;
			rect.anchorMax = Vector2.one;
			rect.sizeDelta = Vector2.zero;
			rect.anchoredPosition3D = Vector3.zero;
			mCanvasList.Add(parent);
		}
		T result = newItem(parent, key);
		if (previous != null && previous.getChildCount() == 0 && mCanvasList.Remove(previous))
		{
			LayoutScript.destroyObject(previous);
		}
		return result;
	}
	// 因为添加窗口可能会影响所有窗口的深度值,所以如果有需求,需要在完成添加窗口以后手动调用对象池的refreshUIDepth()来刷新深度
	// 如果是调用了自动排列函数,则会在排列函数中自动调用刷新深度,无需再手动调用
	public T newItem(myUGUIObject parent, Key key)
	{
		if (!mInited)
		{
			logError("还未执行初始化,不能newItem");
			return null;
		}
		T item;
		if (mUnusedItemList.Count > 0)
		{
			item = mUnusedItemList.Pop();
			item.setParent(parent, false);
		}
		else
		{
			item = createInstance<T>(mObjectType, this);
			item.assignWindow(parent, mTemplate, isEditor() ? mPreName + makeID() : mPreName);
			item.init();
			item.postInit();
		}
		item.setAssignID(++mAssignIDSeed);
		item.reset();
		item.setActive(true);
		if (mNewItemMoveToLast)
		{
			item.setAsLastSibling(false);
		}
		return mUsedItemList.add(key, item);
	}
	public override void unuseAll()
	{
		foreach (var item in mUsedItemList)
		{
			T value = item.Value;
			value.recycle();
			value.setActive(false);
			mUnusedItemList.Push(value);
		}
		mUsedItemList.Clear();
	}
	public bool unuseItem(Key key, bool showError = true)
	{
		if (key == null)
		{
			return false;
		}
		if (!mUsedItemList.Remove(key, out T item))
		{
			if (showError)
			{
				logError("此窗口物体不属于当前窗口物体池,无法回收,key:" + key + ", type:" + typeof(T));
			}
			return false;
		}
		item.recycle();
		item.setActive(false);
		mUnusedItemList.Push(item);
		return true;
	}
	public override int getInUseCount() { return mUsedItemList.count(); }
}