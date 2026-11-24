using System.Threading;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;
namespace EasyECS
{
	public static class EasyECSJobUtility
	{
		public const int JOB_COUNT_PER_WORKER = 8;
		public const int MIN_ENTITY_COUNT_PER_JOB = 256;
		private const int SINGLE_COLUMN_CHUNK_SIZE = 8192;
		private static int mMainThreadID;
		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
		private static void recordMainThread()
		{
			mMainThreadID = Thread.CurrentThread.ManagedThreadId;
		}
		// Called by generated Player code. Unity Jobs can only be scheduled from the main thread.
		public static int calculateAutoChunkSize(int entityCount, bool oneColumn)
		{
			if (Thread.CurrentThread.ManagedThreadId != mMainThreadID || JobsUtility.IsExecutingJob || JobsUtility.JobWorkerCount < 1) return 0;
			int chunk = oneColumn ? SINGLE_COLUMN_CHUNK_SIZE : calculateChunkSize(entityCount);
			return entityCount <= int.MaxValue - chunk ? chunk : 0;
		}
		public static int calculateChunkSize(int entityCount)
		{
			if (entityCount <= 0)
			{
				return 1;
			}
			int workerCount = JobsUtility.JobWorkerCount;
			if (workerCount < 1)
			{
				workerCount = 1;
			}
			int targetJobCount = workerCount * JOB_COUNT_PER_WORKER;
			int maxJobCountByEntity = entityCount / MIN_ENTITY_COUNT_PER_JOB;
			if (maxJobCountByEntity < 1)
			{
				maxJobCountByEntity = 1;
			}
			int jobCount = targetJobCount < maxJobCountByEntity ? targetJobCount : maxJobCountByEntity;
			return 1 + (entityCount - 1) / jobCount;
		}
	}
}
