using System.Collections.Generic;
using UnityEngine;

// Native reference for the same flipbook and imported polygon paths used by FastGUI.
[RequireComponent(typeof(SpriteRenderer), typeof(PolygonCollider2D))]
public sealed class NativeComparisonSprite : MonoBehaviour
{
	private Sprite[] mFrames;
	private readonly List<Vector2> mPoints = new();
	private double mPosition;
	private int mFrame;
	public SpriteRenderer spriteRenderer { get; private set; }
	public PolygonCollider2D polygon { get; private set; }

	public void bind(Sprite[] frames, bool flip)
	{
		mFrames = frames;
		spriteRenderer = GetComponent<SpriteRenderer>();
		polygon = GetComponent<PolygonCollider2D>();
		spriteRenderer.flipX = flip;
	}

	public void resetFrame(int index)
	{
		mPosition = index;
		mFrame = index;
		spriteRenderer.sprite = mFrames[index];
		if (polygon.enabled)
		{
			refreshShape(spriteRenderer);
		}
	}

	public void advance(float seconds)
	{
		mPosition = (mPosition + (double)seconds * FastSpriteComponentComparison.FramesPerSecond) % mFrames.Length;
		int frame = (int)mPosition;
		if (mFrame != frame)
		{
			mFrame = frame;
			spriteRenderer.sprite = mFrames[frame];
		}
	}

	private void refreshShape(SpriteRenderer source)
	{
		Sprite sprite = source.sprite;
		int count = sprite.GetPhysicsShapeCount();
		polygon.pathCount = count;
		for (int i = 0; i < count; ++i)
		{
			sprite.GetPhysicsShape(i, mPoints);
			if (source.flipX)
			{
				for (int j = 0; j < mPoints.Count; ++j)
				{
					Vector2 point = mPoints[j];
					point.x = -point.x;
					mPoints[j] = point;
				}
			}
			polygon.SetPath(i, mPoints);
		}
	}

	private void OnEnable()
	{
		if (polygon != null && polygon.enabled)
		{
			spriteRenderer.RegisterSpriteChangeCallback(refreshShape);
		}
	}

	private void OnDisable()
	{
		if (spriteRenderer != null)
		{
			spriteRenderer.UnregisterSpriteChangeCallback(refreshShape);
		}
	}
}
