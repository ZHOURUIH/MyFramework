using UnityEngine;

// 物体的平移组件,用于实现物体的平移功能
public class COMTransformableMove : ComponentKeyFrame, IComponentModifyPosition
{
	private ITransformable mTransformable;
	protected Vector3 mStart;   // 移动开始时的位置
	protected Vector3 mTarget;	// 移动的目标位置
	public override void init(ComponentOwner owner)
	{
		base.init(owner);
		mTransformable = owner as ITransformable;
	}
	public override void resetProperty()
	{
		base.resetProperty();
		mTransformable = null;
		mStart = Vector3.zero;
		mTarget = Vector3.zero;
	}
	public void move(Vector3 start, Vector3 target, float duration, float offset, int keyframe, bool loop,
		bool fixedTick, KeyFrameCallback doing, KeyFrameCallback done)
	{
		mUpdateInFixedTick = fixedTick;
		setDoingCallback(doing);
		setDoneCallback(done);
		setActive(true);
		mTarget = target;
		mStart = start;
		play(keyframe, loop, duration, offset);
		if (mPlayState == PLAY_STATE.PLAY)
		{
			mTransformable.setNeedUpdate(true);
		}
	}
	// 从当前位置重定向，已有直线移动无需重新查找曲线和重复应用起点。
	public void retarget(Vector3 current, Vector3 target, float duration)
	{
		mStart = current;
		mTarget = target;
		if (mPlayState != PLAY_STATE.PLAY || !mLinearCurve || mKeyframeID != KEY_CURVE.ZERO_ONE || mLoop ||
			mOffset != 0.0f || mDoingCallback != null || duration <= 0.0001f || mUpdateInFixedTick)
		{
			play(KEY_CURVE.ZERO_ONE, false, duration, 0.0f);
			return;
		}
		mCurValue = mPlayedTime = mCurrentTime = 0.0f;
		mPlayLength = mOnceLength = duration;
		mInverseOnceLength = 1.0f / duration;
	}
	public void setTarget(Vector3 pos) { mTarget = pos; }
	public void setStart(Vector3 pos) { mStart = pos; }
	//------------------------------------------------------------------------------------------------------------------------------
	protected override void applyTrembling(float value)
	{
		mTransformable.setPosition(Vector3.LerpUnclamped(mStart, mTarget, value));
	}
}