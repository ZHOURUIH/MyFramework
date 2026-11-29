using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public enum FastSpriteMaskChannel
{
	Channel1,
	Channel2,
	Channel3,
	Channel4,
	Channel5,
	Channel6,
	Channel7,
	Channel8,
}

[ExecuteAlways]
[DisallowMultipleComponent]
[AddComponentMenu("FastGUI/Sprites/Fast Sprite Mask")]
public sealed class FastSpriteMask : MonoBehaviour
{
	[SerializeField] private Sprite mSprite;
	[SerializeField, Range(0.0f, 1.0f)] private float mAlphaCutoff = 0.2f;
	[SerializeField] private FastSpriteMaskChannel mChannel;

	internal static readonly int MASK_BIT = Shader.PropertyToID("_FastSpriteMaskBit");
	internal static readonly int MASK_COMP = Shader.PropertyToID("_FastSpriteMaskComp");
	private static readonly int CUTOFF = Shader.PropertyToID("_Cutoff");
	private static readonly Dictionary<Sprite, WriterAsset> sWriterAssets = new();
	private static readonly List<Vector3> sPositions = new();
	private static Material sWriterTemplate;
	private MeshFilter mFilter;
	private MeshRenderer mWriter;
	private Material mMaterial;
	private WriterAsset mAsset;
	private Sprite mMeshSprite;
	private MaterialPropertyBlock mProperties;
	private float mAppliedCutoff = -1.0f;
	private bool mDirty = true;

	private sealed class WriterAsset
	{
		public readonly Mesh mMesh = new() { name = "[FastSpriteMask]", hideFlags = HideFlags.HideAndDontSave };
		public readonly Material[] mChannels = new Material[(int)FastSpriteMaskChannel.Channel8 + 1];
		public int mUsers;
	}

	public Sprite sprite
	{
		get => mSprite;
		set
		{
			if (mSprite != value)
			{
				mSprite = value;
				updateWriter();
			}
		}
	}
	public float alphaCutoff
	{
		get => mAlphaCutoff;
		set
		{
			value = Mathf.Clamp01(value);
			if (mAlphaCutoff != value)
			{
				mAlphaCutoff = value;
				updateWriter();
			}
		}
	}
	public FastSpriteMaskChannel channel
	{
		get => mChannel;
		set
		{
			if (mChannel != value)
			{
				mChannel = value;
				updateWriter();
			}
		}
	}

	internal static int getBit(FastSpriteMaskChannel channel)
	{
		return 128 >> (int)channel;
	}

	public void refresh()
	{
		updateWriter();
		if (mAsset != null)
		{
			FastSpriteGeometryUtility.setMaskMesh(mAsset.mMesh, mMeshSprite, sPositions);
			foreach (Material material in mAsset.mChannels)
			{
				if (material != null) { setTexture(material, mMeshSprite); }
			}
		}
	}

	private void updateWriter()
	{
		mDirty = false;
		if (!isActiveAndEnabled || mSprite == null)
		{
			if (mWriter != null)
			{
				mWriter.enabled = false;
			}
			if (mSprite == null) { releaseAsset(); }
			return;
		}
		if (mWriter == null)
		{
			if (sWriterTemplate == null)
			{
				sWriterTemplate = Resources.Load<Material>("FastSpriteMaskInstanced");
			}
			if (sWriterTemplate == null)
			{
				Debug.LogError("Missing FastSpriteMaskInstanced material in FastGUI Resources.", this);
				return;
			}
			GameObject writer = new("[FastSpriteMask]", typeof(MeshFilter), typeof(MeshRenderer))
			{
				hideFlags = HideFlags.HideAndDontSave,
				layer = gameObject.layer,
			};
			writer.transform.SetParent(transform, false);
			mFilter = writer.GetComponent<MeshFilter>();
			mWriter = writer.GetComponent<MeshRenderer>();
			mWriter.shadowCastingMode = ShadowCastingMode.Off;
			mWriter.receiveShadows = false;
		}
		if (mMeshSprite != mSprite)
		{
			releaseAsset();
			if (!sWriterAssets.TryGetValue(mSprite, out mAsset))
			{
				mAsset = new WriterAsset();
				FastSpriteGeometryUtility.setMaskMesh(mAsset.mMesh, mSprite, sPositions);
				sWriterAssets.Add(mSprite, mAsset);
			}
			mMeshSprite = mSprite;
			++mAsset.mUsers;
			mFilter.sharedMesh = mAsset.mMesh;
		}
		ref Material material = ref mAsset.mChannels[(int)mChannel];
		if (material == null)
		{
			material = new Material(sWriterTemplate) { hideFlags = HideFlags.HideAndDontSave };
			setTexture(material, mSprite);
			material.SetInt(MASK_BIT, getBit(mChannel));
		}
		if (mMaterial != material)
		{
			mMaterial = material;
			mWriter.sharedMaterial = material;
		}
		if (mAppliedCutoff != mAlphaCutoff)
		{
			mProperties ??= new MaterialPropertyBlock();
			mProperties.SetFloat(CUTOFF, mAlphaCutoff);
			mWriter.SetPropertyBlock(mProperties);
			mAppliedCutoff = mAlphaCutoff;
		}
		mWriter.enabled = true;
	}

	private static void setTexture(Material material, Sprite sprite)
	{
		material.mainTexture = sprite.texture;
		Texture alpha = sprite.associatedAlphaSplitTexture;
		material.SetTexture("_AlphaTex", alpha);
		material.SetFloat("_EnableExternalAlpha", alpha != null ? 1 : 0);
	}

	private void releaseAsset()
	{
		if (mAsset == null)
		{
			return;
		}
		if (--mAsset.mUsers == 0)
		{
			sWriterAssets.Remove(mMeshSprite);
			destroyOwned(mAsset.mMesh);
			foreach (Material material in mAsset.mChannels) { destroyOwned(material); }
		}
		mAsset = null;
		mMeshSprite = null;
	}

	private void LateUpdate()
	{
		if (mDirty)
		{
			updateWriter();
		}
		if (mWriter != null && mWriter.gameObject.layer != gameObject.layer)
		{
			mWriter.gameObject.layer = gameObject.layer;
		}
	}

	private void OnEnable()
	{
		mDirty = true;
		if (mWriter != null)
		{
			updateWriter();
		}
	}
	private void OnValidate()
	{
		mDirty = true;
	}
	private void OnDidApplyAnimationProperties()
	{
		mDirty = true;
	}

	private void OnDisable()
	{
		if (mWriter != null)
		{
			mWriter.enabled = false;
		}
	}

	private void OnDestroy()
	{
		if (mWriter != null)
		{
			destroyOwned(mWriter.gameObject);
		}
		releaseAsset();
	}

	internal static void destroyOwned(Object value)
	{
		if (value == null)
		{
			return;
		}
		if (Application.isPlaying)
		{
			Destroy(value);
		}
		else
		{
			DestroyImmediate(value);
		}
	}
}
