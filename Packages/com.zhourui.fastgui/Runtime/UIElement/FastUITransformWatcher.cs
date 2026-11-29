using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(RectTransform))]
[DefaultExecutionOrder(31999)]
public class FastUITransformWatcher : MonoBehaviour
{
	private Quaternion mRotation;
	private Vector3 mScale;
	private void OnEnable()
	{
		mRotation = transform.localRotation;
		mScale = transform.localScale;
	}
	private void LateUpdate()
	{
		Quaternion rotation = transform.localRotation;
		Vector3 scale = transform.localScale;
		if (mRotation.Equals(rotation) && mScale.Equals(scale))
		{
			return;
		}
		mRotation = rotation;
		mScale = scale;
		transform.parent?.GetComponentInParent<FastCanvas>(true)?.notifyTransformDirty(transform);
	}
}
