using System;
using System.Collections.Generic;
using UnityEngine;

public enum FastSpritePlaybackMode
{
	Loop,
	Once,
	PingPong,
}

[DisallowMultipleComponent]
[RequireComponent(typeof(FastSpriteRenderer))]
[AddComponentMenu("FastGUI/Sprites/Fast Sprite Animator")]
public sealed class FastSpriteAnimator : MonoBehaviour
{
	[SerializeField] private Sprite[] mFrames = Array.Empty<Sprite>();
	[SerializeField, Min(0.01f)] private float mFramesPerSecond = 12.0f;
	[SerializeField] private FastSpritePlaybackMode mPlaybackMode;
	[SerializeField] private bool mPlayOnEnable = true;
	[SerializeField] private bool mUseUnscaledTime;

	private static readonly List<FastSpriteAnimator> sPlaying = new();
	private static int sLastFrame = -1;
	private static bool sHasStopped;
	private FastSpriteRenderer mRenderer;
	private int mPlayingIndex = -1;
	private double mPosition;
	public int currentFrame { get; private set; }
	public bool isPlaying { get; private set; }
	public FastSpritePlaybackMode playbackMode { get => mPlaybackMode; set => mPlaybackMode = value; }
	public float framesPerSecond { get => mFramesPerSecond; set => mFramesPerSecond = Mathf.Max(0.01f, value); }
	public bool useUnscaledTime { get => mUseUnscaledTime; set => mUseUnscaledTime = value; }

	public void setFrames(Sprite[] frames)
	{
		mFrames = frames ?? Array.Empty<Sprite>();
		setFrame(0);
		if (mFrames.Length == 0)
		{
			pause();
		}
	}

	public void play()
	{
		setFrame(0);
		resume();
	}

	public void resume()
	{
		if (isPlaying || !isActiveAndEnabled || mFrames.Length == 0)
		{
			return;
		}
		isPlaying = true;
		mPlayingIndex = sPlaying.Count;
		sPlaying.Add(this);
	}

	public void pause()
	{
		if (!isPlaying)
		{
			return;
		}
		isPlaying = false;
		sPlaying[mPlayingIndex] = null;
		mPlayingIndex = -1;
		sHasStopped = true;
	}

	public void stop()
	{
		pause();
		setFrame(0);
	}

	public void setFrame(int index)
	{
		mPosition = mFrames.Length == 0 ? 0 : Mathf.Clamp(index, 0, mFrames.Length - 1);
		applyFrame((int)mPosition);
	}

	public void advance(float seconds)
	{
		if (!isPlaying || seconds <= 0.0f)
		{
			return;
		}
		int count = mFrames.Length;
		if (count == 0)
		{
			stop();
			return;
		}
		mPosition += (double)seconds * mFramesPerSecond;
		int frame;
		if (mPlaybackMode == FastSpritePlaybackMode.Once)
		{
			if (mPosition >= count)
			{
				mPosition = count - 1;
				pause();
			}
			frame = (int)mPosition;
		}
		else
		{
			int period = mPlaybackMode == FastSpritePlaybackMode.PingPong && count > 1 ? 2 * (count - 1) : count;
			if (mPosition >= period)
			{
				mPosition %= period;
			}
			frame = (int)mPosition;
			if (frame >= count)
			{
				frame = period - frame;
			}
		}
		if (currentFrame != frame)
		{
			applyFrame(frame);
		}
	}

	private void applyFrame(int frame)
	{
		currentFrame = frame;
		mRenderer ??= GetComponent<FastSpriteRenderer>();
		mRenderer.setSprite(mFrames.Length > 0 ? mFrames[frame] : null);
	}

	internal static void tickAll()
	{
		if (sPlaying.Count == 0 || !Application.isPlaying)
		{
			return;
		}
		int frame = Time.frameCount;
		if (sLastFrame == frame)
		{
			return;
		}
		sLastFrame = frame;
		if (sHasStopped)
		{
			compactPlaying();
		}
		float scaled = Time.deltaTime, unscaled = Time.unscaledDeltaTime;
		// Callbacks may pause entries or append new ones. New registrations tick next frame.
		int count = sPlaying.Count;
		for (int i = 0; i < count; ++i)
		{
			var animator = sPlaying[i];
			animator?.advance(animator.mUseUnscaledTime ? unscaled : scaled);
		}
	}

	private static void compactPlaying()
	{
		int next = 0;
		for (int i = 0; i < sPlaying.Count; ++i)
		{
			var animator = sPlaying[i];
			if (ReferenceEquals(animator, null))
			{
				continue;
			}
			animator.mPlayingIndex = next;
			sPlaying[next++] = animator;
		}
		sPlaying.RemoveRange(next, sPlaying.Count - next);
		sHasStopped = false;
	}

	private void OnEnable()
	{
		if (mPlayOnEnable && mFrames.Length > 0)
		{
			play();
		}
	}

	private void OnDisable()
	{
		pause();
	}
}
