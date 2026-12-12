using static MathUtility;

// 用于序列帧动画的控制
public class AnimControl : ClassObject
{
	protected BoolBoolCallback mPlayEndCallback;			// 一个序列播放完时的回调函数,只在非循环播放状态下有效
	protected IntBoolCallback mPlayingCallback;				// 一个序列正在播放时的回调函数
	protected myUGUIObject mControlObject;					// 控制的窗口
	protected float mInterval = 0.033f;						// 隔多少秒切换图片
	protected float mCurTime;								// 当前播放计时
	protected int mCurTextureIndex;							// 当前播放的下标
	protected int mTextureCount;							// 序列帧数量
	protected int mStartIndex;								// 序列帧的起始帧下标,默认为0,即从头开始
	protected int mEndIndex = -1;							// 序列帧的终止帧下标,默认为-1,即播放到尾部
	protected bool mUseTextureSelfSize = true;				// 在切换图片时是否使用图片自身的大小
	protected bool mAutoResetIndex = true;					// 是否在播放完毕后自动重置当前帧下标,也表示是否在非循环播放完毕后自动隐藏
	protected bool mPlayDirection = true;					// 播放方向,true为正向播放(从mStartIndex到mEndIndex),false为返向播放(从mEndIndex到mStartIndex)
	protected PLAY_STATE mPlayState = PLAY_STATE.STOP;		// 当前播放状态
	protected LOOP_MODE mLoopMode = LOOP_MODE.LOOP;			// 循环方式
	public override void resetProperty()
	{
		base.resetProperty();
		mPlayEndCallback = null;
		mPlayingCallback = null;
		mControlObject = null;
		mInterval = 0.033f;
		mCurTime = 0.0f;
		mCurTextureIndex = 0;
		mTextureCount = 0;
		mStartIndex = 0;
		mEndIndex = -1;
		mUseTextureSelfSize = true;
		mAutoResetIndex = true;
		mPlayDirection = true;
		mPlayState = PLAY_STATE.STOP;
		mLoopMode = LOOP_MODE.LOOP;
	}
	public void update(float elapsedTime)
	{
		if (mPlayState != PLAY_STATE.PLAY)
		{
			return;
		}
		int lastIndex;
		if (mTextureCount > 0 && mInterval > 0.0f)
		{
			mCurTime += elapsedTime;
			if (mCurTime > mInterval)
			{
				lastIndex = mCurTextureIndex;
				// 保留近零间隔时不跨帧的规则。
				int elapsedFrames = mInterval > 0.0001f ? (int)(mCurTime / mInterval) : 0;
				mCurTime -= elapsedFrames * mInterval;
				int realEndIndex = getRealEndIndex();
				if (mPlayDirection)
				{
					if (mCurTextureIndex + elapsedFrames <= realEndIndex)
					{
						mCurTextureIndex += elapsedFrames;
					}
					else
					{
						// 非循环播放时播放完成后,停止播放
						if (mLoopMode == LOOP_MODE.ONCE)
						{
							stop(mAutoResetIndex, true, false);
						}
						// 普通循环,则将下标重置到起始下标
						else if (mLoopMode == LOOP_MODE.LOOP)
						{
							mCurTextureIndex = mStartIndex;
						}
						// 来回循环,则将下标重置到终止下标,并且开始反向播放
						else if (mLoopMode == LOOP_MODE.PING_PONG)
						{
							mCurTextureIndex = realEndIndex;
							mPlayDirection = !mPlayDirection;
						}
					}
				}
				else
				{
					if (mCurTextureIndex - elapsedFrames >= mStartIndex)
					{
						mCurTextureIndex -= elapsedFrames;
					}
					else
					{
						// 非循环播放时播放完成后,停止播放
						if (mLoopMode == LOOP_MODE.ONCE)
						{
							stop(mAutoResetIndex, true, false);
						}
						// 普通循环,则将下标重置到终止下标
						else if (mLoopMode == LOOP_MODE.LOOP)
						{
							mCurTextureIndex = realEndIndex;
						}
						// 来回循环,则将下标重置到起始下标,并且开始正向播放
						else if (mLoopMode == LOOP_MODE.PING_PONG)
						{
							mCurTextureIndex = mStartIndex;
							mPlayDirection = !mPlayDirection;
						}
					}
				}
			}
			else
			{
				return;
			}
		}
		else
		{
			lastIndex = mCurTextureIndex;
			mCurTextureIndex = 0;
		}
		if (lastIndex != mCurTextureIndex)
		{
			mPlayingCallback?.Invoke(mCurTextureIndex, true);
		}
	}
	public LOOP_MODE getLoop()						{ return mLoopMode; }
	public float getInterval()						{ return mInterval; }
	public float getSpeed()							{ return intervalToSpeed(mInterval); }
	public int getStartIndex()						{ return mStartIndex; }
	public PLAY_STATE getPlayState()				{ return mPlayState; }
	public bool getPlayDirection()					{ return mPlayDirection; }
	public int getEndIndex()						{ return mEndIndex; }
	public int getTextureFrameCount()				{ return mTextureCount; }
	public bool isAutoResetIndex()					{ return mAutoResetIndex; }
	public float getLength()						{ return mTextureCount * mInterval; }
	// 获得实际的终止下标,如果是自动获得,则返回最后一张的下标
	public int getRealEndIndex()					{ return mEndIndex >= 0 ? mEndIndex : getMax(mTextureCount - 1, 0); }
	public int getCurFrameIndex()					{ return mCurTextureIndex; }
	public void pause()								{ mPlayState = PLAY_STATE.PAUSE; }
	public void setPlayEndCallback(BoolBoolCallback callback) { mPlayEndCallback = callback; }
	public void setPlayingCallback(IntBoolCallback callback) { mPlayingCallback = callback; }
	public void setObject(myUGUIObject obj)			{ mControlObject = obj; }
	public void setLoop(LOOP_MODE loop)				{ mLoopMode = loop; }
	public void setInterval(float interval)			{ mInterval = interval; }
	public void setSpeed(float speed)				{ setInterval(speedToInterval(speed)); }
	public void setPlayDirection(bool direction)	{ mPlayDirection = direction; }
	public void setAutoHide(bool autoReset)			{ mAutoResetIndex = autoReset; }
	public void setFrameCount(int count) { setFrameCount(count, true); }
	internal void setFrameCount(int count, bool applyFrame)
	{
		mTextureCount = count;
		// 重新判断起始下标和终止下标,确保下标不会越界
		mStartIndex = mStartIndex.clamp(0, count - 1);
		if (mEndIndex >= 0)
		{
			mEndIndex = mEndIndex.clamp(0, count - 1);
		}
		if (applyFrame && count > 0 && mStartIndex >= 0 && mStartIndex < count)
		{
			mCurTextureIndex = mStartIndex;
			mPlayingCallback?.Invoke(mCurTextureIndex, false);
		}
	}
	public void setStartIndex(int startIndex)
	{
		mStartIndex = startIndex;
		mStartIndex = mStartIndex.clamp(0, getTextureFrameCount() - 1);
	}
	public void setEndIndex(int endIndex)
	{
		mEndIndex = endIndex;
		if (mEndIndex >= 0)
		{
			mEndIndex = mEndIndex.clamp(0, getTextureFrameCount() - 1);
		}
	}
	public void stop(bool resetStartIndex = true, bool callback = true, bool isBreak = true)
	{
		mPlayState = PLAY_STATE.STOP;
		if (resetStartIndex)
		{
			setCurFrameIndex(mStartIndex);
		}
		// 中断序列帧播放时调用回调函数,只在非循环播放时才调用
		mPlayEndCallback?.Invoke(callback, isBreak);
	}
	public void playFromStart()
	{
		mPlayState = PLAY_STATE.PLAY;
		mCurTextureIndex = mStartIndex;
		mCurTime = 0.0f;
		mPlayingCallback?.Invoke(mCurTextureIndex, false);
	}
	public void play()
	{
		mPlayState = PLAY_STATE.PLAY; 
		// 开始播放时确认当前序列中下标,以便通知外部回调
		setCurFrameIndex(mCurTextureIndex); 
	}
	public void setCurFrameIndex(int index)
	{
		mCurTextureIndex = index;
		mCurTime = 0.0f;
		mCurTextureIndex = mCurTextureIndex.clamp(mStartIndex, getRealEndIndex());
		mPlayingCallback?.Invoke(mCurTextureIndex, false);
	}
}