using System.Collections.Generic;
using UnityEngine;
using static UnityUtility;

// Sprite的序列帧
public class myUGUISpriteAnim : myUGUISprite, IUIAnimation
{
	protected List<BoolCallback> mPlayEndCallbackList;		// 一个序列播放完时的回调函数,只在非循环播放状态下有效
	protected List<BoolCallback> mPlayingCallbackList;		// 一个序列正在播放时的回调函数
	protected List<Vector2> mTexturePosList;                // 每一帧的位置偏移列表
	protected List<Sprite> mSpriteList = new();             // 窗口自行提供的序列帧
	private Vector2 mParentOffsetScale; // 父节点偏移相对于当前帧宽高的比例
	private Vector2 mLastOffsetSize; // 上次应用偏移时的帧尺寸
	private AtlasBase.AnimationFrames mAtlasFrames;                     // 图集持有的序列帧，只读共享
	protected AnimControl mControl = new();                 // 序列帧控制器
	protected string mTextureSetName;                       // 序列帧名字
	protected EFFECT_ALIGN mEffectAlign;                    // 图片的位置对齐方式
	public myUGUISpriteAnim()
	{
		mNeedUpdate = true;
	}
	public override void init()
	{
		base.init();
		mControl.setObject(this);
		mControl.setPlayEndCallback(onPlayEnd);
		mControl.setPlayingCallback(onPlaying);
		string spriteName = getSpriteName();
		if (spriteName.contains('_'))
		{
			setTextureSet(spriteName.rangeToLast('_'));
		}
	}
	public override void destroy()
	{
		base.destroy();
		mParentOffsetScale = default;
		mLastOffsetSize = default;
		mAtlasFrames = null;
		mSpriteList.Clear();
		mTextureSetName = null;
	}
	public override void update(float elapsedTime)
	{
		if (mComponentList != null || mWorldScaleModifyCallback?.Count > 0 || mNeedEnsureColliderSize || mWindowShader != null)
		{
			base.update(elapsedTime);
		}
		if ((mAtlasFrames ?? mSpriteList).Count == 0)
		{
			setSpriteName(null);
		}
		mControl?.update(elapsedTime);
	}
	public override void setAtlas(AtlasRef atlas, bool clearSprite = false, bool force = false)
	{
		if (!force && atlas?.getAtlas() == getAtlas()?.getAtlas())
		{
			return;
		}
		// 改变图集时先停止播放
		stop();
		base.setAtlas(atlas, clearSprite, force);
		// 图集改变后清空当前序列帧列表
		setTextureSet(null);
	}
	public void setParentOffsetScale(Vector2 scale)
	{
		mParentOffsetScale = scale;
		mLastOffsetSize = new(-1.0f, -1.0f);
	}
	public void setTexturePosList(List<Vector2> posList)
	{
		mTexturePosList = posList;
		if (mTexturePosList != null)
		{
			setEffectAlign(EFFECT_ALIGN.POSITION_LIST);
		}
	}
	public void playFromStart(string textureSetName, List<Vector2> positions, LOOP_MODE loop, float speed)
	{
		setTexturePosList(positions);
		mControl.setLoop(loop);
		mControl.setSpeed(speed);
		playFromStart(textureSetName);
	}
	// 连续切换动作时合并选帧和播放，只通知一次首帧。
	public void playFromStart(string textureSetName)
	{
		// 重播时不触发结束通知，直接丢弃上一次的结束回调。
		mPlayEndCallbackList?.Clear();
		setTextureSet(textureSetName, false);
		mControl.playFromStart();
	}
	public void setTextureSet(string textureSetName) { setTextureSet(textureSetName, true); }
	private void setTextureSet(string textureSetName, bool applyFrame)
	{
		if (mTextureSetName == textureSetName)
		{
			return;
		}
		mAtlasFrames = null;
		mSpriteList.Clear();
		mTextureSetName = textureSetName;
		if (mAtlasPtr != null && mAtlasPtr.isValid() && !mTextureSetName.isEmpty())
		{
			mAtlasFrames = mAtlasPtr.getAtlas().getAnimationFrames(mTextureSetName);
			if (mAtlasFrames == null || mAtlasFrames.Count == 0)
			{
				logError("invalid sprite anim! atlas : " + mAtlasPtr.getFilePath() + ", anim set : " + textureSetName);
			}
		}
		mControl.setFrameCount((mAtlasFrames ?? mSpriteList).Count, applyFrame);
	}
	public Vector2 getFrameSize()
	{
		int frame = mControl.getCurFrameIndex();
		if (mAtlasFrames == null || (uint)frame >= (uint)mAtlasFrames.Count)
		{
			return getSpriteSize();
		}
		return mAtlasFrames.getSize(frame);
	}
	public string getTextureSet()					{ return mTextureSetName; }
	public int getTextureFrameCount()				{ return (mAtlasFrames ?? mSpriteList).Count; }
	public List<Vector2> getTexturePosList()		{ return mTexturePosList; }
	public LOOP_MODE getLoop()						{ return mControl.getLoop(); }
	public float getInterval()						{ return mControl.getInterval(); }
	public float getSpeed()							{ return mControl.getSpeed(); }
	public int getStartIndex()						{ return mControl.getStartIndex(); }
	public float getLength()						{ return mControl.getLength(); }
	public PLAY_STATE getPlayState()				{ return mControl.getPlayState(); }
	public bool getPlayDirection()					{ return mControl.getPlayDirection(); }
	public int getEndIndex()						{ return mControl.getEndIndex(); }
	public bool isAutoHide()						{ return mControl.isAutoResetIndex(); }
	// 获得实际的终止下标,如果是自动获得,则返回最后一张的下标
	public int getRealEndIndex()					{ return mControl.getRealEndIndex(); }
	public int getCurFrameIndex()					{ return mControl.getCurFrameIndex(); }
	public void setEffectAlign(EFFECT_ALIGN align)	{ mEffectAlign = align; }
	public void setLoop(LOOP_MODE loop)				{ mControl.setLoop(loop); }
	public void setInterval(float interval)			{ mControl.setInterval(interval); }
	public void setSpeed(float speed)				{ mControl.setSpeed(speed); }
	public void setPlayDirection(bool direction)	{ mControl.setPlayDirection(direction); }
	public void setAutoHide(bool autoHide)			{ mControl.setAutoHide(autoHide); }
	public void setStartIndex(int startIndex)		{ mControl.setStartIndex(startIndex); }
	public void setEndIndex(int endIndex)			{ mControl.setEndIndex(endIndex); }
	public void stop(bool resetStartIndex = true, bool callback = true, bool isBreak = true) { mControl.stop(resetStartIndex, callback, isBreak); }
	public void play()								{ mControl.play(); }
	public void pause()								{ mControl.pause(); }
	public void setCurFrameIndex(int index)			{ mControl.setCurFrameIndex(index); }
	public void setUseTextureSize(bool useSize)		{ }
	// 由于每次播放结束后都会将回调列表清空,所以需要在stop后和play前去添加回调
	public void addPlayEndCallback(BoolCallback callback, bool clear = true)
	{
		if (clear && !mPlayEndCallbackList.isEmpty())
		{
			using var a = new ListScope<BoolCallback>(out var tempList);
			// 如果回调函数当前不为空,则是中断了更新
			foreach (BoolCallback item in mPlayEndCallbackList.moveTo(tempList))
			{
				item(true);
			}
		}
		if (callback != null)
		{
			mPlayEndCallbackList ??= new();
			mPlayEndCallbackList.Add(callback);
		}
	}
	public void addPlayingCallback(BoolCallback callback, bool clear = true)
	{
		if (clear)
		{
			mPlayingCallbackList?.Clear();
		}
		if (callback != null)
		{
			mPlayingCallbackList ??= new();
			mPlayingCallbackList.Add(callback);
		}
	}
	public void removePlayingCallback(BoolCallback callback) { mPlayingCallbackList?.Remove(callback); }
	public void clearCallback()
	{
		mPlayEndCallbackList?.Clear();
		mPlayingCallbackList?.Clear();
	}
	//------------------------------------------------------------------------------------------------------------------------------
	protected void onPlaying(int frame, bool isPlaying)
	{
		var frames = mAtlasFrames ?? mSpriteList;
		int spriteCount = frames.Count;
		if (frame >= spriteCount)
		{
			return;
		}
		// 共享序列由当前图集直接提供，只有外部帧列表需要检查归属。
		if (mAtlasFrames != null && mSpriteRenderer != null)
		{
			mSpriteRenderer.sprite = frames[frame];
			mSpriteNameDirty = true;
		}
		else
		{
			setSprite(frames[frame]);
		}
		// 使用位置列表进行校正
		if (mEffectAlign == EFFECT_ALIGN.POSITION_LIST)
		{
			if (mTexturePosList.count() == spriteCount)
			{
				setPosition(mTexturePosList[frame]);
			}
		}
		// 对齐父节点的底部
		else if (mEffectAlign == EFFECT_ALIGN.PARENT_BOTTOM)
		{
			myUGUIObject parent = getParent();
			if (parent != null)
			{
				setPositionY((getSize().y - parent.getSize().y) * 0.5f);
			}
		}
		if ((mParentOffsetScale.x != 0.0f || mParentOffsetScale.y != 0.0f) && mParent != null)
		{
			Vector2 size = mAtlasFrames != null ? mAtlasFrames.getSize(frame) : getSpriteSize();
			if (size != mLastOffsetSize)
			{
				mLastOffsetSize = size;
				mParent.setPositionDirect(new(size.x * mParentOffsetScale.x, size.y * mParentOffsetScale.y));
			}
		}
		if (mPlayingCallbackList == null || mPlayingCallbackList.Count == 0)
		{
			return;
		}
		if (mPlayingCallbackList.Count == 1)
		{
			mPlayingCallbackList[0](false);
			return;
		}
		foreach (BoolCallback item in mPlayingCallbackList)
		{
			item(false);
		}
	}
	protected void onPlayEnd(bool callback, bool isBreak)
	{
		// 正常播放完毕后根据是否重置下标来判断是否自动隐藏
		if (!isBreak && mControl.isAutoResetIndex())
		{
			setActive(false);
		}
		if (mPlayEndCallbackList.isEmpty())
		{
			return;
		}
		if (callback)
		{
			using var a = new ListScope<BoolCallback>(out var tempList);
			foreach (BoolCallback item in mPlayEndCallbackList.moveTo(tempList))
			{
				item(isBreak);
			}
		}
		else
		{
			mPlayEndCallbackList.Clear();
		}
	}
}