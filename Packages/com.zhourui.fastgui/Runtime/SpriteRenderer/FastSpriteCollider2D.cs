using System.Collections.Generic;
using UnityEngine;
#if UNITY_6000_3_OR_NEWER
using UnityEngine.LowLevelPhysics2D;
#endif

public enum FastSpriteColliderShape
{
	PhysicsShape,
	Bounds,
}

[ExecuteAlways]
[DisallowMultipleComponent]
[RequireComponent(typeof(FastSpriteRenderer))]
[AddComponentMenu("FastGUI/Sprites/Fast Sprite Collider 2D")]
public sealed class FastSpriteCollider2D : MonoBehaviour
{
	[SerializeField] private FastSpriteColliderShape mShape;
	[SerializeField, Tooltip("Local offset when this component creates the collider.")] private Vector2 mOffset;
	private readonly List<Vector2> mPoints = new();
	private FastSpriteRenderer mRenderer;
	private PolygonCollider2D mCollider;
	private CustomCollider2D mCustom;
	private PhysicsShapeGroup2D mBoundsShapes;
#if UNITY_6000_3_OR_NEWER
	private static readonly List<Collider2D> sTriggerCandidates = new();
	[SerializeField, Tooltip("Optional override for the trigger Collider2D selected automatically on this object.")]
	private Collider2D mTriggerMessageCollider;
	private Collider2D mAuthoredMessageCollider;
	private PolygonCollider2D mGeneratedMessageCollider;
	private bool mRestoreMessageCollider;
	private FastSpriteTriggerBody2D mTriggerBody;
	private FastSpriteTriggerCallback2D mTriggerEnter;
	private FastSpriteTriggerCallback2D mTriggerExit;
	public PhysicsBody triggerBody => mTriggerBody?.body ?? default;
	internal Vector2 triggerOffset => mAuthoredMessageCollider != null ? mAuthoredMessageCollider.offset : mOffset;
	internal bool hasTriggerListeners => mTriggerEnter != null || mTriggerExit != null;

	public event FastSpriteTriggerCallback2D triggerEnter2D
	{
		add { mTriggerEnter += value; mTriggerBody?.updateListening(); }
		remove { mTriggerEnter -= value; mTriggerBody?.updateListening(); }
	}

	public event FastSpriteTriggerCallback2D triggerExit2D
	{
		add { mTriggerExit += value; mTriggerBody?.updateListening(); }
		remove { mTriggerExit -= value; mTriggerBody?.updateListening(); }
	}

	internal void dispatchTrigger(PhysicsBody other, bool entering)
	{
		var callback = entering ? mTriggerEnter : mTriggerExit;
		callback?.Invoke(other);
	}

	internal Collider2D getTriggerMessageCollider()
	{
		if (mAuthoredMessageCollider != null) { return mAuthoredMessageCollider; }
		if (mGeneratedMessageCollider == null)
		{
			mGeneratedMessageCollider = gameObject.AddComponent<PolygonCollider2D>();
			mGeneratedMessageCollider.enabled = false;
			mGeneratedMessageCollider.isTrigger = true;
			mGeneratedMessageCollider.pathCount = 0;
			mGeneratedMessageCollider.offset = mOffset;
		}
		return mGeneratedMessageCollider;
	}
#endif

	public Collider2D collider
	{
		get
		{
#if UNITY_6000_3_OR_NEWER
			if (mTriggerBody != null)
			{
				return mAuthoredMessageCollider != null ? mAuthoredMessageCollider : mGeneratedMessageCollider;
			}
#endif
			if (mCollider != null) { return mCollider; }
			if (mCustom != null) { return mCustom; }
			var polygon = GetComponent<PolygonCollider2D>();
			return polygon != null ? (Collider2D)polygon : GetComponent<CustomCollider2D>();
		}
	}

	public Vector2 offset
	{
		get
		{
			var source = collider;
			return source != null ? source.offset : mOffset;
		}
		set
		{
			mOffset = value;
			var source = collider;
			if (source != null)
			{
				source.offset = value;
			}
#if UNITY_6000_3_OR_NEWER
			mTriggerBody?.syncTransform();
#endif
		}
	}

	public Bounds bounds
	{
		get
		{
#if UNITY_6000_3_OR_NEWER
			if (mTriggerBody != null) { return mTriggerBody.bounds; }
#endif
			var source = collider;
			return source != null ? source.bounds : default;
		}
	}

	public bool OverlapPoint(Vector2 point)
	{
#if UNITY_6000_3_OR_NEWER
		if (mTriggerBody != null) { return mTriggerBody.overlapPoint(point); }
#endif
		var source = collider;
		return source != null && source.OverlapPoint(point);
	}

	public Vector2 ClosestPoint(Vector2 point)
	{
#if UNITY_6000_3_OR_NEWER
		if (mTriggerBody != null) { return mTriggerBody.closestPoint(point); }
#endif
		var source = collider;
		return source != null ? source.ClosestPoint(point) : point;
	}

	public int GetShapes(PhysicsShapeGroup2D shapes)
	{
#if UNITY_6000_3_OR_NEWER
		if (mTriggerBody != null) { return mTriggerBody.getShapes(shapes, mPoints); }
#endif
		var source = collider;
		if (source != null) { return source.GetShapes(shapes); }
		shapes.Clear();
		return 0;
	}

	public FastSpriteColliderShape shape
	{
		get => mShape;
		set
		{
			if (mShape == value)
			{
				return;
			}
			mShape = value;
			refresh();
		}
	}

	public void refresh()
	{
#if UNITY_6000_3_OR_NEWER
		if (mTriggerBody != null)
		{
			FastSpriteTriggerBody2D.invalidate(mRenderer.sprite);
		}
#endif
		applyShape();
#if UNITY_6000_3_OR_NEWER
		mTriggerBody?.syncTransform();
#endif
	}

	internal void applyShape()
	{
		if (mRenderer == null)
		{
			return;
		}
		Sprite sprite = mRenderer.sprite;
		bool useBounds = mShape == FastSpriteColliderShape.Bounds || mRenderer.drawMode != SpriteDrawMode.Simple;
#if UNITY_6000_3_OR_NEWER
		if (mTriggerBody != null)
		{
			mTriggerBody.refresh(sprite, useBounds, useBounds && sprite != null ? mRenderer.localBounds : default,
				mRenderer.flipX, mRenderer.flipY, mPoints);
			return;
		}
#endif
		if (sprite == null)
		{
			clearShape();
			return;
		}
		if (useBounds)
		{
			Bounds bounds = mRenderer.localBounds;
			if (bounds.size.x <= 0 || bounds.size.y <= 0)
			{
				clearShape();
				return;
			}
			mPoints.Clear();
			mPoints.Add(new Vector2(bounds.min.x, bounds.min.y));
			mPoints.Add(new Vector2(bounds.min.x, bounds.max.y));
			mPoints.Add(new Vector2(bounds.max.x, bounds.max.y));
			mPoints.Add(new Vector2(bounds.max.x, bounds.min.y));
			if (mCustom != null)
			{
				mBoundsShapes ??= new PhysicsShapeGroup2D(1, 4);
				mBoundsShapes.Clear();
				mBoundsShapes.AddPolygon(mPoints);
				mCustom.SetCustomShapes(mBoundsShapes);
			}
			else if (mCollider != null)
			{
				if (mCollider.pathCount != 1)
				{
					mCollider.pathCount = 1;
				}
				mCollider.SetPath(0, mPoints);
			}
			return;
		}
		if (mCustom != null)
		{
			mCustom.SetCustomShapes(FastSpriteColliderGeometry.getShapes(sprite, transform.lossyScale, mRenderer.flipX, mRenderer.flipY, mPoints));
		}
		else if (mCollider != null)
		{
			FastSpriteColliderGeometry.writePaths(mCollider, sprite, mRenderer.flipX, mRenderer.flipY, mPoints);
		}
	}

	private void clearShape()
	{
		if (mCustom != null)
		{
			mCustom.ClearCustomShapes();
		}
		else if (mCollider != null && mCollider.pathCount != 0)
		{
			mCollider.pathCount = 0;
		}
	}

	private void bindCollider()
	{
		mCollider = GetComponent<PolygonCollider2D>();
		mCustom = mCollider == null ? GetComponent<CustomCollider2D>() : null;
		if (mCollider == null && mCustom == null)
		{
			mCollider = gameObject.AddComponent<PolygonCollider2D>();
			mCollider.offset = mOffset;
		}
	}

	private void OnEnable()
	{
		mRenderer = GetComponent<FastSpriteRenderer>();
#if UNITY_6000_3_OR_NEWER
		var world = findTriggerWorld(out var messageCollider);
		if (world != null)
		{
			if (!Application.isPlaying)
			{
				return;
			}
			if (messageCollider != null)
			{
				mAuthoredMessageCollider = messageCollider;
				mRestoreMessageCollider = mAuthoredMessageCollider.enabled;
				mAuthoredMessageCollider.enabled = false;
			}
			if (mGeneratedMessageCollider != null) { mGeneratedMessageCollider.enabled = false; }
			mTriggerBody = world.add(this);
		}
		else
#endif
		{
			bindCollider();
#if UNITY_6000_3_OR_NEWER
			if (mGeneratedMessageCollider != null && mCollider == mGeneratedMessageCollider)
			{
				mGeneratedMessageCollider.enabled = true;
			}
#endif
		}
		mRenderer.shapeChanged += applyShape;
		applyShape();
	}

#if UNITY_6000_3_OR_NEWER
	private FastSpriteTriggerWorld2D findTriggerWorld(out Collider2D messageCollider)
	{
		messageCollider = null;
		var world = GetComponentInParent<FastSpriteTriggerWorld2D>(true);
		if (world == null) { return null; }
		if (mTriggerMessageCollider != null && mTriggerMessageCollider.gameObject == gameObject)
		{
			messageCollider = mTriggerMessageCollider;
			return world;
		}
		if (!TryGetComponent<Collider2D>(out _)) { return world; }
		GetComponents(sTriggerCandidates);
		bool hasAuthoredCollider = false;
		foreach (var candidate in sTriggerCandidates)
		{
			if (candidate == mGeneratedMessageCollider) { continue; }
			hasAuthoredCollider = true;
			if (!candidate.enabled || !candidate.isTrigger) { continue; }
			if (candidate is PolygonCollider2D)
			{
				messageCollider = candidate;
				break;
			}
			if (messageCollider == null || (candidate is CustomCollider2D && messageCollider is not CustomCollider2D))
			{
				messageCollider = candidate;
			}
		}
		sTriggerCandidates.Clear();
		return !hasAuthoredCollider || messageCollider != null ? world : null;
	}
#endif

	private void OnDisable()
	{
		if (mRenderer != null)
		{
			mRenderer.shapeChanged -= applyShape;
		}
#if UNITY_6000_3_OR_NEWER
		mTriggerBody?.destroy();
		mTriggerBody = null;
		if (mRestoreMessageCollider && mAuthoredMessageCollider != null) { mAuthoredMessageCollider.enabled = true; }
		mAuthoredMessageCollider = null;
		mRestoreMessageCollider = false;
#endif
#if UNITY_EDITOR
		UnityEditor.EditorApplication.delayCall -= refresh;
#endif
	}

#if UNITY_EDITOR
	private void Reset()
	{
#if UNITY_6000_3_OR_NEWER
		if (findTriggerWorld(out _) != null)
		{
			return;
		}
#endif
		bindCollider();
	}

	private void OnValidate()
	{
		UnityEditor.EditorApplication.delayCall -= refresh;
		if (isActiveAndEnabled)
		{
			UnityEditor.EditorApplication.delayCall += refresh;
		}
	}
#endif
}
