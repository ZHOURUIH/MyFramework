using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.LowLevelPhysics2D;
using Debug = UnityEngine.Debug;

[DefaultExecutionOrder(11000)]
public sealed class FastSpriteComponentComparison : MonoBehaviour
{
	public const int Width = 1280, Height = 960, TicksPerFrame = 4, FramesPerSecond = 60 / TicksPerFrame;
	internal static readonly int[] Checkpoints = { 1, 4, 33, 96 };
	public Camera mCamera;
	public Sprite[] mFrames;
	public NativeComparisonSprite mNativeTemplate;
	public FastSpriteRenderer mFastTemplate;
	public SpriteMask mNativeMaskTemplate;
	public FastSpriteMask mFastMaskTemplate;
	[Min(1)] public int mColumns = 60;
	[Min(1)] public int mRows = 40;
	[Min(4)] public int mWarmupFrames = 120;
	[Min(4)] public int mSampleFrames = 240;
	[Min(1)] public int mRounds = 4;

	private readonly SpriteComparisonWorld[] mWorlds = new SpriteComparisonWorld[2];
	private SpriteComparisonWorld mActive;
	private SpriteComparisonReport mReport;
	private SpriteComparisonView mView;
	private RenderTexture mTarget;
	private ProfilerRecorder mGC, mDrawCalls;
	private int mCameraFrames, mPhysicsSteps;
	private int mReplayTick;
	private long mUpdateStart, mCameraEnd;
	private double mPhysicsMS;
	private int mOldVsync, mOldRate;
	private bool mOldBackground, mConfigured, mFinished, mQuit;
	private float mOldCapture, mOldScale;
	private SimulationMode2D mOldPhysics;
	private string mError;

	private IEnumerator Start()
	{
		var args = Environment.GetCommandLineArgs();
		mQuit = Array.IndexOf(args, "-spriteCompareQuit") >= 0;
		int arg = Array.IndexOf(args, "-spriteCompareOutput");
		string root = arg >= 0 && arg + 1 < args.Length ? args[arg + 1] :
			Application.isEditor ? Path.Combine(Application.dataPath, "../Output/SpriteComponentComparison/Runs") :
			Path.Combine(Application.persistentDataPath, "SpriteComponentComparison");
		mReport = new SpriteComparisonReport(Path.GetFullPath(Path.Combine(root, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"))));
		mView = gameObject.AddComponent<SpriteComparisonView>();
		mView.status("Preparing the 1280 x 960 comparison");
		Application.logMessageReceived += onLog;
		Camera.onPostRender += onCameraRendered;
		mOldVsync = QualitySettings.vSyncCount;
		mOldRate = Application.targetFrameRate;
		mOldScale = Time.timeScale;
		mOldCapture = Time.captureDeltaTime;
		mOldBackground = Application.runInBackground;
		mOldPhysics = Physics2D.simulationMode;
		mConfigured = true;
		QualitySettings.vSyncCount = 0;
		Application.targetFrameRate = -1;
		Application.runInBackground = true;
		Time.timeScale = 1;
		Time.captureDeltaTime = 1.0f / 60;
		Physics2D.simulationMode = SimulationMode2D.Script;
#if UNITY_EDITOR
		UnityEditor.PlayModeWindow.SetCustomRenderingResolution(Width, Height, "FastGUI Sprite Comparison");
#else
		Screen.SetResolution(Width, Height, FullScreenMode.Windowed);
#endif
		for (int i = 0; i < 60 && (Screen.width != Width || Screen.height != Height); ++i) { yield return null; }
		checkResolution();
		verifyUnityTriggerMessages();
		mTarget = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32) { name = "Sprite comparison capture" };
		mTarget.Create();
		mGC = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
		mDrawCalls = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
		yield return null;
		var calibration = new byte[256 * 1024];
		calibration[0] = 1;
		long calibrationPeak = 0;
		for (int i = 0; i < 6; ++i)
		{
			yield return null;
			if (mGC.Valid && mGC.Count > 0) { calibrationPeak = Math.Max(calibrationPeak, mGC.LastValue); }
		}
		GC.KeepAlive(calibration);
		if (calibrationPeak < calibration.Length)
		{
			throw new InvalidOperationException("GC Allocated In Frame did not detect the calibration allocation. Use a Development Player or Play Mode.");
		}
		string environment = $"Unity={Application.unityVersion}\nPlatform={Application.platform}\nDevelopment={Debug.isDebugBuild}\nOS={SystemInfo.operatingSystem}\nCPU={SystemInfo.processorType}\nGPU={SystemInfo.graphicsDeviceName}\nGraphics={SystemInfo.graphicsDeviceType}\nResolution={Screen.width}x{Screen.height}\nSprites={mColumns*mRows}\nAtlasFrames={mFrames.Length}\nFlipbookFPS={FramesPerSecond}\nSimulationHz=60\nWarmup={mWarmupFrames}\nSamples={mSampleFrames}\nRounds={mRounds}\nVSync={QualitySettings.vSyncCount}\nGCCalibrationPeakBytes={calibrationPeak}\n";
		File.WriteAllText(mReport.path("run.txt"), environment + "TriggerMessages=Passed\n");
		mWorlds[0] = new SpriteComparisonWorld(this, false);
		mWorlds[1] = new SpriteComparisonWorld(this, true);
		for (int load = 0; load < 4; ++load)
		{
			for (int side = 0; side < 2; ++side) { yield return visual(mWorlds[side], (SpriteComparisonLoad)load); }
		}
		for (int round = 0; round < mRounds; ++round)
		{
			for (int load = 0; load < 4; ++load)
			{
				for (int order = 0; order < 2; ++order)
				{
					int side = (round + order) % 2;
					yield return measure(mWorlds[side], (SpriteComparisonLoad)load, round + 1, order + 1);
				}
			}
		}
		mReport.finish();
		mFinished = true;
		restore();
		mView.show(mReport);
		Debug.Log("SPRITE_COMPARISON_COMPLETE " + mReport.directory);
		if (mQuit && !Application.isEditor) { Application.Quit(0); }
	}

	private void checkResolution()
	{
		if (Screen.width != Width || Screen.height != Height)
		{
			throw new InvalidOperationException($"Expected fixed {Width}x{Height}; got {Screen.width}x{Screen.height}.");
		}
	}

	private void verifyUnityTriggerMessages()
	{
		var root = new GameObject("Trigger message check");
		root.transform.SetParent(transform, false);
		var physics = root.AddComponent<FastSpriteTriggerWorld2D>();
		physics.simulateInFixedUpdate = false;
		var actor = new GameObject("Fast trigger");
		actor.transform.SetParent(root.transform, false);
		var original = actor.AddComponent<BoxCollider2D>();
		original.isTrigger = true;
		var probe = actor.AddComponent<SpriteComparisonTriggerProbe>();
		probe.enabled = false;
		var follower = actor.AddComponent<FastSpriteCollider2D>();
		follower.shape = FastSpriteColliderShape.Bounds;
		var renderer = actor.GetComponent<FastSpriteRenderer>();
		renderer.sprite = mFrames[0];

		var other = new GameObject("Visitor");
		other.transform.SetParent(root.transform, false);
		var collider = other.AddComponent<CircleCollider2D>();
		collider.enabled = false;
		var visitorProbe = other.AddComponent<SpriteComparisonTriggerProbe>();
		var definition = PhysicsBodyDefinition.defaultDefinition;
		definition.type = PhysicsBody.BodyType.Dynamic;
		definition.gravityScale = 0;
		definition.position = renderer.localBounds.center;
		var fixture = PhysicsShapeDefinition.defaultDefinition;
		fixture.triggerEvents = true;
		var body = physics.world.CreateBody(definition);
		body.callbackTarget = collider;
		body.CreateShape(new CircleGeometry { radius = 0.05f }, fixture);
		body.CreateShape(new CircleGeometry { radius = 0.025f }, fixture);
		physics.Simulate(1.0f / 60);
		Collider2D reference = follower.collider;
		if (reference != original || original.enabled || probe.enters != 1 || visitorProbe.enters != 1 ||
			probe.other != collider || visitorProbe.other != original)
		{
			throw new InvalidOperationException("OnTriggerEnter2D did not receive the counterpart Collider2D.");
		}

		renderer.sprite = null;
		physics.Simulate(1.0f / 60);
		if (probe.exits != 1 || visitorProbe.exits != 1 || probe.other != collider || visitorProbe.other != reference)
		{
			throw new InvalidOperationException("OnTriggerExit2D did not receive the same Collider2D after the shape was removed.");
		}
		Destroy(root);
	}

	private IEnumerator visual(SpriteComparisonWorld world, SpriteComparisonLoad load)
	{
		mView.status($"{world.name}   |   {load}   |   Checking replay images and collision paths");
		mActive = world;
		world.activate(load);
		int checkpoint = 0;
		for (int tick = 1; checkpoint < Checkpoints.Length; ++tick)
		{
			bool capture = tick == Checkpoints[checkpoint];
			if (capture) { mCamera.targetTexture = mTarget; }
			mReplayTick = tick;
			world.advance(tick);
			yield return null;
			if (capture)
			{
				mCamera.targetTexture = null;
				mReport.capture(world, load, tick, mTarget);
				++checkpoint;
			}
		}
		mActive = null;
		mReplayTick = 0;
		world.deactivate();
		yield return null;
	}

	private IEnumerator measure(SpriteComparisonWorld world, SpriteComparisonLoad load, int round, int order)
	{
		mView.status($"{world.name}   |   {load}   |   Warmup   |   Round {round} / {mRounds}");
		var samples = new SpriteComparisonSample[mSampleFrames];
		mActive = world;
		world.activate(load);
		GC.Collect();
		for (int tick = 1; tick <= mWarmupFrames; ++tick)
		{
			// Also remove the last UI frame from the counter's preceding-frame window.
			if (tick == mWarmupFrames - 2) { mView.enabled = false; }
			world.advance(tick);
			yield return null;
		}
		checkResolution();
		int renderStart = mCameraFrames;
		int physicsStart = mPhysicsSteps;
		int lastCollection = GC.CollectionCount(0);
		long previous = Stopwatch.GetTimestamp();
		for (int i = 0; i < samples.Length; ++i)
		{
			mCameraEnd = 0;
			mUpdateStart = Stopwatch.GetTimestamp();
			world.advance(mWarmupFrames + i + 1);
			yield return null;
			long now = Stopwatch.GetTimestamp();
			double elapsed = (now - previous) * (1000.0 / Stopwatch.Frequency);
			previous = now;
			int collection = GC.CollectionCount(0);
			if (mCameraEnd < mUpdateStart) { throw new InvalidOperationException("Camera did not complete the sampled update."); }
			samples[i] = new SpriteComparisonSample
			{
				ms = elapsed,
				updateToCameraMS = (mCameraEnd - mUpdateStart) * (1000.0 / Stopwatch.Frequency),
				physicsMS = mPhysicsMS,
				bytes = mGC.LastValue,
				collections = collection - lastCollection,
				drawCalls = mDrawCalls.Valid && mDrawCalls.Count > 0 ? mDrawCalls.LastValue : -1,
			};
			lastCollection = collection;
		}
		mUpdateStart = 0;
		checkResolution();
		int renders = mCameraFrames - renderStart;
		if (renders != samples.Length || mPhysicsSteps - physicsStart != samples.Length)
		{
			throw new InvalidOperationException($"Missing natural frames: {renders} renders, {mPhysicsSteps - physicsStart} physics steps, {samples.Length} samples.");
		}
		mReport.record(world, load, round, order, mWarmupFrames + 1, samples, renders);
		mActive = null;
		world.deactivate();
		yield return null;
	}

	private void LateUpdate()
	{
		if (mActive != null)
		{
			long start = mUpdateStart != 0 ? Stopwatch.GetTimestamp() : 0;
			if (mActive.hasColliders && mReplayTick > 0 && mReplayTick % TicksPerFrame == 0)
			{
				mActive.syncPhysicsTransforms();
				mReport.checkSwap(mActive, mReplayTick);
			}
			mActive.simulatePhysics(1.0f / 60);
			if (start != 0) { mPhysicsMS = (Stopwatch.GetTimestamp() - start) * (1000.0 / Stopwatch.Frequency); }
			++mPhysicsSteps;
		}
	}

	private void onCameraRendered(Camera camera)
	{
		if (camera != mCamera) { return; }
		if (mUpdateStart != 0) { mCameraEnd = Stopwatch.GetTimestamp(); }
		++mCameraFrames;
	}

	private void onLog(string message, string stack, LogType type)
	{
		if (!mFinished && mError == null && (type == LogType.Exception || type == LogType.Error))
		{
			mError = message + "\n" + stack;
		}
	}

	private void Update()
	{
		if (mError == null || mFinished) { return; }
		mFinished = true;
		StopAllCoroutines();
		mCamera.targetTexture = null;
		mActive?.deactivate();
		mActive = null;
		restore();
		File.WriteAllText(mReport.path("error.txt"), mError);
		mView.status(mError);
		if (mQuit && !Application.isEditor) { Application.Quit(1); }
	}

	private void restore()
	{
		if (!mConfigured) { return; }
		mConfigured = false;
		QualitySettings.vSyncCount = mOldVsync;
		Application.targetFrameRate = mOldRate;
		Time.captureDeltaTime = mOldCapture;
		Time.timeScale = mOldScale;
		Application.runInBackground = mOldBackground;
		Physics2D.simulationMode = mOldPhysics;
		Camera.onPostRender -= onCameraRendered;
		Application.logMessageReceived -= onLog;
		mGC.Dispose();
		mDrawCalls.Dispose();
	}

	private void OnDestroy()
	{
		restore();
		if (mTarget != null) { Destroy(mTarget); }
	}
}

internal sealed class SpriteComparisonTriggerProbe : MonoBehaviour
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
