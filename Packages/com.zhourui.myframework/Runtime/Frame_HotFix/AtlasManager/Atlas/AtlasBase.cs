using UnityEngine;
using System.Collections.Generic;
using UObject = UnityEngine.Object;
using static UnityUtility;
using static FrameBaseHotFix;

// 封装的Atlas的基类,通用于SpriteAtlas或MultiSprite的图集
public abstract class AtlasBase
{
	protected Dictionary<string, Sprite> mSpriteList = new();		// 图集中包含的所有图片列表
	// 帧和尺寸共用同一个缓存项，切换动作时只查询一次图集。
	protected internal sealed class AnimationFrames : List<Sprite>
	{
		private Vector2[] mSizes;
		public Vector2 getSize(int index)
		{
			if (mSizes == null)
			{
				mSizes = new Vector2[Count];
				for (int i = 0; i < Count; ++i)
				{
					mSizes[i] = this[i].rect.size;
				}
			}
			return mSizes[index];
		}
	}
	protected Dictionary<string, AnimationFrames> mAnimationSpriteList;
	protected HashSet<Sprite> mSpriteSet = new();					// 用于查找是否有指定图片
	protected HashSet<long> mReferenceTokenList = new();			// 引用凭证,用于判断是否在其他地方被引用
	protected ResourceRef<UObject> mMainAsset;						// 图集中精灵的主资源,不一定与mTexture一致,用于卸载资源
	protected string mFilePath;                                     // 图集文件路径,相对于GameResources
	public AtlasBase(ResourceRef<UObject> asset)
	{
		mMainAsset = asset;
	}
	public abstract bool isValid();
	public abstract string getName();
	public Sprite getSprite(string name)				{ return !name.isEmpty() ? mSpriteList.get(name) : null; }
	public Dictionary<string, Sprite> getSpriteList()	{ return mSpriteList; }
	public string getFilePath()							{ return mFilePath; }
	public bool hasSprite(Sprite sprite)				{ return sprite != null && mSpriteSet.Contains(sprite); }
	public string getFirstSpriteName()					{ return mSpriteList.firstKey(); }
	public int getReferenceCount()						{ return mReferenceTokenList.Count; }
	public void setFilePath(string filePath)			{ mFilePath = filePath; }
	public void addSprite(Sprite sprite, string name) 
	{
		mSpriteList.Add(name, sprite);
		mSpriteSet.add(sprite);
		mAnimationSpriteList?.Clear();
	}
	// 同一图集的动画序列只解析一次，播放时只读共享。
	public List<Sprite> getAnimationSpriteList(string textureSetName) { return getAnimationFrames(textureSetName); }
	internal AnimationFrames getAnimationFrames(string textureSetName)
	{
		mAnimationSpriteList ??= new();
		if (!mAnimationSpriteList.TryGetValue(textureSetName, out var spriteList))
		{
			spriteList = new();
			int index = 0;
			while (spriteList.addNotNull(getSprite(textureSetName + "_" + index++.IToS())))
			{}
			mAnimationSpriteList.Add(textureSetName, spriteList);
		}
		return spriteList;
	}
	public Vector2 getFirstSpriteSize()
	{
		Sprite sprite = mSpriteList.firstValue();
		return sprite != null ? sprite.rect.size : Vector2.zero;
	}
	public void destroy()
	{
		mSpriteList.Clear();
		mAnimationSpriteList?.Clear();
		mFilePath = null;
		mResourceManager.unload(ref mMainAsset);
	}
	// 只能由AtlasRef调用
	public void addReference(long token)
	{
		if (!mReferenceTokenList.Add(token))
		{
			logError("添加引用凭证失败:" + token);
		}
	}
	// 只能由AtlasRef调用
	public void removeReference(ref long token)
	{
		if (!mReferenceTokenList.Remove(token))
		{
			logError("移除引用凭证失败,可能是重复移除一个引用:" + token);
		}
		token = 0;
	}
}