using System.IO;
using UnityEngine;

// Disabled during every timed frame so the comparison UI cannot contribute to GC or frame time.
[AddComponentMenu("")]
public sealed class SpriteComparisonView : MonoBehaviour
{
	private SpriteComparisonReport mReport;
	private SpriteComparisonLoad mLoad = SpriteComparisonLoad.Combined;
	private int mCheckpoint = 2;
	private readonly Texture2D[] mImages = new Texture2D[2];
	private string mStatus;
	private static readonly string[] Labels = { "Animation", "Animation + masks", "Animation + colliders", "Combined" };

	internal void status(string status)
	{
		mStatus = status;
		enabled = true;
	}

	internal void show(SpriteComparisonReport report)
	{
		mReport = report;
		loadImages();
		enabled = true;
	}

	private void loadImages()
	{
		for (int i = 0; i < 2; ++i)
		{
			if (mImages[i] == null) { mImages[i] = new Texture2D(2, 2); }
			string path = mReport.imagePath(mLoad, i == 0 ? "Native" : "FastGUI", FastSpriteComponentComparison.Checkpoints[mCheckpoint]);
			mImages[i].LoadImage(File.ReadAllBytes(path));
		}
	}

	private void OnGUI()
	{
		if (mReport == null)
		{
			GUI.Box(new Rect(12, 8, Mathf.Min(Screen.width - 24, 690), 28), mStatus);
			return;
		}
		GUI.Box(new Rect(12, 12, 1256, 920), GUIContent.none);
		GUI.Label(new Rect(32, 30, 1200, 28), "1280 x 960   |   Per renderer: whole frame median/P95, update to camera median/P95, GC bytes/frame");
		for (int i = 0; i < Labels.Length; ++i)
		{
			float y = 74 + i * 35;
			if (GUI.Toggle(new Rect(32, y, 185, 27), (int)mLoad == i, Labels[i], GUI.skin.button) && (int)mLoad != i)
			{
				mLoad = (SpriteComparisonLoad)i;
				loadImages();
			}
			GUI.Label(new Rect(232, y, 1005, 27), mReport.summaries[i]);
		}
		GUI.Label(new Rect(32, 236, 90, 28), "Replay tick");
		for (int i = 0; i < FastSpriteComponentComparison.Checkpoints.Length; ++i)
		{
			if (GUI.Toggle(new Rect(123 + 78 * i, 234, 68, 27), mCheckpoint == i,
				FastSpriteComponentComparison.Checkpoints[i].ToString(), GUI.skin.button) && i != mCheckpoint)
			{
				mCheckpoint = i;
				loadImages();
			}
		}
		GUI.Label(new Rect(32, 284, 540, 26), "Unity SpriteRenderer");
		GUI.Label(new Rect(652, 284, 540, 26), "FastGUI");
		GUI.DrawTexture(new Rect(32, 314, 596, 447), mImages[0], ScaleMode.ScaleToFit);
		GUI.DrawTexture(new Rect(652, 314, 596, 447), mImages[1], ScaleMode.ScaleToFit);
		GUI.Label(new Rect(32, 798, 1200, 50), mReport.directory);
		if (GUI.Button(new Rect(32, 855, 192, 38), "Open results folder"))
		{
			Application.OpenURL(new System.Uri(mReport.directory).AbsoluteUri);
		}
	}

	private void OnDestroy()
	{
		foreach (Texture2D image in mImages)
		{
			if (image != null) { Destroy(image); }
		}
	}
}
