#if UNITY_6000_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Collections;
using UnityEngine;
using UnityEngine.LowLevelPhysics2D;

public delegate void FastSpriteTriggerCallback2D(PhysicsBody other);

[DisallowMultipleComponent]
[AddComponentMenu("FastGUI/Sprites/Fast Sprite Trigger World 2D")]
public sealed class FastSpriteTriggerWorld2D : MonoBehaviour
{
	[SerializeField] private bool mSimulateInFixedUpdate = true;
	[SerializeField, Min(0)] private int mSimulationWorkers = 4;
	private readonly HashSet<FastSpriteTriggerBody2D> mBodies = new();
	private readonly HashSet<FastSpriteTriggerBody2D> mListeners = new();
	private readonly List<(FastSpriteTriggerBody2D receiver, PhysicsBody other, bool entering)> mTransitions = new();
	private readonly FastSpriteTriggerMessages2D mMessages = new();
	private PhysicsWorld mWorld;
	private bool mDispatchingTriggers;

	public bool simulateInFixedUpdate { get => mSimulateInFixedUpdate; set => mSimulateInFixedUpdate = value; }
	public PhysicsWorld world
	{
		get
		{
			if (!mWorld.isValid)
			{
				var definition = PhysicsWorldDefinition.defaultDefinition;
				definition.simulateType = PhysicsWorld.SimulationType.Script;
				definition.simulationSubSteps = 1;
				definition.simulationWorkers = mSimulationWorkers;
				definition.drawOptions = PhysicsWorld.DrawOptions.Off;
				mWorld = PhysicsWorld.Create(definition);
			}
			return mWorld;
		}
	}

	internal FastSpriteTriggerBody2D add(FastSpriteCollider2D follower)
	{
		var body = new FastSpriteTriggerBody2D(this, follower);
		mBodies.Add(body);
		body.updateListening();
		return body;
	}

	internal void remove(FastSpriteTriggerBody2D body)
	{
		mBodies.Remove(body);
		mListeners.Remove(body);
	}

	internal void setListening(FastSpriteTriggerBody2D body, bool listening)
	{
		if (listening) { mListeners.Add(body); }
		else { mListeners.Remove(body); }
	}

	public void syncTransforms() => SyncTransforms();
	public void simulate(float seconds) => Simulate(seconds);

	public void SyncTransforms()
	{
		foreach (var body in mBodies)
		{
			body.syncTransform();
		}
	}

	public void Simulate(float seconds)
	{
		if (mDispatchingTriggers) { return; }
		SyncTransforms();
		var simulation = world;
		simulation.Simulate(seconds);
		mMessages.collect(simulation);
		if (mListeners.Count == 0 && !mMessages.hasChanges) { return; }
		foreach (var body in mListeners)
		{
			body.collectTriggers(mTransitions);
		}
		mDispatchingTriggers = true;
		try
		{
			mMessages.dispatch();
			foreach (var (receiver, other, entering) in mTransitions)
			{
				receiver.dispatchTrigger(other, entering);
			}
		}
		finally
		{
			mTransitions.Clear();
			mDispatchingTriggers = false;
		}
	}

	private void FixedUpdate()
	{
		if (mSimulateInFixedUpdate && mWorld.isValid)
		{
			Simulate(Time.fixedDeltaTime);
		}
	}

	private void OnDestroy()
	{
		if (mWorld.isValid)
		{
			mWorld.Destroy();
		}
	}
}

internal sealed class FastSpriteTriggerMessages2D
{
	private readonly Dictionary<(PhysicsShape trigger, PhysicsShape visitor), (Collider2D first, Collider2D second)> mShapes = new();
	private readonly Dictionary<(Collider2D first, Collider2D second), int> mContacts = new();
	private readonly Dictionary<(Collider2D first, Collider2D second), bool> mPreviousContacts = new();

	internal bool hasChanges => mPreviousContacts.Count != 0;

	internal void collect(PhysicsWorld world)
	{
		// End events can carry destroyed shape handles. The collider pair was recorded on entry.
		foreach (var contact in world.triggerEndEvents)
		{
			if (mShapes.Remove((contact.triggerShape, contact.visitorShape), out var pair))
			{
				changeContact(pair, -1);
			}
		}
		foreach (var contact in world.triggerBeginEvents)
		{
			var trigger = contact.triggerShape;
			var visitor = contact.visitorShape;
			if (!trigger.isValid || !visitor.isValid) { continue; }
			object triggerTarget = getTarget(trigger);
			object visitorTarget = getTarget(visitor);
			if (triggerTarget is not FastSpriteCollider2D && visitorTarget is not FastSpriteCollider2D) { continue; }
			if (triggerTarget is not (Collider2D or FastSpriteCollider2D) || visitorTarget is not (Collider2D or FastSpriteCollider2D))
			{
				continue;
			}
			Collider2D first = getCollider(triggerTarget);
			Collider2D second = getCollider(visitorTarget);
			if (first == null || second == null || first == second) { continue; }
			var pair = first.GetInstanceID() < second.GetInstanceID() ? (first, second) : (second, first);
			if (mShapes.TryAdd((trigger, visitor), pair))
			{
				changeContact(pair, 1);
			}
		}
	}

	private static object getTarget(PhysicsShape shape)
	{
		object target = shape.callbackTarget;
		return target is Collider2D or FastSpriteCollider2D ? target : shape.body.callbackTarget;
	}

	private static Collider2D getCollider(object target)
	{
		return target is FastSpriteCollider2D follower && follower != null ?
			follower.getTriggerMessageCollider() : target as Collider2D;
	}

	private void changeContact((Collider2D first, Collider2D second) pair, int change)
	{
		mContacts.TryGetValue(pair, out int count);
		mPreviousContacts.TryAdd(pair, count != 0);
		count += change;
		if (count == 0) { mContacts.Remove(pair); }
		else { mContacts[pair] = count; }
	}

	internal void dispatch()
	{
		try
		{
			foreach (var entry in mPreviousContacts)
			{
				bool touching = mContacts.ContainsKey(entry.Key);
				if (touching == entry.Value) { continue; }
				var (first, second) = entry.Key;
				string message = touching ? "OnTriggerEnter2D" : "OnTriggerExit2D";
				sendMessage(first, second, message);
				sendMessage(second, first, message);
			}
		}
		finally
		{
			mPreviousContacts.Clear();
		}
	}

	private static void sendMessage(Collider2D receiver, Collider2D other, string message)
	{
		if (receiver == null) { return; }
		var colliderObject = receiver.gameObject;
		var body = receiver.attachedRigidbody;
		var bodyObject = body != null ? body.gameObject : null;
		bool sendToCollider = bodyObject == null || receiver.isTrigger;
		if (sendToCollider) { colliderObject.SendMessage(message, other, SendMessageOptions.DontRequireReceiver); }
		if (bodyObject != null && (!sendToCollider || bodyObject != colliderObject))
		{
			bodyObject.SendMessage(message, other, SendMessageOptions.DontRequireReceiver);
		}
	}
}

internal sealed class FastSpriteTriggerBody2D
{
	private static ConditionalWeakTable<Sprite, Dictionary<(Vector2 scale, bool flipX, bool flipY), PolygonGeometry[]>> sPolygons = new();
	private readonly FastSpriteTriggerWorld2D mWorld;
	private readonly FastSpriteCollider2D mFollower;
	private readonly Transform mTransform;
	private readonly List<PhysicsShape> mShapes = new();
	private readonly PhysicsShapeDefinition mShapeDefinition;
	private readonly PhysicsBody mBody;
	private HashSet<PhysicsBody> mPreviousVisitors;
	private HashSet<PhysicsBody> mVisitors;
	private Vector2 mPosition;
	private Quaternion mRotation;
	private Vector2 mScale;

	public PhysicsBody body => mBody;
	public Bounds bounds
	{
		get
		{
			if (!mBody.isValid || !mBody.enabled || mShapes.Count == 0) { return default; }
			var pose = mBody.transform;
			var aabb = mShapes[0].polygonGeometry.CalculateAABB(pose);
			for (int i = 1; i < mShapes.Count; ++i)
			{
				aabb = aabb.Union(mShapes[i].polygonGeometry.CalculateAABB(pose));
			}
			Vector2 center = (aabb.lowerBound + aabb.upperBound) * 0.5f;
			return new Bounds(new Vector3(center.x, center.y, mTransform.position.z), aabb.upperBound - aabb.lowerBound);
		}
	}

	internal FastSpriteTriggerBody2D(FastSpriteTriggerWorld2D world, FastSpriteCollider2D follower)
	{
		mWorld = world;
		mFollower = follower;
		mTransform = follower.transform;
		mTransform.GetPositionAndRotation(out Vector3 position, out mRotation);
		mPosition = getPosition(position);
		mScale = mTransform.lossyScale;
		var definition = PhysicsBodyDefinition.defaultDefinition;
		definition.type = PhysicsBody.BodyType.Kinematic;
		definition.position = mPosition;
		definition.rotation = new PhysicsRotate(mRotation.eulerAngles.z * Mathf.Deg2Rad);
		mBody = world.world.CreateBody(definition);
		mShapeDefinition = PhysicsShapeDefinition.defaultDefinition;
		mShapeDefinition.isTrigger = true;
		mShapeDefinition.triggerEvents = true;
		mShapeDefinition.startMassUpdate = false;
	}

	internal void syncTransform()
	{
		mTransform.GetPositionAndRotation(out Vector3 position, out Quaternion rotation);
		Vector2 xy = getPosition(position);
		if (!mPosition.Equals(xy))
		{
			mPosition = xy;
			var body = mBody;
			body.position = xy;
		}
		if (!mRotation.Equals(rotation))
		{
			mRotation = rotation;
			var body = mBody;
			body.rotation = new PhysicsRotate(rotation.eulerAngles.z * Mathf.Deg2Rad);
		}
		Vector2 scale = mTransform.lossyScale;
		if (!mScale.Equals(scale))
		{
			mFollower.applyShape();
		}
	}

	private Vector2 getPosition(Vector3 position)
	{
		Vector2 offset = mFollower.triggerOffset;
		return offset.x == 0 && offset.y == 0 ? (Vector2)position : (Vector2)mTransform.TransformPoint(offset);
	}

	internal bool overlapPoint(Vector2 point)
	{
		if (!mBody.isValid || !mBody.enabled) { return false; }
		foreach (var shape in mShapes)
		{
			if (shape.OverlapPoint(point)) { return true; }
		}
		return false;
	}

	internal Vector2 closestPoint(Vector2 point)
	{
		if (!mBody.isValid || !mBody.enabled) { return point; }
		float distance = float.PositiveInfinity;
		Vector2 closest = point;
		foreach (var shape in mShapes)
		{
			if (shape.OverlapPoint(point)) { return point; }
			Vector2 candidate = shape.ClosestPoint(point);
			float candidateDistance = (candidate - point).sqrMagnitude;
			if (candidateDistance < distance)
			{
				distance = candidateDistance;
				closest = candidate;
			}
		}
		return closest;
	}

	internal int getShapes(PhysicsShapeGroup2D group, List<Vector2> points)
	{
		group.Clear();
		if (!mBody.isValid) { return 0; }
		var pose = mBody.transform;
		group.localToWorldMatrix = Matrix4x4.TRS(pose.position,
			Quaternion.AngleAxis(pose.rotation.angle * Mathf.Rad2Deg, Vector3.forward), Vector3.one);
		foreach (var shape in mShapes)
		{
			var polygon = shape.polygonGeometry;
			points.Clear();
			foreach (Vector2 vertex in polygon.AsReadOnlySpan()) { points.Add(vertex); }
			int index = group.AddPolygon(points);
			group.SetShapeRadius(index, polygon.radius);
		}
		return group.shapeCount;
	}

	internal void updateListening()
	{
		bool listening = mFollower.hasTriggerListeners;
		mWorld.setListening(this, listening);
		if (!listening)
		{
			mPreviousVisitors?.Clear();
			mVisitors?.Clear();
		}
	}

	internal void collectTriggers(List<(FastSpriteTriggerBody2D receiver, PhysicsBody other, bool entering)> transitions)
	{
		mPreviousVisitors ??= new();
		mVisitors ??= new();
		mVisitors.Clear();
		// Nearby shapes can overlap several convex pieces of the same sprite.
		foreach (var shape in mShapes)
		{
			using var visitors = shape.GetTriggerVisitors(Allocator.Temp);
			foreach (var visitor in visitors) { mVisitors.Add(visitor.body); }
		}
		foreach (var other in mVisitors)
		{
			if (!mPreviousVisitors.Contains(other)) { transitions.Add((this, other, true)); }
		}
		foreach (var other in mPreviousVisitors)
		{
			if (!mVisitors.Contains(other)) { transitions.Add((this, other, false)); }
		}
		(mPreviousVisitors, mVisitors) = (mVisitors, mPreviousVisitors);
	}

	internal void dispatchTrigger(PhysicsBody other, bool entering)
	{
		if (mBody.isValid) { mFollower.dispatchTrigger(other, entering); }
	}

	internal void refresh(Sprite sprite, bool useBounds, Bounds bounds, bool flipX, bool flipY, List<Vector2> points)
	{
		mScale = mTransform.lossyScale;
		if (sprite == null || mScale.x == 0.0f || mScale.y == 0.0f)
		{
			setShapes(ReadOnlySpan<PolygonGeometry>.Empty);
			return;
		}
		if (useBounds)
		{
			Vector2 size = Vector2.Scale(bounds.size, new Vector2(Mathf.Abs(mScale.x), Mathf.Abs(mScale.y)));
			if (size.x <= 0.0f || size.y <= 0.0f)
			{
				setShapes(ReadOnlySpan<PolygonGeometry>.Empty);
				return;
			}
			Span<PolygonGeometry> rectangle = stackalloc PolygonGeometry[1];
			rectangle[0] = PolygonGeometry.CreateBox(size, 0.0f, Vector2.Scale(bounds.center, mScale));
			setShapes(rectangle);
			return;
		}
		var variants = sPolygons.GetValue(sprite, static _ => new());
		var key = (mScale, flipX, flipY);
		if (!variants.TryGetValue(key, out var polygons))
		{
			var group = FastSpriteColliderGeometry.getShapes(sprite, mScale, flipX, flipY, points);
			polygons = new PolygonGeometry[group.shapeCount];
			Span<Vector2> vertices = stackalloc Vector2[Physics2D.MaxPolygonShapeVertices];
			for (int i = 0; i < polygons.Length; ++i)
			{
				var shape = group.GetShape(i);
				for (int j = 0; j < shape.vertexCount; ++j)
				{
					vertices[j] = Vector2.Scale(group.GetShapeVertex(i, j), mScale);
				}
				polygons[i] = PolygonGeometry.Create(vertices.Slice(0, shape.vertexCount), shape.radius);
			}
			if (variants.Count < FastSpriteColliderGeometry.MAX_CACHED_VARIANTS)
			{
				variants.Add(key, polygons);
			}
		}
		setShapes(polygons);
	}

	internal static void invalidate(Sprite sprite)
	{
		if (sprite != null)
		{
			sPolygons.Remove(sprite);
		}
	}

	internal static void clearCache()
	{
		sPolygons = new();
	}

	private void setShapes(ReadOnlySpan<PolygonGeometry> polygons)
	{
		int shared = Math.Min(mShapes.Count, polygons.Length);
		for (int i = 0; i < shared; ++i)
		{
			var shape = mShapes[i];
			shape.polygonGeometry = polygons[i];
		}
		for (int i = mShapes.Count - 1; i >= polygons.Length; --i)
		{
			mShapes[i].Destroy();
			mShapes.RemoveAt(i);
		}
		for (int i = shared; i < polygons.Length; ++i)
		{
			var shape = mBody.CreateShape(polygons[i], mShapeDefinition);
			shape.callbackTarget = mFollower;
			mShapes.Add(shape);
		}
	}

	internal void destroy()
	{
		mWorld.remove(this);
		if (mBody.isValid)
		{
			mBody.Destroy();
		}
	}
}
#endif
