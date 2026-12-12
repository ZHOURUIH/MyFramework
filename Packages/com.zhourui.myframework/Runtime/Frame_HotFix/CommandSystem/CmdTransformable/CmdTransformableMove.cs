using UnityEngine;

// 移动物体
public class CmdTransformableMove
{
	// 移动中回调
	// 移动结束时回调
	// 起始坐标
	// 目标坐标
	// 单次所需时间
	// 起始时间偏移
	// 所使用的关键帧ID
	// 是否循环
	// 是否在物理更新中执行
	public static void execute(ITransformable obj, Vector3 startPos, Vector3 targetPos, float onceLength, float offset, int keyframe, bool loop, bool updateInFixedTick, KeyFrameCallback doingCallback, KeyFrameCallback doneCallback)
	{
		if (obj == null)
		{
			return;
		}
		obj.getOrAddComponent(out COMTransformableMove com);
		com.move(startPos, targetPos, onceLength, offset, keyframe, loop, updateInFixedTick, doingCallback, doneCallback);
	}
	public static void execute(ITransformable obj, Vector3 startPos)
	{
		if (obj == null)
		{
			return;
		}
		obj.getComponent(out COMTransformableMove com);
		if (com == null || !com.isActive())
		{
			obj.setPosition(startPos);
			return;
		}
		com.setTarget(startPos);
		com.setStart(startPos);
		com.play(0, false, 0.0f, 0.0f);
	}
}