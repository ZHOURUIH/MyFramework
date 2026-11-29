using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
#if UNITY_6000_3_OR_NEWER
using Unity.Collections;
using UnityEngine.LowLevelPhysics2D;
#endif
#if UNITY_EDITOR && FASTGUI_TEST_ANIMATION
using UnityEngine.Animations;
using UnityEngine.Playables;
#endif

public class FastSpriteComponentTests
{
	private const int WIDTH = 1280;
	private const int HEIGHT = 960;
	private GameObject mRoot;
	private FastSpriteRenderSystem mSystem;
	private FastSpriteRenderer mRenderer;
	private Camera mCamera;
	private RenderTexture mTarget;
	private Texture2D mReadback;
	private readonly List<Object> mAssets = new();

	[SetUp]
	public void setUp()
	{
		mRoot = new GameObject("Sprite component tests");
		mSystem = child("System").AddComponent<FastSpriteRenderSystem>();
		mRenderer = child("Sprite").AddComponent<FastSpriteRenderer>();
	}

	[TearDown]
	public void tearDown()
	{
		if (mCamera != null) { mCamera.targetTexture = null; }
		Object.DestroyImmediate(mRoot);
		for (int i = mAssets.Count - 1; i >= 0; --i) { Object.DestroyImmediate(mAssets[i]); }
		mAssets.Clear();
	}

	private GameObject child(string name)
	{
		var go = new GameObject(name);
		go.transform.SetParent(mRoot.transform, false);
		return go;
	}

	private Sprite sprite(Vector2 pivot, bool pattern = false)
	{
		var texture = new Texture2D(16, 16, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
		mAssets.Add(texture);
		var pixels = new Color32[16 * 16];
		for (int y = 0; y < 16; ++y)
		{
			for (int x = 0; x < 16; ++x)
			{
				pixels[y * 16 + x] = pattern ? new Color32((byte)(x * 16), (byte)(y * 16), 255, (byte)(x < 8 ? 64 : 255)) : (Color32)Color.white;
			}
		}
		texture.SetPixels32(pixels);
		texture.Apply();
		Sprite asset = Sprite.Create(texture, new Rect(0, 0, 16, 16), pivot, 8, 0, SpriteMeshType.FullRect, new Vector4(2, 4, 5, 3));
		mAssets.Add(asset);
		return asset;
	}

	private void camera()
	{
		mCamera = child("Camera").AddComponent<Camera>();
		mCamera.enabled = false;
		mCamera.transform.position = new Vector3(0, 0, -10);
		mCamera.orthographic = true;
		mCamera.orthographicSize = 7.5f;
		mCamera.clearFlags = CameraClearFlags.SolidColor;
		mCamera.backgroundColor = Color.black;
		mCamera.allowHDR = false;
		mCamera.allowMSAA = false;
		mCamera.renderingPath = RenderingPath.Forward;
		mTarget = new RenderTexture(WIDTH, HEIGHT, 24, RenderTextureFormat.ARGB32);
		mAssets.Add(mTarget);
		mCamera.targetTexture = mTarget;
		mReadback = new Texture2D(WIDTH, HEIGHT, TextureFormat.RGBA32, false);
		mAssets.Add(mReadback);
		mSystem.setSortCamera(mCamera);
	}

	private void render()
	{
		mSystem.flushNow();
		mCamera.Render();
		RenderTexture previous = RenderTexture.active;
		RenderTexture.active = mTarget;
		mReadback.ReadPixels(new Rect(0, 0, WIDTH, HEIGHT), 0, 0);
		RenderTexture.active = previous;
	}

	private void expectGreen(int x, bool visible, string state)
	{
		Color32 pixel = mReadback.GetPixel(WIDTH / 2 + x, HEIGHT / 2);
		Assert.That(pixel.g, Is.EqualTo(visible ? 255 : 0), state + " at x=" + x);
		Assert.That(pixel.r, Is.Zero, state + " red");
	}

	[TestCase(FastSpriteBackendMode.CompatMesh)]
	[TestCase(FastSpriteBackendMode.GPUDrivenDirect)]
	[TestCase(FastSpriteBackendMode.GPUDrivenIndirect)]
	public void maskClipsTheActualFrame(FastSpriteBackendMode backend)
	{
		camera();
		mSystem.setBackendMode(backend);
		mSystem.setGPUDrivenProceduralEnabled(backend != FastSpriteBackendMode.CompatMesh);
		mSystem.setProfileStatsEnabled(true);
		var source = new Material(Shader.Find("Sprites/Default"));
		mAssets.Add(source);
		mRenderer.sharedMaterial = source;
		mRenderer.sprite = sprite(Vector2.one * 0.5f);
		mRenderer.color = Color.green;
		mRenderer.maskInteraction = SpriteMaskInteraction.VisibleInsideMask;
		var mask = child("Mask").AddComponent<FastSpriteMask>();
		mask.sprite = sprite(Vector2.one * 0.5f, true);
		mask.alphaCutoff = 0.5f;
		render();
		FastSpriteBackendMode expectedBackend = GraphicsSettings.currentRenderPipeline == null ? backend : FastSpriteBackendMode.CompatMesh;
		Assert.That(mSystem.getResolvedBackendMode(), Is.EqualTo(expectedBackend));
		Assert.That(mSystem.getLastProfile().mGPUDrivenActive, Is.EqualTo(expectedBackend == FastSpriteBackendMode.CompatMesh ? 0 : 1));
		expectGreen(-32, false, "inside");
		expectGreen(32, true, "inside");
		source.color = Color.black;
		mSystem.refreshMaterial(source);
		render();
		expectGreen(32, false, "shared tint changed");
		source.color = Color.white;
		mSystem.refreshMaterial(source);
		mRenderer.maskInteraction = SpriteMaskInteraction.VisibleOutsideMask;
		render();
		expectGreen(-32, true, "outside");
		expectGreen(32, false, "outside");
		mRenderer.maskChannel = FastSpriteMaskChannel.Channel2;
		render();
		expectGreen(32, true, "independent channel");
		mask.channel = FastSpriteMaskChannel.Channel2;
		mask.transform.localScale = new Vector3(-1, 1, 1);
		render();
		expectGreen(-32, false, "mirrored mask");
		expectGreen(32, true, "mirrored mask");
		mask.enabled = false;
		render();
		expectGreen(-32, true, "disabled mask");
		mRenderer.maskInteraction = SpriteMaskInteraction.VisibleInsideMask;
		render();
		expectGreen(-32, false, "empty channel");
		mRenderer.maskInteraction = SpriteMaskInteraction.None;
		render();
		expectGreen(-32, true, "interaction removed");
	}

	[Test]
	public void offCentreSpriteMirrorsAboutItsPivot([Values] SpriteDrawMode mode, [Values(false, true)] bool flipY)
	{
		camera();
		mRenderer.sprite = sprite(new Vector2(0.25f, 0.75f), true);
		mRenderer.drawMode = mode;
		mRenderer.size = new Vector2(4, 3);
		render();
		Color32[] before = mReadback.GetPixels32();
		Bounds bounds = mRenderer.localBounds;
		mRenderer.flipX = true;
		mRenderer.flipY = flipY;
		render();
		Vector3 center = new(-bounds.center.x, flipY ? -bounds.center.y : bounds.center.y, bounds.center.z);
		Assert.That(mRenderer.localBounds.center, Is.EqualTo(center));
		Assert.That(mRenderer.bounds.center, Is.EqualTo(center));
		Color32[] after = mReadback.GetPixels32();
		int differences = 0;
		int visible = 0;
		for (int i = 0; i < before.Length; ++i)
		{
			if (before[i].b != 0) { ++visible; }
			int y = i / WIDTH;
			int other = (flipY ? HEIGHT - 1 - y : y) * WIDTH + WIDTH - 1 - i % WIDTH;
			if (!before[i].Equals(after[other])) { ++differences; }
		}
		Assert.That(visible, Is.GreaterThan(1000));
		Assert.That(differences, Is.Zero, "mirrored pixel count");
	}

	[Test]
	public void masksCombineTheirImportedMeshesOnTheSameChannel()
	{
		camera();
		mRenderer.sprite = sprite(Vector2.one * 0.5f);
		mRenderer.color = Color.green;
		mRenderer.maskInteraction = SpriteMaskInteraction.VisibleInsideMask;
		Sprite triangle = sprite(Vector2.one * 0.5f);
		triangle.OverrideGeometry(new[] { Vector2.zero, new Vector2(0, 16), new Vector2(16, 16) }, new ushort[] { 0, 1, 2 });
		var first = child("Left mask").AddComponent<FastSpriteMask>();
		first.sprite = triangle;
		var second = child("Right mask").AddComponent<FastSpriteMask>();
		second.transform.localScale = new Vector3(-1, -1, 1);
		second.sprite = triangle;
		render();
		expectGreen(-32, true, "union");
		expectGreen(32, true, "union");
		second.sprite = null;
		render();
		expectGreen(-32, true, "left silhouette");
		expectGreen(32, false, "left silhouette");
		second.sprite = triangle;
		second.channel = FastSpriteMaskChannel.Channel2;
		mRenderer.maskChannel = second.channel;
		render();
		expectGreen(-32, false, "right silhouette");
		expectGreen(32, true, "right silhouette");
	}

	[Test]
	public void sharedMaskMeshAndMaterialKeepCutoffsIndependent()
	{
		camera();
		mRenderer.sprite = sprite(Vector2.one * 0.5f);
		mRenderer.transform.localScale = new Vector3(2, 1, 1);
		mRenderer.color = Color.green;
		mRenderer.maskInteraction = SpriteMaskInteraction.VisibleInsideMask;
		Sprite aperture = sprite(Vector2.one * 0.5f, true);
		var left = child("Left mask").AddComponent<FastSpriteMask>();
		var right = child("Right mask").AddComponent<FastSpriteMask>();
		left.transform.localPosition = Vector3.left;
		right.transform.localPosition = Vector3.right;
		left.sprite = right.sprite = aperture;
		left.alphaCutoff = 0.2f;
		right.alphaCutoff = 0.5f;
		Assert.That(left.GetComponentInChildren<MeshFilter>().sharedMesh, Is.SameAs(right.GetComponentInChildren<MeshFilter>().sharedMesh));
		Assert.That(left.GetComponentInChildren<MeshRenderer>().sharedMaterial, Is.SameAs(right.GetComponentInChildren<MeshRenderer>().sharedMaterial));
		render();
		expectGreen(-96, true, "left low cutoff");
		expectGreen(32, false, "right high cutoff");
		expectGreen(96, true, "right opaque part");
		left.alphaCutoff = 0.8f;
		right.alphaCutoff = 0.1f;
		render();
		expectGreen(-96, false, "left high cutoff");
		expectGreen(32, true, "right low cutoff");
	}

	[Test]
	public void simpleSpriteMatchesUnityWithAnOffsetPivot()
	{
		camera();
		mRenderer.sprite = sprite(new Vector2(0.25f, 0.75f), true);
		mRenderer.flipX = true;
		render();
		Color32[] fast = mReadback.GetPixels32();
		mRenderer.enabled = false;
		var native = mRenderer.gameObject.AddComponent<SpriteRenderer>();
		native.sprite = mRenderer.sprite;
		native.flipX = true;
		render();
		Color32[] reference = mReadback.GetPixels32();
		int differences = 0;
		int visible = 0;
		for (int i = 0; i < reference.Length; ++i)
		{
			if (reference[i].b != 0) { ++visible; }
			if (!fast[i].Equals(reference[i])) { ++differences; }
		}
		Assert.That(visible, Is.GreaterThan(1000));
		Assert.That(differences, Is.Zero);
	}

	[Test]
	public void colliderTracksShapePathsFlipResizeAndEmptySprites()
	{
		Sprite asset = sprite(new Vector2(0.25f, 0.75f));
		asset.OverridePhysicsShape(new List<Vector2[]>
		{
			new[] { new Vector2(1, 1), new Vector2(5, 1), new Vector2(2, 5) },
			new[] { new Vector2(9, 8), new Vector2(12, 8), new Vector2(10, 11) },
		});
		var follower = mRenderer.gameObject.AddComponent<FastSpriteCollider2D>();
		var polygon = mRenderer.GetComponent<PolygonCollider2D>();
		mRenderer.sprite = asset;
		Assert.That(polygon.pathCount, Is.EqualTo(2));
		for (int i = 0; i < 2; ++i)
		{
			var expected = new List<Vector2>();
			asset.GetPhysicsShape(i, expected);
			CollectionAssert.AreEqual(expected, polygon.GetPath(i));
		}
		Vector2[] old = polygon.GetPath(1);
		mRenderer.flipX = true;
		Vector2[] mirrored = polygon.GetPath(1);
		for (int i = 0; i < old.Length; ++i)
		{
			Assert.That(mirrored[i], Is.EqualTo(new Vector2(-old[i].x, old[i].y)));
		}
		mRenderer.drawMode = SpriteDrawMode.Tiled;
		mRenderer.size = new Vector2(7, 3);
		Assert.That(polygon.pathCount, Is.EqualTo(1));
		Assert.That(polygon.GetPath(0)[0], Is.EqualTo((Vector2)mRenderer.localBounds.min));
		Physics2D.SyncTransforms();
		Assert.That(polygon.OverlapPoint(mRenderer.bounds.center), Is.True);
		mRenderer.drawMode = SpriteDrawMode.Simple;
		follower.shape = FastSpriteColliderShape.Bounds;
		Assert.That(polygon.GetPath(0).Length, Is.EqualTo(4));
		mRenderer.sprite = null;
		Assert.That(polygon.pathCount, Is.Zero);
	}

	[Test]
	public void cachedColliderMatchesPolygonAndReadsOverriddenShapes()
	{
		var custom = mRenderer.gameObject.AddComponent<CustomCollider2D>();
		var follower = mRenderer.gameObject.AddComponent<FastSpriteCollider2D>();
		Assert.That(mRenderer.GetComponent<PolygonCollider2D>() == null, Is.True);
		var polygon = child("Reference Polygon").AddComponent<PolygonCollider2D>();
		polygon.transform.localScale = custom.transform.localScale = new Vector3(-1.3f, 2.1f, 1);
		Assert.That(follower.collider, Is.SameAs(custom));
		follower.offset = polygon.offset = new Vector2(0.07f, -0.13f);
		Assert.That(custom.offset, Is.EqualTo(polygon.offset));
		Sprite first = sprite(Vector2.one * 0.5f);
		Sprite second = sprite(Vector2.one * 0.5f);
		var shapes = new List<Vector2[]>
		{
			new[] { new Vector2(1, 2), new Vector2(6, 2), new Vector2(6, 5), new Vector2(3, 4), new Vector2(1, 5) },
			new[] { new Vector2(9, 7), new Vector2(14, 7), new Vector2(11, 14) },
		};
		first.OverridePhysicsShape(shapes);
		second.OverridePhysicsShape(new List<Vector2[]> { shapes[1] });
		var points = new List<Vector2>();
		void check(Sprite asset)
		{
			mRenderer.sprite = asset;
			polygon.pathCount = asset.GetPhysicsShapeCount();
			for (int i = 0; i < polygon.pathCount; ++i)
			{
				asset.GetPhysicsShape(i, points);
				for (int j = 0; j < points.Count; ++j)
				{
					Vector2 p = points[j];
					points[j] = new Vector2(mRenderer.flipX ? -p.x : p.x, mRenderer.flipY ? -p.y : p.y);
				}
				polygon.SetPath(i, points);
			}
			Physics2D.SyncTransforms();
			int hits = 0;
			for (int y = -24; y <= 24; ++y)
			{
				for (int x = -24; x <= 24; ++x)
				{
					Vector2 sample = new(x * 0.091f + 0.014f, y * 0.117f + 0.011f);
					bool native = polygon.OverlapPoint(sample);
					if (native) { ++hits; }
					Assert.That(follower.OverlapPoint(sample), Is.EqualTo(native), sample.ToString());
				}
			}
			Assert.That(hits, Is.GreaterThan(0));
		}
		check(first);
		mRenderer.flipX = mRenderer.flipY = true;
		check(second);
		shapes.RemoveAt(0);
		first.OverridePhysicsShape(shapes);
		check(first);
		follower.shape = FastSpriteColliderShape.Bounds;
		Assert.That(custom.OverlapPoint(mRenderer.bounds.center), Is.True);
		Assert.That(follower.bounds, Is.EqualTo(custom.bounds));
		var actual = new PhysicsShapeGroup2D();
		Assert.That(follower.GetShapes(actual), Is.EqualTo(1));
		Vector2 query = new(100, -75);
		Assert.That(follower.ClosestPoint(query), Is.EqualTo(custom.ClosestPoint(query)));
		mRenderer.sprite = null;
		Assert.That(custom.customShapeCount, Is.Zero);
	}

#if UNITY_6000_3_OR_NEWER
	[TestCase(false)]
	[TestCase(true)]
	public void triggerWorldCallsExistingUnityMessagesOnBothObjects(bool reuseAuthoredCollider)
	{
		var world = child("Trigger world").AddComponent<FastSpriteTriggerWorld2D>();
		world.simulateInFixedUpdate = false;
		var fastBody = child("Fast Rigidbody").AddComponent<Rigidbody2D>();
		fastBody.transform.SetParent(world.transform, false);
		fastBody.simulated = false;
		mRenderer.transform.SetParent(fastBody.transform, false);
		var fastProbe = mRenderer.gameObject.AddComponent<FastSpriteTriggerMessageProbe>();
		fastProbe.enabled = false;
		var parentProbe = fastBody.gameObject.AddComponent<FastSpriteTriggerMessageProbe>();
		var authored = reuseAuthoredCollider ? mRenderer.gameObject.AddComponent<BoxCollider2D>() : null;
		if (authored != null) { authored.isTrigger = true; }
		var follower = mRenderer.gameObject.AddComponent<FastSpriteCollider2D>();
		follower.shape = FastSpriteColliderShape.Bounds;
		Sprite image = sprite(Vector2.one * 0.5f);
		mRenderer.sprite = image;
		Assert.That(follower.collider, Is.SameAs(authored));

		var visitorOwner = child("Visitor Rigidbody").AddComponent<Rigidbody2D>();
		visitorOwner.simulated = false;
		var visitorProbe = visitorOwner.gameObject.AddComponent<FastSpriteTriggerMessageProbe>();
		var visitor = child("Visitor collider").AddComponent<CircleCollider2D>();
		visitor.transform.SetParent(visitorOwner.transform, false);
		visitor.gameObject.tag = "Player";
		var visitorChildProbe = visitor.gameObject.AddComponent<FastSpriteTriggerMessageProbe>();
		var definition = PhysicsBodyDefinition.defaultDefinition;
		definition.type = PhysicsBody.BodyType.Dynamic;
		definition.gravityScale = 0;
		var visitorBody = world.world.CreateBody(definition);
		visitorBody.callbackTarget = visitor;
		var fixture = PhysicsShapeDefinition.defaultDefinition;
		fixture.triggerEvents = true;
		var shape = visitorBody.CreateShape(new CircleGeometry { radius = 0.2f }, fixture);
		shape.callbackTarget = visitor;
		visitorBody.CreateShape(new CircleGeometry { radius = 0.1f }, fixture);

		void step(int enters, int exits)
		{
			world.Simulate(1.0f / 60);
			Assert.That(fastProbe.enters, Is.EqualTo(enters),
				$"disabled receiver on sprite, raw enters {world.world.triggerBeginEvents.Length}, parent {parentProbe.enters}, visitor {visitorProbe.enters}");
			Assert.That(fastProbe.exits, Is.EqualTo(exits), "disabled receiver on sprite");
			Assert.That(parentProbe.enters, Is.EqualTo(enters), "receiver on trigger Rigidbody2D");
			Assert.That(parentProbe.exits, Is.EqualTo(exits), "receiver on trigger Rigidbody2D");
			Assert.That(visitorProbe.enters, Is.EqualTo(enters), "receiver on visitor Rigidbody2D");
			Assert.That(visitorProbe.exits, Is.EqualTo(exits), "receiver on visitor Rigidbody2D");
			Assert.That(visitorChildProbe.enters + visitorChildProbe.exits, Is.Zero);
		}

		step(1, 0);
		var reference = follower.collider;
		Assert.That(mRenderer.GetComponents<Collider2D>().Length, Is.EqualTo(1));
		if (authored != null) { Assert.That(reference, Is.SameAs(authored)); }
		Assert.That(fastProbe.other, Is.SameAs(visitor));
		Assert.That(fastProbe.other.CompareTag("Player"), Is.True);
		Assert.That(parentProbe.other, Is.SameAs(visitor));
		Assert.That(visitorProbe.other, Is.SameAs(reference));
		Assert.That(reference.gameObject, Is.SameAs(mRenderer.gameObject));
		Assert.That(reference.attachedRigidbody, Is.SameAs(fastBody));
		Assert.That(reference.enabled, Is.False);
		shape.Destroy();
		step(1, 0);
		mRenderer.sprite = null;
		step(1, 1);
		Assert.That(visitorProbe.other, Is.SameAs(reference));
		mRenderer.sprite = image;
		step(2, 1);
		Assert.That(visitorProbe.other, Is.SameAs(reference));
		follower.enabled = false;
		if (authored != null) { Assert.That(authored.enabled, Is.True); }
		step(2, 2);
		follower.enabled = true;
		step(3, 2);
		Assert.That(follower.collider, Is.SameAs(reference));
	}

#if UNITY_EDITOR
	[TestCase(false)]
	[TestCase(true)]
	public void triggerWorldSelectsAnEnabledTriggerAndKeepsTheOverride(bool useOverride)
	{
		var world = child("Trigger world").AddComponent<FastSpriteTriggerWorld2D>();
		mRenderer.transform.SetParent(world.transform, false);
		mRenderer.gameObject.SetActive(false);
		var solid = mRenderer.gameObject.AddComponent<BoxCollider2D>();
		var circle = mRenderer.gameObject.AddComponent<CircleCollider2D>();
		circle.isTrigger = true;
		var polygon = mRenderer.gameObject.AddComponent<PolygonCollider2D>();
		polygon.isTrigger = true;
		Collider2D chosen = useOverride ? circle : polygon;
		Collider2D other = useOverride ? polygon : circle;
		chosen.offset = new Vector2(0.25f, -0.5f);
		var follower = mRenderer.gameObject.AddComponent<FastSpriteCollider2D>();
		if (useOverride)
		{
			var serialized = new UnityEditor.SerializedObject(follower);
			serialized.FindProperty("mTriggerMessageCollider").objectReferenceValue = chosen;
			serialized.ApplyModifiedPropertiesWithoutUndo();
		}
		mRenderer.gameObject.SetActive(true);
		Assert.That(follower.triggerBody.isValid, Is.True);
		Assert.That(follower.triggerBody.position, Is.EqualTo(chosen.offset));
		Assert.That(follower.collider, Is.SameAs(chosen));
		Assert.That(chosen.enabled, Is.False);
		Assert.That(other.enabled && solid.enabled, Is.True);
		follower.enabled = false;
		Assert.That(chosen.enabled, Is.True);
		if (!useOverride)
		{
			circle.enabled = polygon.enabled = false;
			follower.enabled = true;
			Assert.That(follower.triggerBody.isValid, Is.False);
			Assert.That(solid.enabled, Is.True);
			Assert.That(circle.enabled || polygon.enabled, Is.False);
		}
	}
#endif

	[Test]
	public void triggerWorldQueriesUseTheCurrentPoseAndOffset()
	{
		var world = child("Trigger world").AddComponent<FastSpriteTriggerWorld2D>();
		var native = child("Reference collider").AddComponent<PolygonCollider2D>();
		mRenderer.transform.SetParent(world.transform, false);
		var follower = mRenderer.gameObject.AddComponent<FastSpriteCollider2D>();
		mRenderer.sprite = sprite(Vector2.one * 0.5f);
		follower.shape = FastSpriteColliderShape.Bounds;
		native.SetPath(0, new[] { new Vector2(-1, -1), new Vector2(-1, 1), new Vector2(1, 1), new Vector2(1, -1) });
		var position = new Vector3(2.5f, 0.75f, 0);
		var rotation = Quaternion.Euler(0, 0, 32);
		native.transform.SetPositionAndRotation(position, rotation);
		mRenderer.transform.SetPositionAndRotation(position, rotation);
		native.transform.localScale = mRenderer.transform.localScale = new Vector3(1.5f, 0.75f, 1);
		follower.offset = native.offset = new Vector2(0.35f, -0.45f);
		Physics2D.SyncTransforms();
		world.SyncTransforms();
		Assert.That(follower.collider == null, Is.True);
		Assert.That(follower.offset, Is.EqualTo(native.offset));
		Assert.That(Vector2.Distance(follower.bounds.center, native.bounds.center), Is.LessThan(0.0001f));
		Assert.That(Vector2.Distance(follower.bounds.size, native.bounds.size), Is.LessThan(0.0001f));
		Vector2 center = native.transform.TransformPoint(native.offset);
		Vector2 outside = native.transform.TransformPoint(native.offset + new Vector2(2.0f, 0.25f));
		Assert.That(follower.OverlapPoint(center), Is.True);
		Assert.That(follower.OverlapPoint(outside), Is.False);
		Assert.That(follower.ClosestPoint(center), Is.EqualTo(center));
		Vector2 edge = native.transform.TransformPoint(native.offset + new Vector2(1, 0.25f));
		Assert.That(Vector2.Distance(follower.ClosestPoint(outside), edge), Is.LessThan(0.0001f));
		var shapes = new PhysicsShapeGroup2D();
		Assert.That(follower.GetShapes(shapes), Is.EqualTo(1));
		for (int i = 0; i < shapes.GetShape(0).vertexCount; ++i)
		{
			Vector3 vertex = shapes.localToWorldMatrix.MultiplyPoint3x4(shapes.GetShapeVertex(0, i));
			Vector2 local = (Vector2)native.transform.InverseTransformPoint(vertex) - native.offset;
			Assert.That(Mathf.Abs(local.x), Is.EqualTo(1).Within(0.0001f));
			Assert.That(Mathf.Abs(local.y), Is.EqualTo(1).Within(0.0001f));
		}
		mRenderer.sprite = null;
		Assert.That(follower.GetShapes(shapes), Is.Zero);
		Assert.That(follower.OverlapPoint(center), Is.False);
	}

	[Test]
	public void triggerWorldUpdatesRealContactsOnTheSpriteChangeFrame()
	{
		var group = child("Trigger world").AddComponent<FastSpriteTriggerWorld2D>();
		group.simulateInFixedUpdate = false;
		mRenderer.transform.SetParent(group.transform, false);
		var follower = mRenderer.gameObject.AddComponent<FastSpriteCollider2D>();
		var native = child("Native trigger").AddComponent<PolygonCollider2D>();
		native.isTrigger = true;
		native.gameObject.AddComponent<Rigidbody2D>().bodyType = RigidbodyType2D.Kinematic;
		var visitor = child("Native visitor").AddComponent<CircleCollider2D>();
		visitor.radius = 0.05f;
		visitor.gameObject.AddComponent<Rigidbody2D>().gravityScale = 0.0f;
		Sprite first = sprite(Vector2.one * 0.5f);
		Sprite second = sprite(Vector2.one * 0.5f);
		first.OverridePhysicsShape(new List<Vector2[]>
		{
			new[] { new Vector2(1, 2), new Vector2(7, 2), new Vector2(7, 14), new Vector2(1, 14) },
		});
		var rightOutline = new List<Vector2[]>
		{
			new[] { new Vector2(9, 2), new Vector2(15, 2), new Vector2(15, 14), new Vector2(9, 14) },
		};
		second.OverridePhysicsShape(rightOutline);
		var points = new List<Vector2>();
		first.GetPhysicsShape(0, points);
		Vector2 sample = (points[0] + points[2]) * 0.5f;
		visitor.transform.position = sample;
		var definition = PhysicsBodyDefinition.defaultDefinition;
		definition.type = PhysicsBody.BodyType.Dynamic;
		definition.position = sample;
		definition.gravityScale = 0.0f;
		var shapeDefinition = PhysicsShapeDefinition.defaultDefinition;
		shapeDefinition.triggerEvents = true;
		var world = group.world;
		var visitorBody = world.CreateBody(definition);
		var lowVisitor = visitorBody.CreateShape(new CircleGeometry { radius = visitor.radius }, shapeDefinition);
		visitorBody.CreateShape(new CircleGeometry { radius = visitor.radius * 0.5f }, shapeDefinition);
		int enters = 0;
		int exits = 0;
		follower.triggerEnter2D += other =>
		{
			Assert.That(other, Is.EqualTo(visitorBody));
			++enters;
		};
		follower.triggerExit2D += other =>
		{
			Assert.That(other, Is.EqualTo(visitorBody));
			++exits;
		};
		var triggerBody = follower.triggerBody;
		Assert.That(triggerBody.isValid, Is.True);
		Assert.That(follower.GetComponent<Collider2D>() == null, Is.True);
		SimulationMode2D previous = Physics2D.simulationMode;
		Physics2D.simulationMode = SimulationMode2D.Script;
		try
		{
			void step(Sprite asset, bool overlap)
			{
				asset.GetPhysicsShape(0, points);
				native.SetPath(0, points);
				mRenderer.sprite = asset;
				Physics2D.SyncTransforms();
				using var active = triggerBody.GetShapes(Allocator.Temp);
				Assert.That(active.Length, Is.EqualTo(1));
				Assert.That(native.OverlapPoint(sample), Is.EqualTo(overlap));
				Assert.That(active[0].OverlapPoint(sample), Is.EqualTo(overlap));
				Physics2D.Simulate(1.0f / 60);
				int expectedEnters = enters + (overlap ? 1 : 0);
				int expectedExits = exits + (overlap ? 0 : 1);
				group.Simulate(1.0f / 60);
				Assert.That(native.IsTouching(visitor), Is.EqualTo(overlap));
				Assert.That(enters, Is.EqualTo(expectedEnters));
				Assert.That(exits, Is.EqualTo(expectedExits));
				int transitions = 0;
				if (overlap)
				{
					foreach (var e in world.triggerBeginEvents)
					{
						if (e.triggerShape == active[0] && e.visitorShape == lowVisitor) { ++transitions; }
					}
				}
				else
				{
					foreach (var e in world.triggerEndEvents)
					{
						if (e.triggerShape == active[0] && e.visitorShape == lowVisitor) { ++transitions; }
					}
				}
				Assert.That(transitions, Is.EqualTo(1));
			}
			step(first, true);
			group.Simulate(1.0f / 60);
			Assert.That(enters, Is.EqualTo(1));
			Assert.That(exits, Is.Zero);
			step(second, false);
			step(first, true);
			first.OverridePhysicsShape(rightOutline);
			follower.refresh();
			step(first, false);
			follower.enabled = false;
			Assert.That(triggerBody.isValid, Is.False);
			follower.enabled = true;
			Assert.That(follower.triggerBody.isValid, Is.True);
		}
		finally
		{
			Physics2D.simulationMode = previous;
		}
	}
#endif

	[Test]
	public void flipbookHandlesSkippedFramesEndpointsAndPooling()
	{
		var a = mRenderer.gameObject.AddComponent<FastSpriteAnimator>();
		Sprite[] frames = { sprite(Vector2.zero), sprite(Vector2.zero), sprite(Vector2.zero) };
		a.setFrames(frames);
		a.framesPerSecond = 4;
		a.play();
		a.advance(1.0f);
		Assert.That(mRenderer.sprite, Is.SameAs(frames[1]));
		a.playbackMode = FastSpritePlaybackMode.PingPong;
		a.play();
		a.advance(0.75f);
		Assert.That(a.currentFrame, Is.EqualTo(1));
		a.advance(0.25f);
		Assert.That(a.currentFrame, Is.Zero);
		a.pause();
		a.advance(0.5f);
		Assert.That(a.currentFrame, Is.Zero);
		a.resume();
		a.advance(0.5f);
		Assert.That(a.currentFrame, Is.EqualTo(2));
		a.playbackMode = FastSpritePlaybackMode.Once;
		a.play();
		a.advance(12);
		Assert.That(a.isPlaying, Is.False);
		Assert.That(mRenderer.sprite, Is.SameAs(frames[2]));
		a.gameObject.SetActive(false);
		a.gameObject.SetActive(true);
		Assert.That(a.isPlaying, Is.True);
		Assert.That(mRenderer.sprite, Is.SameAs(frames[0]));
		a.setFrames(null);
		Assert.That(a.isPlaying, Is.False);
		Assert.That(mRenderer.sprite, Is.Null);
	}

#if UNITY_EDITOR && FASTGUI_TEST_ANIMATION
	[Test]
	public void animationClipUpdatesSpriteTextureColorAndCollider()
	{
		camera();
		var first = sprite(Vector2.one * 0.5f);
		var next = sprite(new Vector2(0.25f, 0.5f));
		mRenderer.sprite = first;
		mRenderer.gameObject.AddComponent<FastSpriteCollider2D>().shape = FastSpriteColliderShape.Bounds;
		render();
		int changes = 0;
		mRenderer.RegisterSpriteChangeCallback(_ => ++changes);
		var clip = new AnimationClip();
		mAssets.Add(clip);
		var binding = UnityEditor.EditorCurveBinding.PPtrCurve("", typeof(FastSpriteRenderer), "mSprite");
		UnityEditor.AnimationUtility.SetObjectReferenceCurve(clip, binding, new[]
		{
			new UnityEditor.ObjectReferenceKeyframe { time = 0, value = first },
			new UnityEditor.ObjectReferenceKeyframe { time = 0.5f, value = next },
		});
		foreach (string property in new[] { "mColor.r", "mColor.b" })
		{
			UnityEditor.AnimationUtility.SetEditorCurve(clip, UnityEditor.EditorCurveBinding.FloatCurve("", typeof(FastSpriteRenderer), property),
				AnimationCurve.Constant(0, 1, 0));
		}
		var animator = mRenderer.gameObject.AddComponent<Animator>();
		animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
		var graph = PlayableGraph.Create("Sprite clip test");
		try
		{
			graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
			var playable = AnimationClipPlayable.Create(graph, clip);
			AnimationPlayableOutput.Create(graph, "Sprite", animator).SetSourcePlayable(playable);
			graph.Play();
			graph.Evaluate(0.75f);
			render();
			Assert.That(mRenderer.sprite, Is.SameAs(next));
			Assert.That(changes, Is.EqualTo(1));
			expectGreen(80, true, "animated sprite geometry and tint");
			var polygon = mRenderer.GetComponent<PolygonCollider2D>();
			Assert.That(polygon.GetPath(0)[0], Is.EqualTo((Vector2)mRenderer.localBounds.min));
			graph.Evaluate(0);
			Assert.That(changes, Is.EqualTo(1));
		}
		finally { graph.Destroy(); }
	}
#endif

	[UnityTest]
	public IEnumerator flipbookUsesTheSelectedClockInPlayMode()
	{
		float scale = Time.timeScale;
		try
		{
			Time.timeScale = 0;
			var a = mRenderer.gameObject.AddComponent<FastSpriteAnimator>();
			a.setFrames(new[] { sprite(Vector2.zero), sprite(Vector2.zero) });
			a.framesPerSecond = 30;
			a.playbackMode = FastSpritePlaybackMode.Once;
			a.play();
			yield return new WaitForSecondsRealtime(0.15f);
			Assert.That(a.currentFrame, Is.Zero);
			a.useUnscaledTime = true;
			yield return new WaitForSecondsRealtime(0.15f);
			Assert.That(a.currentFrame, Is.EqualTo(1));
			Assert.That(a.isPlaying, Is.False);
		}
		finally { Time.timeScale = scale; }
	}
}

#if UNITY_6000_3_OR_NEWER
public sealed class FastSpriteTriggerMessageProbe : MonoBehaviour
{
	public int enters;
	public int exits;
	public Collider2D other;

	private void OnTriggerEnter2D(Collider2D source)
	{
		++enters;
		other = source;
	}

	private void OnTriggerExit2D(Collider2D source)
	{
		++exits;
		other = source;
	}
}
#endif
