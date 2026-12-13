using System;
using System.Collections.Generic;
using static UnityUtility;
using static FrameUtility;
using static FrameBaseHotFix;
using static MathUtility;

// 角色状态机组件,用于处理角色状态切换的内部逻辑
public class COMCharacterStateMachine : GameComponent
{
	protected SafeDictionary<Type, SafeList<CharacterState>> mStateTypeList = new();	// 以状态类型为索引的状态列表
	protected Dictionary<long, CharacterState> mStateMap = new();                       // 以状态唯一ID为索引的列表,只用来根据ID查找状态
	private readonly List<CharacterState> mStateTickList = new();	// 只存储需要更新的状态
	private CharacterState mLastState; // 仅在它是唯一剩余状态时直接使用
	private bool mTicking;
	private readonly List<CharacterState> mTickSnapshot = new();	// 多个状态同时更新时保留本轮快照
	protected Action mStateChangedCallback;												// 当状态改变时的回调,新增或者删除
	protected Character mCharacter;														// 状态机所属角色
	public override void init(ComponentOwner owner)
	{
		base.init(owner);
		mCharacter = owner as Character;
	}
	public override void resetProperty()
	{
		base.resetProperty();
		mStateTypeList.clear();
		mStateMap.Clear();
		mStateTickList.Clear();
		mLastState = null;
		mTickSnapshot.Clear();
		mTicking = false;
		mStateChangedCallback = null;
		mCharacter = null;
	}
	public void clearState()
	{
		// 先退出所有状态
		foreach (var item in mStateTypeList)
		{
			foreach (CharacterState state in item.Value)
			{
				leaveStateInternal(state, true, true);
			}
		}
		mStateTypeList.clear();
		mStateMap.Clear();
		mStateTickList.Clear();
		mLastState = null;
		mTickSnapshot.Clear();
	}
	public override void destroy()
	{
		clearState();
		base.destroy();
	}
	public override void update(float elapsedTime)
	{
		base.update(elapsedTime);
		if (mStateTickList.Count > 0)
		{
			tickStates(elapsedTime, false);
		}
	}
	public override void fixedUpdate(float elapsedTime)
	{
		base.fixedUpdate(elapsedTime);
		if (mStateTickList.Count > 0)
		{
			tickStates(elapsedTime, true);
		}
	}
	private void tickStates(float elapsedTime, bool fixedTick)
	{
		// 单个状态用局部引用即可。多个状态在更新期间可能被移除或唤醒，新状态从下一轮开始更新。
		if (mStateTickList.Count == 1)
		{
			updateState(mStateTickList[0], elapsedTime, fixedTick);
			return;
		}
		if (mTicking)
		{
			return;
		}
		mTicking = true;
		try
		{
			if (mStateTickList.Count == 2)
			{
				CharacterState second = mStateTickList[1];
				updateState(mStateTickList[0], elapsedTime, fixedTick);
				updateState(second, elapsedTime, fixedTick);
				return;
			}
			mTickSnapshot.AddRange(mStateTickList);
			for (int i = 0; i < mTickSnapshot.Count; ++i)
			{
				updateState(mTickSnapshot[i], elapsedTime, fixedTick);
			}
		}
		finally
		{
			mTicking = false;
			mTickSnapshot.Clear();
		}
	}
	private void updateState(CharacterState state, float elapsedTime, bool fixedTick)
	{
		if (mHasDestroy || !state.beginTick(mStateTickList))
		{
			return;
		}
		if (fixedTick)
		{
			state.fixedUpdate(elapsedTime);
		}
		else
		{
			state.update(state.isIgnoreTimeScale() ? mGameFrameworkHotFix.getUnscaledTime() : elapsedTime);
		}
	}
	public T addStateIfNotExist<T>() where T : CharacterState
	{
		Type type = typeof(T);
		if (hasState(type))
		{
			return null;
		}
		return addState(type, null, 0) as T;
	}
	public T addStateIfNotExist<T>(StateParam param) where T : CharacterState
	{
		Type type = typeof(T);
		if (hasState(type))
		{
			return null;
		}
		return addState(type, param, 0) as T;
	}
	public CharacterState addStateIfNotExist(Type type, StateParam param, long id)
	{
		if (hasState(type))
		{
			return null;
		}
		return addState(type, param, id);
	}
	public T addState<T>() where T : CharacterState
	{
		return addState(typeof(T), null, 0) as T;
	}
	public T addState<T>(StateParam param) where T : CharacterState
	{
		return addState(typeof(T), param, 0) as T;
	}
	public T addState<T>(StateParam param, long id) where T : CharacterState
	{
		return addState(typeof(T), param, id) as T;
	}
    public CharacterState addState(Type type)
    {
        return addState(type, null, 0);
    }
    public CharacterState addState(Type type, StateParam param)
	{
		return addState(type, param, 0);
	}
    public CharacterState addState(Type type, StateParam param, long id)
	{
		if (id > 0 && mStateMap.ContainsKey(id))
		{
			logWarning("不能重复添加状态,type:" + type + ", id:" + id + ", character:" + mComponentOwner.getName());
			return null;
		}
		CharacterState state = createState(type, param, id);
		state.setCharacter(mCharacter);

		float stateTime = -1.0f;
		if (param != null)
		{
			stateTime = param.mBuffTime;
		}
		if (stateTime >= 0.0f)
		{
			state.setStateMaxTime(stateTime);
			// 如果时间是0,则不再调整时间,因为会立即移除掉
			if (stateTime > 0.0f)
			{
				state.setStateTime(stateTime + (float)(DateTime.Now - mGameFrameworkHotFix.getFrameStartTime()).TotalSeconds);
			}
			else
			{
				state.setStateTime(stateTime);
			}
		}
		if (!canAddState(state, type))
		{
			destroyState(state);
			return null;
		}

		// 空状态机可能保留已移除状态的类型索引，无需再查互斥关系。
		CharacterState existState = null;
		// canEnter 可能改变状态机，重新读取当前唯一状态。不同类型只需处理组互斥。
		Type currentType = mStateMap.Count == 1 ? mLastState?.GetType() : null;
		if (currentType != null && currentType != type)
		{
			if (mLastState.isActive() && !mStateManager.allowKeepStateByGroup(type, currentType))
			{
				removeState(mLastState, true);
			}
		}
		else if (mStateMap.Count > 0)
		{
			// 移除自身不可共存的状态
			existState = getFirstState(type);
			if (existState != null)
			{
				mutexWithExistState(state, existState, out CharacterState needRemoveState);
				if (needRemoveState != null)
				{
					removeState(needRemoveState, true);
					if (existState == needRemoveState)
					{
						existState = null;
					}
				}
			}

			var conflicts = mStateManager.getConflicts(type).mRemove;
			if (conflicts.Count > 0)
			{
				removeConflicts(conflicts);
			}
		}

		// 移除完状态以后,如果是叠加层数的buff,则需要通知当前buff有新的相同buff添加
		if (existState != null && existState.getMutexType() == STATE_MUTEX.OVERLAP_LAYER)
		{
			existState.addSameState(state);
			// 因为没有调用enter,所以只需要直接销毁
			destroyState(state);
			return null;
		}

		// 进入状态
		state.enter();
		state.setJustEnter(true);
		state.setParam(null);

		// 如果没有持续时间,则只执行一个enter,不存储起来
		if (state.getStateTime().isZero())
		{
			leaveStateInternal(state, false, false);
			return null;
		}

		// 添加到状态列表
		addStateToList(state);

		mStateChangedCallback?.Invoke();
		return state;
	}
	public bool removeFirstState<T>(bool isBreak, string param = null) where T : CharacterState
	{
		return removeState(getFirstState(typeof(T)), isBreak, param);
	}
	// 移除第一个指定类型的状态,isBreak表示是否是因为与要添加的状态冲突,所以才移除的状态
	public bool removeFirstState(Type type, bool isBreak, string param = null)
	{
		return removeState(getFirstState(type), isBreak, param);
	}
	// isBreak表示是否是因为与要添加的状态冲突,所以才移除的状态
	public bool removeState(CharacterState state, bool isBreak, string param = null)
	{
		if (state == null || !state.isActive())
		{
			return false;
		}
		// 从状态列表中移除
		if (!removeStateFromList(state))
		{
			return false;
		}
		leaveStateInternal(state, isBreak, false, param);
		return true;
	}
	// 移除一个状态组中的所有状态
	public void removeStateInGroup(Type group, bool isBreak, string param)
	{
		using var a = new ListScope<CharacterState>(out var tempList);
		foreach (var item in mStateTypeList)
		{
			if (mStateManager.getGroupList(item.Key).contains(group))
			{
				tempList.AddRange(item.Value.getMainList());
			}
		}
		foreach (CharacterState item in tempList)
		{
			removeState(item, isBreak, param);
		}
	}
	public SafeDictionary<Type, SafeList<CharacterState>> getStateList() { return mStateTypeList; }
	public CharacterState getState(long instanceID) { return mStateMap.get(instanceID); }
	public SafeList<CharacterState> getState(Type type) { return mStateTypeList.get(type); }
	public SafeList<CharacterState> getState<T>() where T : CharacterState { return mStateTypeList.get(typeof(T)); }
	public T getFirstState<T>() where T : CharacterState { return getFirstState(typeof(T)) as T; }
	public CharacterState getFirstState(Type type)
	{
		if (mStateMap.Count == 1 && mLastState != null)
		{
			return mLastState.GetType() == type && mLastState.isActive() ? mLastState : null;
		}
		if (!mStateTypeList.getMainList().TryGetValue(type, out var states))
		{
			return null;
		}
		var list = states.getMainList();
		for (int i = 0; i < list.Count; ++i)
		{
			CharacterState item = list[i];
			if (item.isActive())
			{
				return item;
			}
		}
		return null;
	}
	public CharacterState getFirstGroupState(Type groupType)
	{
		foreach (Type item in (mStateManager.getGroup(groupType)?.mStateList).safe())
		{
			var curStateList = getState(item);
			if (curStateList != null && !curStateList.getMainList().isEmpty())
			{
				return curStateList.getMainList()[0];
			}
		}
		return null;
	}
	public void getGroupState(Type groupType, List<CharacterState> stateList)
	{
		foreach (Type item in (mStateManager.getGroup(groupType)?.mStateList).safe())
		{
			stateList.AddRange((getState(item)?.getMainList()).safe());
		}
	}
	// 是否拥有该组的任意一个状态
	public bool hasStateGroup<T>() where T : StateGroup { return hasStateGroup(typeof(T)); }
	public bool hasStateGroup(Type group)
	{
		if (mStateMap.Count == 0 || mStateManager.getGroup(group) is not StateGroup stateGroup)
		{
			return false;
		}
		if (mStateMap.Count == 1 && mLastState != null)
		{
			return stateGroup.hasState(mLastState.GetType());
		}
		foreach (var item in mStateMap)
		{
			if (stateGroup.hasState(item.Value.GetType()))
			{
				return true;
			}
		}
		return false;
	}
	public bool hasState<T>() where T : CharacterState { return getFirstState(typeof(T)) != null; }
	public bool hasState(Type state) { return getFirstState(state) != null; }
	public void setStateChangedCallback(Action callback) { mStateChangedCallback = callback; }
	//------------------------------------------------------------------------------------------------------------------------------
	protected void leaveStateInternal(CharacterState state, bool isBreak, bool willDestroy, string param = null)
	{
		// 为了避免在一个状态中移除了其他状态,被移除的状态还可能继续更新的问题
		// 因为状态更新列表在遍历过程中是不会改变的,所以只能通过是否激活来准确判断状态是否有效
		state.setActive(false);
		// 通知即将移除此状态
		state.callWillRemoveCallback();
		state.leave(isBreak, willDestroy, param);
		// 销毁状态
		destroyState(state);

		mStateChangedCallback?.Invoke();
	}
	protected static CharacterState createState(Type type, StateParam param, long id = 0)
	{
		// 用对象池的方式创建状态对象
		var state = CLASS<CharacterState>(type);
		state.setParam(param);
		state.setID(id == 0 ? generateGUID() : id);
		return state;
	}
	protected void destroyState(CharacterState state)
	{
		UN_CLASS(ref state);
	}
	protected bool canAddState(CharacterState state) { return canAddState(state, state.GetType()); }
	private bool canAddState(CharacterState state, Type stateType)
	{
		if (mStateMap.Count == 0)
		{
			return state.canEnter();
		}
		// 同类型由自身互斥规则处理，状态组只记录不同类型之间的限制。
		if (mStateMap.Count == 1 && mLastState != null)
		{
			CharacterState current = mLastState;
			if (!current.isActive())
			{
				return state.canEnter();
			}
			Type type = current.GetType();
			bool allowed = type == stateType ? mutexWithExistState(state, current, out _) :
				mStateManager.allowAddStateByGroup(stateType, type);
			return allowed && state.canEnter();
		}
		if (getFirstState(stateType) is CharacterState existing && !mutexWithExistState(state, existing, out _))
		{
			return false;
		}
		var blocked = mStateManager.getConflicts(stateType).mBlock;
		if (blocked.Count > 0)
		{
			foreach (var item in mStateMap)
			{
				if (item.Value.isActive() && blocked.Contains(item.Value.GetType()))
				{
					return false;
				}
			}
		}
		return state.canEnter();
	}
	// 保持原来的类型和状态顺序，收集完再触发退出回调。单个冲突不申请临时列表。
	private void removeConflicts(HashSet<Type> conflicts)
	{
		if (mStateMap.Count == 1 && mLastState != null)
		{
			if (mLastState.isActive() && conflicts.Contains(mLastState.GetType()))
			{
				removeState(mLastState, true);
			}
			return;
		}
		CharacterState first = null;
		List<CharacterState> others = null;
		foreach (var item in mStateTypeList.getMainList())
		{
			if (item.Value.count() == 0 || !conflicts.Contains(item.Key))
			{
				continue;
			}
			foreach (var state in item.Value.getMainList())
			{
				if (!state.isActive())
				{
					continue;
				}
				if (first == null)
				{
					first = state;
				}
				else
				{
					others ??= LIST<CharacterState>();
					others.Add(state);
				}
			}
		}
		if (first != null)
		{
			removeState(first, true);
		}
		if (others != null)
		{
			foreach (var state in others)
			{
				removeState(state, true);
			}
			UN_LIST(ref others);
		}
	}
	// 是否因为与当前已存在的同类型的互斥而无法添加此状态,返回值表示是否可以添加新的状态,如果可添加,则needRemoveState返回需要被移除的状态
	protected bool mutexWithExistState(CharacterState state, CharacterState existState, out CharacterState needRemoveState)
	{
		needRemoveState = null;
		// 移除自身不可共存的状态
		if (existState == null)
		{
			return true;
		}
		STATE_MUTEX operate = existState.getMutexType();
		// 移除旧状态
		if (operate == STATE_MUTEX.REMOVE_OLD)
		{
			needRemoveState = existState;
			return true;
		}
		// 不允许添加新状态
		else if (operate == STATE_MUTEX.NO_NEW)
		{
			return false;
		}
		// 相同的状态可以共存
		else if (operate == STATE_MUTEX.COEXIST)
		{
			return true;
		}
		// 只保留优先级最高的状态
		else if (operate == STATE_MUTEX.KEEP_HIGH_PRIORITY)
		{
			// 移除优先级低的旧状态,因为每次都只会保留优先级最高的状态,所以同时最多只会存在一个状态
			if (existState.getPriority() < state.getPriority())
			{
				needRemoveState = existState;
			}
			return existState.getPriority() < state.getPriority();
		}
		// 叠层数的状态允许添加,但是后续会在调用enter之前就销毁,仅仅只会通知已有的状态
		else if (operate == STATE_MUTEX.OVERLAP_LAYER)
		{
			return true;
		}
		return true;
	}
	protected void addStateToList(CharacterState state)
	{
		mStateTickList.Add(state);
		Type type = state.GetType();
		if (!mStateTypeList.tryGetValue(type, out var stateList))
		{
			stateList = new();
			mStateTypeList.add(type, stateList);
		}
		stateList.add(state);
		mStateMap.Add(state.getID(), state);
		mLastState = state;
	}
	protected bool removeStateFromList(CharacterState state)
	{
		if (!mStateMap.Remove(state.getID()))
		{
			return false;
		}
		if (mLastState == state)
		{
			mLastState = null;
		}
		if (!state.cancelSleep())
		{
			mStateTickList.Remove(state);
		}
		Type type = state.GetType();
		mStateTypeList.tryGetValue(type, out var stateList);
		if (stateList == null)
		{
			logError("state type error:" + type.Name);
		}
		stateList?.remove(state);
		return true;
	}
}