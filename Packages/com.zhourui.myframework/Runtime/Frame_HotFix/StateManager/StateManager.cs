using System;
using System.Collections.Generic;
using static UnityUtility;
using static FrameUtility;

// 用作全局的状态管理,存储状态的类型相关信息
public class StateManager : FrameSystem
{
	internal sealed class GroupConflicts
	{
		public readonly HashSet<Type> mBlock = new();
		public readonly HashSet<Type> mRemove = new();
	}
	private readonly Dictionary<Type, GroupConflicts> mConflicts = new();
	protected Dictionary<GROUP_MUTEX, Type> mGroupMutexList = new();	// 根据枚举查找互斥关系的对象类型
	protected Dictionary<Type, List<Type>> mStateGroupList = new();		// 查找状态所在的所有组,key为状态类型,value为该状态所在的所有状态组
	protected Dictionary<Type, StateGroup> mGroupStateList = new();		// 状态组列表
	protected Dictionary<int, Type> mStateParamList = new();			// 状态参数类型列表
	protected Dictionary<int, Type> mStateTypeList = new();				// 状态类型列表
	public StateManager()
	{
		registeAllGroupMutex();
	}
	public override void destroy()
	{
		base.destroy();
		UN_CLASS_LIST(mGroupStateList);
	}
	public Type getStateType(int id) { return mStateTypeList.get(id); }
	public Type getParamType(int id) { return mStateParamList.get(id); }
	public Dictionary<Type, StateGroup> getGroupStateList() { return mGroupStateList; }
	public Dictionary<Type, List<Type>> getStateGroupList() { return mStateGroupList; }
	public List<Type> getGroupList(Type stateType) { return mStateGroupList.get(stateType); }
	public StateGroup getGroup(Type groupType) { return mGroupStateList.get(groupType); }
	public Type getGroupMutex(GROUP_MUTEX mutex) { return mGroupMutexList.get(mutex); }
	public void registeState(int id, Type stateType, Type paramType)
	{
		mStateTypeList.Add(id, stateType);
		mStateParamList.Add(id, paramType);
	}
	public void registeGroup(Type type, GROUP_MUTEX mutex = GROUP_MUTEX.COEXIST)
	{
		mGroupStateList.add(type, CLASS<StateGroup>(type)).setMutex(mutex);
	}
	public void assignGroup(Type groupType, Type state, bool mainState = false)
	{
		mConflicts.Clear();
		mStateGroupList.getOrAddNew(state).Add(groupType);
		if (!mGroupStateList.TryGetValue(groupType, out StateGroup group))
		{
			logError("找不到状态组,无法将状态指定到组中,状态组类型:" + groupType);
			return;
		}
		group.addState(state);
		if (mainState)
		{
			group.setMainState(state);
		}
	}
	public StateGroup getStateGroup(Type groupType) { return mGroupStateList.get(groupType); }
	// 互斥关系只由组配置和两个状态类型决定。首次使用时归并各组的限制。
	internal GroupConflicts getConflicts(Type type)
	{
		if (mConflicts.TryGetValue(type, out var conflicts))
		{
			return conflicts;
		}
		conflicts = new();
		mConflicts.Add(type, conflicts);
		if (!mStateGroupList.TryGetValue(type, out var groups))
		{
			return conflicts;
		}
		foreach (Type groupType in groups)
		{
			StateGroup group = mGroupStateList[groupType];
			foreach (Type other in group.mStateList)
			{
				if (other == type)
				{
					continue;
				}
				if (!group.allowKeepState(type, other))
				{
					conflicts.mRemove.Add(other);
				}
				if (!group.allowAddState(type, other))
				{
					conflicts.mBlock.Add(other);
				}
			}
		}
		return conflicts;
	}
	public bool allowKeepStateByGroup(Type newState, Type existState) { return !getConflicts(newState).mRemove.Contains(existState); }
	public bool allowAddStateByGroup(Type newState, Type existState) { return !getConflicts(newState).mBlock.Contains(existState); }
	public void registeGroupMutex(Type type, GROUP_MUTEX mutex)
	{
		mGroupMutexList.Add(mutex, type);
	}
	//------------------------------------------------------------------------------------------------------------------------------
	protected void registeAllGroupMutex()
	{
		registeGroupMutex(typeof(StateGroupMutexCoexist), GROUP_MUTEX.COEXIST);
		registeGroupMutex(typeof(StateGroupMutexRemoveOthers), GROUP_MUTEX.REMOVE_OTHERS);
		registeGroupMutex(typeof(StateGroupMutexNoNew), GROUP_MUTEX.NO_NEW);
		registeGroupMutex(typeof(StateGroupMutexMutexWithMain), GROUP_MUTEX.MUTEX_WITH_MAIN);
		registeGroupMutex(typeof(StateGroupMutexMutexWithMainOnly), GROUP_MUTEX.MUTEX_WITH_MAIN_ONLY);
		registeGroupMutex(typeof(StateGroupMutexMutexInverseMain), GROUP_MUTEX.MUTEX_INVERSE_MAIN);
	}
}