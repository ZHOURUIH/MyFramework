using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

internal struct SpriteComparisonSample
{
	public double ms, updateToCameraMS, physicsMS;
	public long bytes, drawCalls;
	public int collections;
}

internal sealed class SpriteComparisonReport
{
	private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
	private readonly Dictionary<string, string> mStates = new();
	private readonly Dictionary<int, (int native, int fast)> mUnmasked = new();
	private readonly List<double>[,] mMedians = new List<double>[4, 2];
	private readonly List<double>[,] mP95 = new List<double>[4, 2];
	private readonly List<double>[,] mCameraMedians = new List<double>[4, 2];
	private readonly List<double>[,] mCameraP95 = new List<double>[4, 2];
	private readonly List<double>[,] mAlloc = new List<double>[4, 2];
	private readonly long[,] mPeak = new long[4, 2];
	private readonly int[,] mCollections = new int[4, 2];
	private readonly int[] mMaxDiff = new int[4];
	public readonly string directory;
	public readonly string[] summaries = new string[4];

	public SpriteComparisonReport(string directory)
	{
		this.directory = directory;
		Directory.CreateDirectory(directory);
		File.WriteAllText(path("frames.csv"), "load,round,order,renderer,tick,frame_ms,update_to_camera_ms,gc_bytes,gc_collections,draw_calls,physics_step_ms\n");
		File.WriteAllText(path("rounds.csv"), "load,round,order,renderer,backend,sprites,masks,colliders,samples,natural_camera_frames,median_ms,p95_ms,update_to_camera_median_ms,update_to_camera_p95_ms,gc_mean_bytes,gc_peak_bytes,gc_collections,end_tick,end_paths,end_state_sha256,physics_backend\n");
		File.WriteAllText(path("visual.csv"), "load,tick,width,height,native_visible_pixels,fast_visible_pixels,different_pixels,above_10,max_channel_delta,mean_abs_rgb,paths,native_state_sha256,fast_state_sha256\n");
		File.WriteAllText(path("collision-swaps.csv"), "load,tick,paths,native_state_sha256,fast_state_sha256\n");
		for (int i = 0; i < 4; ++i)
		{
			for (int j = 0; j < 2; ++j)
			{
				mMedians[i, j] = new List<double>();
				mP95[i, j] = new List<double>();
				mCameraMedians[i, j] = new List<double>();
				mCameraP95[i, j] = new List<double>();
				mAlloc[i, j] = new List<double>();
			}
		}
	}

	public string path(string file) => Path.Combine(directory, file);

	public string imagePath(SpriteComparisonLoad load, string renderer, int tick)
	{
		return path($"{load}-{renderer}-{tick:D3}.png");
	}

	private static double median(List<double> values)
	{
		values.Sort();
		return (values[(values.Count - 1) / 2] + values[values.Count / 2]) * 0.5;
	}

	public void record(SpriteComparisonWorld world, SpriteComparisonLoad load, int round, int order, int firstTick,
		SpriteComparisonSample[] samples, int renders)
	{
		var times = new List<double>(samples.Length);
		var cameraTimes = new List<double>(samples.Length);
		long bytes = 0;
		long peak = 0;
		int collections = 0;
		using (var writer = File.AppendText(path("frames.csv")))
		{
			for (int i = 0; i < samples.Length; ++i)
			{
				var frame = samples[i];
				times.Add(frame.ms);
				cameraTimes.Add(frame.updateToCameraMS);
				bytes += frame.bytes;
				peak = Math.Max(peak, frame.bytes);
				collections += frame.collections;
				writer.WriteLine(FormattableString.Invariant($"{load},{round},{order},{world.name},{firstTick + i},{frame.ms:F6},{frame.updateToCameraMS:F6},{frame.bytes},{frame.collections},{frame.drawCalls},{frame.physicsMS:F6}"));
			}
		}
		double mid = median(times);
		double cameraMid = median(cameraTimes);
		int p95Index = (int)Math.Ceiling(times.Count * 0.95) - 1;
		double tail = times[p95Index], cameraTail = cameraTimes[p95Index];
		double averageBytes = (double)bytes / times.Count;
		int l = (int)load;
		int side = world.fast ? 1 : 0;
		mMedians[l, side].Add(mid);
		mP95[l, side].Add(tail);
		mCameraMedians[l, side].Add(cameraMid);
		mCameraP95[l, side].Add(cameraTail);
		mAlloc[l, side].Add(averageBytes);
		mPeak[l, side] = Math.Max(mPeak[l, side], peak);
		mCollections[l, side] += collections;
		int colliders = load == SpriteComparisonLoad.AnimationCollider || load == SpriteComparisonLoad.Combined ? world.count : 0;
		int end = firstTick + samples.Length - 1;
		string digest = world.stateDigest(end, out int paths);
		string key = load + "-timed-end";
		if (mStates.TryGetValue(key, out string reference) && digest != reference)
		{
			throw new InvalidOperationException($"Timed replay state differs at {load}, tick {end}, round {round}, {world.name}");
		}
		mStates[key] = digest;
		File.AppendAllText(path("rounds.csv"), FormattableString.Invariant(
			$"{load},{round},{order},{world.name},{world.backend},{world.count},{world.maskCount},{colliders},{times.Count},{renders},{mid:F6},{tail:F6},{cameraMid:F6},{cameraTail:F6},{averageBytes:F3},{peak},{collections},{end},{paths},{digest},{world.physicsBackend}\n"));
	}

	public void checkSwap(SpriteComparisonWorld world, int tick)
	{
		string key = $"{world.load}-before-physics-{tick}";
		string state = world.stateDigest(tick, out int paths);
		if (!world.fast)
		{
			mStates.Add(key, state);
			return;
		}
		string native = mStates[key];
		if (state != native)
		{
			throw new InvalidOperationException($"Collision shapes differ before physics at {world.load}, tick {tick}.");
		}
		File.AppendAllText(path("collision-swaps.csv"), $"{world.load},{tick},{paths},{native},{state}\n");
	}

	public void capture(SpriteComparisonWorld world, SpriteComparisonLoad load, int tick, RenderTexture target)
	{
		string state = world.stateDigest(tick, out int paths);
		string key = load + "-" + tick;
		var frame = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
		RenderTexture previous = RenderTexture.active;
		RenderTexture.active = target;
		frame.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, false);
		RenderTexture.active = previous;
		File.WriteAllBytes(imagePath(load, world.name, tick), frame.EncodeToPNG());
		if (!world.fast)
		{
			mStates.Add(key, state);
			UnityEngine.Object.Destroy(frame);
			return;
		}
		var reference = new Texture2D(2, 2);
		reference.LoadImage(File.ReadAllBytes(imagePath(load, "Native", tick)));
		Color32[] native = reference.GetPixels32();
		Color32[] fast = frame.GetPixels32();
		int different = 0, above10 = 0, largest = 0, nativeVisible = 0, fastVisible = 0;
		long error = 0;
		Color32 background = native[0];
		for (int i = 0; i < fast.Length; ++i)
		{
			Color32 a = native[i], b = fast[i];
			int r = Math.Abs(a.r - b.r), g = Math.Abs(a.g - b.g), blue = Math.Abs(a.b - b.b);
			int delta = Math.Max(r, Math.Max(g, blue));
			if (delta != 0) { ++different; }
			if (delta > 10) { ++above10; }
			if (a.r != background.r || a.g != background.g || a.b != background.b) { ++nativeVisible; }
			if (b.r != background.r || b.g != background.g || b.b != background.b) { ++fastVisible; }
			largest = Math.Max(largest, delta);
			error += r + g + blue;
		}
		File.AppendAllText(path("visual.csv"), FormattableString.Invariant(
			$"{load},{tick},{target.width},{target.height},{nativeVisible},{fastVisible},{different},{above10},{largest},{(double)error / (fast.Length * 3):F8},{paths},{mStates[key]},{state}\n"));
		mMaxDiff[(int)load] = Math.Max(mMaxDiff[(int)load], different);
		UnityEngine.Object.Destroy(reference);
		UnityEngine.Object.Destroy(frame);
		if (load == SpriteComparisonLoad.Animation)
		{
			mUnmasked[tick] = (nativeVisible, fastVisible);
		}
		if (world.maskCount > 0 && (nativeVisible >= mUnmasked[tick].native || fastVisible >= mUnmasked[tick].fast))
		{
			throw new InvalidOperationException($"Mask did not clip the replay image at {load}, tick {tick}.");
		}
		if (state != mStates[key] || nativeVisible < 1000 || fastVisible < 1000)
		{
			throw new InvalidOperationException($"Invalid visual comparison at {load}, tick {tick}. See visual.csv.");
		}
	}

	public void finish()
	{
		using var file = File.CreateText(path("summary.csv"));
		file.WriteLine("load,renderer,rounds,median_of_medians_ms,median_of_p95_ms,update_to_camera_median_ms,update_to_camera_p95_ms,mean_gc_bytes_per_frame,peak_gc_bytes,gc_collections,max_different_pixels");
		for (int i = 0; i < 4; ++i)
		{
			var load = (SpriteComparisonLoad)i;
			var display = new string[2];
			for (int j = 0; j < 2; ++j)
			{
				double mid = median(mMedians[i, j]);
				double tail = median(mP95[i, j]);
				double cameraMid = median(mCameraMedians[i, j]);
				double cameraTail = median(mCameraP95[i, j]);
				double bytes = 0;
				foreach (double value in mAlloc[i, j]) { bytes += value; }
				bytes /= mAlloc[i, j].Count;
				string side = j == 0 ? "Native" : "FastGUI";
				file.WriteLine(FormattableString.Invariant($"{load},{side},{mAlloc[i,j].Count},{mid:F6},{tail:F6},{cameraMid:F6},{cameraTail:F6},{bytes:F3},{mPeak[i,j]},{mCollections[i,j]},{mMaxDiff[i]}"));
				display[j] = string.Format(Culture, "{0}   {1:F2}/{2:F2} ms    {3:F2}/{4:F2} ms    {5:F1} B", side, mid, tail, cameraMid, cameraTail, bytes);
			}
			summaries[i] = string.Join("      |      ", display) + $"      |      max pixel differences: {mMaxDiff[i]}";
		}
	}
}
