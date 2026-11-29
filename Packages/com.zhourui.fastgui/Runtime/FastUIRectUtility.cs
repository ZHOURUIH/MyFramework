using UnityEngine;

public static class FastUIRectUtility
{
	public static bool rectangleContainsScreenPoint(RectTransform rect, Vector2 screenPosition, Camera camera)
	{
		return screenPointToLocalPointInRectangle(rect, screenPosition, camera, out Vector2 local) && rect.rect.Contains(local);
	}
	public static bool screenPointToLocalPointInRectangle(RectTransform rect, Vector2 screenPosition, Camera camera, out Vector2 local)
	{
		local = Vector2.zero;
		if (rect == null)
		{
			return false;
		}
		if (camera == null)
		{
			local = rect.InverseTransformPoint(new Vector3(screenPosition.x, screenPosition.y, rect.position.z));
			return true;
		}
		Ray ray = camera.ScreenPointToRay(screenPosition);
		Plane plane = new(rect.forward, rect.position);
		if (!plane.Raycast(ray, out float distance))
		{
			return false;
		}
		local = rect.InverseTransformPoint(ray.GetPoint(distance));
		return true;
	}
	public static Vector2 worldToScreenPoint(Camera camera, Vector3 worldPosition)
	{
		if (camera != null)
		{
			return camera.WorldToScreenPoint(worldPosition);
		}
		return new Vector2(worldPosition.x, worldPosition.y);
	}
	public static Bounds calculateRelativeRectTransformBounds(Transform root, Transform child)
	{
		RectTransform rect = child as RectTransform;
		if (rect == null)
		{
			return new Bounds(root.InverseTransformPoint(child.position), Vector3.zero);
		}
		Vector3[] corners = new Vector3[4];
		rect.GetWorldCorners(corners);
		Bounds bounds = new(root.InverseTransformPoint(corners[0]), Vector3.zero);
		for (int i = 1; i < corners.Length; ++i)
		{
			bounds.Encapsulate(root.InverseTransformPoint(corners[i]));
		}
		return bounds;
	}
}
