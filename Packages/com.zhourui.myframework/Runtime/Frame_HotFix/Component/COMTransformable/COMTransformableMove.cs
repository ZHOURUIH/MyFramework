using UnityEngine;

// 物体的平移组件,用于实现物体的平移功能
public class COMTransformableMove : ComponentKeyFrame, IComponentModifyPosition
{
	protected Vector3 mStart;   // 移动开始时的位置
	protected Vector3 mTarget;	// 移动的目标位置
	public override void resetProperty()
	{
		base.resetProperty();
		mStart = Vector3.zero;
		mTarget = Vector3.zero;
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
		(mComponentOwner as ITransformable).setPosition(TweenUtility.Evaluate(mStart, mTarget, value));
	}
}