using System;
using System.Collections;
using UnityEngine;
using static FrameBaseUtility;
using static FrameBaseDefine;

// 资源管理器,管理所有资源的加载
public class ResourceUtility
{
	public static void loadAssetsFromUrl(string url, BytesCallback callback, DownloadCallback downloadingCallback = null)
	{
		loadAssetsFromUrlWithError(url, (_, bytes) => { callback?.Invoke(bytes); }, downloadingCallback);
	}
	public static void loadAssetsFromUrlWithError(string url, StringBytesCallback callback, DownloadCallback downloadingCallback = null)
	{
		GameEntryBase.startCoroutine(loadAssetsUrl(url, callback, downloadingCallback));
	}
	public static IEnumerator loadAssetsUrl(string url, AssetLoadDoneCallback callback, DownloadCallback downloadingCallback)
	{
		return loadAssetsUrl(url, (_, bytes) => { callback?.Invoke(null, null, bytes, url); }, downloadingCallback);
	}
	protected static IEnumerator loadAssetsUrl(string url, StringBytesCallback callback, DownloadCallback downloadingCallback)
	{
		// 这里由于需要计算下载进度,就不再支持小游戏上读取本地文件了
		if ((isByteDance() || isWeiXin() || isOppo() || isVivo()) &&
			(url.startWith(F_ASSET_BUNDLE_PATH) || url.startWith(F_PERSISTENT_ASSETS_PATH)))
		{
			logErrorBase("小游戏上不支持使用loadFileWithURL读取本地文件");
			callback?.Invoke("当前平台不支持从该路径读取本地资源", null);
			yield break;
		}
		logBase("开始下载: " + url);
		ulong lastDownloaded = 0;
		using var www = unityWebRequest(url);
		www.timeout = 0;
		www.SendWebRequest();
		double lastDownloadTime = Time.realtimeSinceStartupAsDouble;
		DateTime lastProgressTime = DateTime.Now;
		while (!www.isDone)
		{
			// 累计每秒下载的字节数,计算下载速度
			int downloadDelta = 0;
			if (www.downloadedBytes > lastDownloaded)
			{
				downloadDelta = (int)(www.downloadedBytes - lastDownloaded);
				lastDownloaded = www.downloadedBytes;
				lastDownloadTime = Time.realtimeSinceStartupAsDouble;
			}
			else
			{
				// 默认30秒超时
				if (Time.realtimeSinceStartupAsDouble - lastDownloadTime >= 30)
				{
					logBase("下载超时:" + url);
					www.Abort();
					callback?.Invoke("下载超时，连续 30 秒无进度", null);
					yield break;
				}
			}
			DateTime now = DateTime.Now;
			double deltaTimeMillis = Math.Max(1.0, (now - lastProgressTime).TotalMilliseconds);
			lastProgressTime = now;
			downloadingCallback?.Invoke(www.downloadedBytes, downloadDelta, deltaTimeMillis, www.downloadProgress);
			yield return null;
		}
		try
		{
			byte[] datas = www.downloadHandler?.data;
			if (www.result != UnityEngine.Networking.UnityWebRequest.Result.Success || datas == null)
			{
				logBase("下载失败 : " + url + ", info : " + www.error);
				callback?.Invoke(www.error != null ? $"{www.error} ({www.result}, HTTP {www.responseCode})" : "未收到文件内容", null);
			}
			else
			{
				logBase("下载成功:" + url + ", size:" + datas.Length);
				callback?.Invoke(null, datas);
			}
		}
		catch (Exception e)
		{
			logExceptionBase(e);
		}
	}
}