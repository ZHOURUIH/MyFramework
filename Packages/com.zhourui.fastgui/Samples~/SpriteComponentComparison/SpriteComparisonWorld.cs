using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using Unity.Collections;
using UnityEngine;

internal enum SpriteComparisonLoad
{
	Animation,
	AnimationMask,
	AnimationCollider,
	Combined,
}

// Only one root is active at any time, including its mask writers, physics shapes and render system.
internal sealed class SpriteComparisonWorld
{
	private const int MaskColumns = 6;
	private const int MaskRows = 4;
	private readonly GameObject mRoot;
	private readonly Sprite[] mFrames;
	private readonly int mColumns;
	private readonly NativeComparisonSprite[] mNative;
	private readonly FastSpriteRenderer[] mFast;
	private readonly FastSpriteAnimator[] mAnimators;
	private readonly FastSpriteCollider2D[] mFollowers;
	private readonly Collider2D[] mBodies;
	private readonly Transform[] mMasks = new Transform[MaskColumns * MaskRows];
	private readonly FastSpriteRenderSystem mSystem;
	private readonly FastSpriteTriggerWorld2D mTriggerWorld;
	private bool mMasked;
	public SpriteComparisonLoad load { get; private set; }
	public bool hasColliders { get; private set; }

	public bool fast => mSystem != null;
	public string name => fast ? "FastGUI" : "Native";
	public string backend => fast ? mSystem.getBackendDisplayName() : "SpriteRenderer";
	public string physicsBackend => fast ? "LowLevelPhysics2D" : "PolygonCollider2D";
	public int count => mBodies.Length;
	public int maskCount => mMasked ? mMasks.Length : 0;

	public SpriteComparisonWorld(FastSpriteComponentComparison scene, bool useFast)
	{
		mRoot = new GameObject(useFast ? "FastGUI actors" : "Native actors");
		mRoot.SetActive(false);
		mRoot.transform.SetParent(scene.transform, false);
		mFrames = scene.mFrames;
		mColumns = scene.mColumns;
		mBodies = new Collider2D[mColumns * scene.mRows];
		if (useFast)
		{
			mSystem = mRoot.AddComponent<FastSpriteRenderSystem>();
			mTriggerWorld = mRoot.AddComponent<FastSpriteTriggerWorld2D>();
			mTriggerWorld.simulateInFixedUpdate = false;
			mFast = new FastSpriteRenderer[count];
			mAnimators = new FastSpriteAnimator[count];
			mFollowers = new FastSpriteCollider2D[count];
		}
		else
		{
			mNative = new NativeComparisonSprite[count];
		}
		for (int i = 0; i < count; ++i)
		{
			Component template = useFast ? (Component)scene.mFastTemplate : scene.mNativeTemplate;
			GameObject actor = UnityEngine.Object.Instantiate(template.gameObject, mRoot.transform, false);
			int column = i % mColumns;
			int row = i / mColumns;
			float dx = 1200.0f / mColumns;
			float dy = 880.0f / scene.mRows;
			actor.transform.localPosition = new Vector3(-600 + (column + 0.5f) * dx, -440 + (row + 0.5f) * dy);
			actor.transform.localScale = Vector3.one * (Mathf.Min(dx, dy) * 0.90f / mFrames[0].bounds.size.x);
			bool flip = (column & 1) != 0;
			if (useFast)
			{
				var collider = actor.AddComponent<PolygonCollider2D>();
				collider.isTrigger = true;
				mBodies[i] = collider;
				mFast[i] = actor.GetComponent<FastSpriteRenderer>();
				mFast[i].flipX = flip;
				mAnimators[i] = actor.GetComponent<FastSpriteAnimator>();
				mAnimators[i].setFrames(mFrames);
				mAnimators[i].framesPerSecond = FastSpriteComponentComparison.FramesPerSecond;
				mFollowers[i] = actor.GetComponent<FastSpriteCollider2D>();
			}
			else
			{
				mBodies[i] = actor.GetComponent<Collider2D>();
				mNative[i] = actor.GetComponent<NativeComparisonSprite>();
				mNative[i].bind(mFrames, flip);
			}
			actor.SetActive(true);
		}
		for (int i = 0; i < mMasks.Length; ++i)
		{
			Component template = useFast ? (Component)scene.mFastMaskTemplate : scene.mNativeMaskTemplate;
			GameObject mask = UnityEngine.Object.Instantiate(template.gameObject, mRoot.transform, false);
			mMasks[i] = mask.transform;
			mMasks[i].localScale = new Vector3(5.5f, 6, 1);
		}
		if (useFast)
		{
			mSystem.setSortCamera(scene.mCamera);
			mSystem.setSortMode(FastSpriteSortMode.Registration);
			mSystem.setGPUDrivenProceduralEnabled(true);
		}
	}

	public void activate(SpriteComparisonLoad load)
	{
		this.load = load;
		mMasked = load == SpriteComparisonLoad.AnimationMask || load == SpriteComparisonLoad.Combined;
		hasColliders = load == SpriteComparisonLoad.AnimationCollider || load == SpriteComparisonLoad.Combined;
		for (int i = 0; i < count; ++i)
		{
			var mode = !mMasked ? SpriteMaskInteraction.None : i % mColumns < mColumns / 2 ?
				SpriteMaskInteraction.VisibleInsideMask : SpriteMaskInteraction.VisibleOutsideMask;
			mBodies[i].enabled = hasColliders;
			if (fast)
			{
				mFast[i].maskInteraction = mode;
				mFollowers[i].enabled = hasColliders;
			}
			else
			{
				mBodies[i].GetComponent<Rigidbody2D>().simulated = hasColliders;
				mNative[i].spriteRenderer.maskInteraction = mode;
			}
		}
		foreach (Transform mask in mMasks)
		{
			mask.gameObject.SetActive(mMasked);
		}
		mRoot.SetActive(true);
		for (int i = 0; i < count; ++i)
		{
			int initialFrame = i % mFrames.Length;
			if (fast)
			{
				mAnimators[i].setFrame(initialFrame);
			}
			else
			{
				mNative[i].resetFrame(initialFrame);
			}
		}
	}

	public void advance(int tick)
	{
		if (!fast)
		{
			float delta = Time.deltaTime;
			for (int i = 0; i < mNative.Length; ++i)
			{
				mNative[i].advance(delta);
			}
		}
		if (mMasked)
		{
			for (int i = 0; i < mMasks.Length; ++i)
			{
				float phase = tick * 0.035f + i * 0.71f;
				mMasks[i].localPosition = new Vector3(-500 + i % MaskColumns * 200 + Mathf.Round(30 * Mathf.Sin(phase)),
					-330 + i / MaskColumns * 220 + Mathf.Round(25 * Mathf.Cos(phase)));
			}
		}
	}

	public void syncPhysicsTransforms()
	{
		if (fast) { mTriggerWorld.SyncTransforms(); }
		else { Physics2D.SyncTransforms(); }
	}

	public void simulatePhysics(float seconds)
	{
		if (fast)
		{
			mTriggerWorld.Simulate(seconds);
		}
		else
		{
			Physics2D.SyncTransforms();
			Physics2D.Simulate(seconds);
		}
	}

	public string stateDigest(int tick, out int paths)
	{
		paths = 0;
		var points = new List<Vector2>();
		var outline = new List<Vector2>();
		var shapes = new PhysicsShapeGroup2D();
		var vertices = new List<long>();
		var hulls = new List<ulong>();
		using var stream = new MemoryStream();
		using var writer = new BinaryWriter(stream);
		for (int i = 0; i < count; ++i)
		{
			int expected = (i + tick / FastSpriteComponentComparison.TicksPerFrame) % mFrames.Length;
			Sprite sprite = fast ? mFast[i].sprite : mNative[i].spriteRenderer.sprite;
			if (sprite != mFrames[expected] || (fast && mAnimators[i].currentFrame != expected))
			{
				throw new InvalidOperationException($"{name} actor {i} at tick {tick}: expected {expected}, actual {sprite?.name}");
			}
			writer.Write(expected);
			if (!hasColliders) { continue; }
			int pathCount = sprite.GetPhysicsShapeCount();
			writer.Write(pathCount);
			paths += pathCount;
			if (fast)
			{
				var follower = mFollowers[i];
				if (pathCount == 0 || follower.collider != mBodies[i] || mBodies[i].enabled ||
					!readTriggerShapes(follower, shapes))
				{
					throw new InvalidOperationException($"Missing LowLevelPhysics2D trigger on actor {i}");
				}
			}
			else
			{
				var polygon = mNative[i].polygon;
				if (pathCount == 0 || polygon.GetShapes(shapes) == 0 || !polygon.OverlapPoint(polygon.transform.position))
				{
					throw new InvalidOperationException($"Missing collision outline on actor {i}");
				}
				if (polygon.pathCount != pathCount) { throw new InvalidOperationException($"Collider path count on actor {i}"); }
				for (int p = 0; p < pathCount; ++p)
				{
					polygon.GetPath(p, points);
					sprite.GetPhysicsShape(p, outline);
					if (points.Count != outline.Count) { throw new InvalidOperationException($"Collider point count on actor {i}"); }
					for (int j = 0; j < points.Count; ++j)
					{
						Vector2 expectedPoint = outline[j];
						if ((i % mColumns & 1) != 0) { expectedPoint.x = -expectedPoint.x; }
						if (!points[j].Equals(expectedPoint)) { throw new InvalidOperationException($"Stale collider on {name} actor {i}, tick {tick}"); }
					}
				}
			}
			writeHulls(shapes, vertices, hulls, writer);
		}
		if (mMasked)
		{
			foreach (Transform mask in mMasks)
			{
				writer.Write(mask.localPosition.x);
				writer.Write(mask.localPosition.y);
			}
		}
		stream.Position = 0;
		using var sha = SHA256.Create();
		return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
	}

	private static bool readTriggerShapes(FastSpriteCollider2D follower, PhysicsShapeGroup2D shapes)
	{
		var body = follower.triggerBody;
		Vector2 center = follower.transform.position;
		if (!body.isValid || !body.position.Equals(center)) { return false; }
		using var fixtures = body.GetShapes(Allocator.Temp);
		foreach (var fixture in fixtures)
		{
			if (!fixture.isTrigger || fixture.callbackTarget != follower) { return false; }
		}
		return follower.GetShapes(shapes) == fixtures.Length && follower.OverlapPoint(center);
	}

	private static void writeHulls(PhysicsShapeGroup2D shapes, List<long> vertices, List<ulong> hulls, BinaryWriter writer)
	{
		// Collider2D.GetShapes uses the attached body's local space. Convex hull order
		// and the first vertex can vary across collider types.
		const float units = 10000.0f;
		hulls.Clear();
		for (int i = 0; i < shapes.shapeCount; ++i)
		{
			PhysicsShape2D shape = shapes.GetShape(i);
			vertices.Clear();
			for (int j = 0; j < shape.vertexCount; ++j)
			{
				Vector2 v = shapes.GetShapeVertex(i, j);
				vertices.Add(((long)Mathf.RoundToInt(v.x * units) << 32) | (uint)Mathf.RoundToInt(v.y * units));
			}
			vertices.Sort();
			ulong hash = (ulong)shape.shapeType;
			foreach (long vertex in vertices) { hash = unchecked((hash ^ (ulong)vertex) * 1099511628211UL); }
			hulls.Add(hash ^ (uint)Mathf.RoundToInt(shape.radius * units));
		}
		hulls.Sort();
		writer.Write(hulls.Count);
		foreach (ulong hull in hulls) { writer.Write(hull); }
	}

	public void deactivate()
	{
		mRoot.SetActive(false);
	}
}
