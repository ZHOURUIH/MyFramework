using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using Object = UnityEngine.Object;

// Shares Unity's convex decomposition for the same sprite, scale and flip.
internal sealed class FastSpriteColliderGeometry
{
	private static readonly ConditionalWeakTable<Sprite, FastSpriteColliderGeometry> sGeometry = new();
	internal const int MAX_CACHED_VARIANTS = 32;
	private List<Vector2>[] mSourcePaths = Array.Empty<List<Vector2>>();
	private readonly Dictionary<(Vector2 scale, bool flipX, bool flipY), PhysicsShapeGroup2D> mBaked = new();

	public static PhysicsShapeGroup2D getShapes(Sprite sprite, Vector2 scale, bool flipX, bool flipY, List<Vector2> points)
	{
		var geometry = sGeometry.GetValue(sprite, static _ => new FastSpriteColliderGeometry());
		geometry.readSource(sprite, points);
		var key = (scale, flipX, flipY);
		if (geometry.mBaked.TryGetValue(key, out var baked))
		{
			return baked;
		}
		baked = bake(sprite, scale, flipX, flipY, points);
		if (geometry.mBaked.Count < MAX_CACHED_VARIANTS)
		{
			geometry.mBaked.Add(key, baked);
		}
		return baked;
	}

	private void readSource(Sprite sprite, List<Vector2> points)
	{
		// Sprite.OverridePhysicsShape can modify an existing Sprite without changing its reference.
		int count = sprite.GetPhysicsShapeCount();
		if (mSourcePaths.Length != count)
		{
			mSourcePaths = new List<Vector2>[count];
			mBaked.Clear();
		}
		for (int i = 0; i < count; ++i)
		{
			sprite.GetPhysicsShape(i, points);
			var path = mSourcePaths[i] ??= new List<Vector2>(points.Count);
			if (samePoints(path, points))
			{
				continue;
			}
			path.Clear();
			path.AddRange(points);
			mBaked.Clear();
		}
	}

	private static bool samePoints(List<Vector2> a, List<Vector2> b)
	{
		if (a.Count != b.Count)
		{
			return false;
		}
		for (int i = 0; i < a.Count; ++i)
		{
			if (!a[i].Equals(b[i]))
			{
				return false;
			}
		}
		return true;
	}

	private static PhysicsShapeGroup2D bake(Sprite sprite, Vector2 scale, bool flipX, bool flipY, List<Vector2> points)
	{
		var shapes = new PhysicsShapeGroup2D();
		if (sprite.GetPhysicsShapeCount() == 0)
		{
			return shapes;
		}
		// Bake at the collider scale for Unity's hull tolerances, then restore local coordinates.
		if (scale.x == 0.0f) { scale.x = 1.0f; }
		if (scale.y == 0.0f) { scale.y = 1.0f; }
		var host = new GameObject("[FastSpriteCollider2D Bake]") { hideFlags = HideFlags.HideAndDontSave };
		host.transform.localScale = new Vector3(scale.x, scale.y, 1.0f);
		try
		{
			var polygon = host.AddComponent<PolygonCollider2D>();
			writePaths(polygon, sprite, flipX, flipY, points);
			polygon.GetShapes(shapes);
			for (int i = 0; i < shapes.shapeCount; ++i)
			{
				int vertices = shapes.GetShape(i).vertexCount;
				for (int j = 0; j < vertices; ++j)
				{
					Vector2 point = shapes.GetShapeVertex(i, j);
					shapes.SetShapeVertex(i, j, new Vector2(point.x / scale.x, point.y / scale.y));
				}
			}
			return shapes;
		}
		finally
		{
			host.SetActive(false);
			if (Application.isPlaying) { Object.Destroy(host); }
			else { Object.DestroyImmediate(host); }
		}
	}

	internal static void writePaths(PolygonCollider2D polygon, Sprite sprite, bool flipX, bool flipY, List<Vector2> points)
	{
		int count = sprite.GetPhysicsShapeCount();
		if (polygon.pathCount != count)
		{
			polygon.pathCount = count;
		}
		for (int i = 0; i < count; ++i)
		{
			sprite.GetPhysicsShape(i, points);
			if (flipX || flipY)
			{
				for (int j = 0; j < points.Count; ++j)
				{
					Vector2 point = points[j];
					points[j] = new Vector2(flipX ? -point.x : point.x, flipY ? -point.y : point.y);
				}
			}
			polygon.SetPath(i, points);
		}
	}
}
