using System;
using System.Collections.Generic;
using System.Text;
using static FrameBaseDefine;
using static FrameBaseUtility;
using static FileUtility;
using static StringUtility;

// 用于管理资源的版本信息
public class AssetVersionSystem : FrameSystem
{
	protected Dictionary<string, GameFileInfo> mStreamingAssetsFileList = new();    // StreamingAssets中的文件列表,从StreamingAssets中获取
	protected Dictionary<string, GameFileInfo> mPersistentAssetsFileList = new();   // PersistentPath中的文件列表,从PersistentPath中获取
	protected Dictionary<string, GameFileInfo> mRemoteAssetsFileList = new();       // 远端服务器上的文件列表,从远端服务器获取
	protected List<string> mRemoteDynamicDownloadList = new();
	protected List<string> mTotalDownloadedFiles = new();   // 已经下载的文件列表,用于统计下载文件记录
	protected long mTotalDownloadByteCount;                 // 已经消耗的总下载量,单位字节,用于统计下载字节数
	protected string mRemoteFileListError;                  // 最近一次远端文件列表检查失败的原因
	protected Action mRemoteFileListFailCallback;           // 获取远端文件列表失败的回调,当获取远端文件列表失败后会回调,一般是网络异常或者远端服务器异常导致无法获取到远端文件列表
	protected Action mSuccessCallback;                      // 获取文件列表成功的回调,当远端文件列表,StreamingAssets中的文件列表和PersistentPath中的文件列表都获取完成后会回调
	protected ASSET_READ_PATH mAssetReadPath;               // 资源加载路径,默认是与远端一致,如果是编辑器或者不热更的版本或者WebGL则强制从StreamingAssets中读取
	protected string mRemoteVersion;                        // 远端版本号,从远端服务器获取
	protected string mStreamingAssetsVersion;               // StreamingAssets中的版本号,从StreamingAssets中获取
	protected string mPersistentDataVersion;                // PersistentPath中的版本号,从PersistentPath中获取
	protected bool mPersistentDone;                         // 是否完成获取PersistentPath中的文件列表
	protected bool mStreamingDone;                          // 是否完成获取StreamingAssets中的文件列表
	protected bool mRemoteDone;                             // 是否完成获取远端服务器中的文件列表
	protected bool mCheckFileListFailed;                    // 是否获取文件列表失败,如果失败了就不进入游戏了,因为没有正确的文件列表就无法正确加载资源
	protected int mCheckFileListGeneration;                 // 文件列表检查代数,用于让重试前遗留的异步回调失效
	public override void init()
	{
		base.init();
		// 默认情况下,编辑器中或者非热更版,就强制从StreamingAssets中读取资源
		if (!isEnableHotFix() || isEditor())
		{
			mAssetReadPath = ASSET_READ_PATH.STREAMING_ASSETS_ONLY;
		}
		else
		{
			mAssetReadPath = ASSET_READ_PATH.SAME_TO_REMOTE;
		}
	}
	public override void update(float elapsedTime)
	{
		base.update(elapsedTime);
		if (mPersistentDone && mStreamingDone && mRemoteDone && !mCheckFileListFailed)
		{
			Action callback = mSuccessCallback;
			mSuccessCallback = null;
			callback?.Invoke();
		}
	}
	// 取消检查并使旧回调失效；已经验证的资源表保留给离线回退。
	public void cancelFileListCheck()
	{
		++mCheckFileListGeneration;
		mSuccessCallback = null;
		mRemoteFileListFailCallback = null;
		mPersistentDone = false;
		mStreamingDone = false;
		mRemoteDone = false;
		mCheckFileListFailed = false;
	}
	public long getTotalDownloadedByteCount() { return mTotalDownloadByteCount; }
	public List<string> getTotalDownloadedFiles() { return mTotalDownloadedFiles; }
	public List<string> getRemoteDynamicDownloadList()
	{
		return mRemoteDynamicDownloadList;
	}
	public void setRemoteDynamicDownloadList(IEnumerable<string> directories)
	{
		mRemoteDynamicDownloadList.Clear();
		if (directories != null)
		{
			mRemoteDynamicDownloadList.AddRange(directories);
		}
	}
	public void addDownloadedInfo(int byteCount, string fileName)
	{
		mTotalDownloadByteCount += byteCount;
		mTotalDownloadedFiles.Add(fileName);
	}
	// 获取文件的加载路径,filePath是StreamingAssets下的相对路径
	public string getFileReadPath(string filePath)
	{
		if (mAssetReadPath == ASSET_READ_PATH.SAME_TO_REMOTE)
		{
			// 远端没有此文件
			if (!mRemoteAssetsFileList.TryGetValue(filePath, out GameFileInfo remoteInfo))
			{
				// 完全没有此文件信息,无法加载
				logErrorBase("远端没有此文件,filePath:" + filePath);
				return null;
			}
			// persistent中的文件信息与远端一致,则读取persistent中的文件
			if (mPersistentAssetsFileList.TryGetValue(filePath, out GameFileInfo persistentInfo) &&
				persistentInfo.mFileSize == remoteInfo.mFileSize &&
				persistentInfo.mMD5 == remoteInfo.mMD5)
			{
				return F_PERSISTENT_ASSETS_PATH + filePath;
			}
			// streamingAssets中的文件信息与远端一致,则读取streamingAssets中的文件
			if (mStreamingAssetsFileList.TryGetValue(filePath, out GameFileInfo streamingInfo) &&
				streamingInfo.mFileSize == remoteInfo.mFileSize &&
				streamingInfo.mMD5 == remoteInfo.mMD5)
			{
				return F_ASSET_BUNDLE_PATH + filePath;
			}
			// 本地没有此文件,则从远端下载
			return null;
		}
		else if (mAssetReadPath == ASSET_READ_PATH.PERSISTENT_FIRST)
		{
			// 优先从Persistent中读取
			if (mPersistentAssetsFileList.TryGetValue(filePath, out GameFileInfo persistentInfo))
			{
				return F_PERSISTENT_ASSETS_PATH + filePath;
			}
			// 没有再读取streamingAssets中的文件
			if (mStreamingAssetsFileList.TryGetValue(filePath, out GameFileInfo streamingInfo))
			{
				return F_ASSET_BUNDLE_PATH + filePath;
			}
			// 本地没有此文件,则从远端下载
			return null;
		}
		else if (mAssetReadPath == ASSET_READ_PATH.STREAMING_ASSETS_ONLY)
		{
			return F_ASSET_BUNDLE_PATH + filePath;
		}
		else if (mAssetReadPath == ASSET_READ_PATH.REMOTE_ASSETS_ONLY)
		{
			// 返回null,会自动开始下载
			return null;
		}
		logErrorBase("无法获取文件路径,filePath:" + filePath);
		return null;
	}
	public void setRemoteVersion(string version) { mRemoteVersion = checkValidVersion(version); }
	public void setStreamingAssetsVersion(string version) { mStreamingAssetsVersion = checkValidVersion(version); }
	public void setPersistentDataVersion(string version) { mPersistentDataVersion = checkValidVersion(version); }
	// 异步加载StreamingAssets和PersistentPath中的版本号,加载完成后会回调,如果有一方加载失败或者没有此文件,则对应的版本号为null
	public void loadStreamingAndPersistentVersion(Action callback)
	{
		int finishCount = 0;
		openTxtFileAsync(F_ASSET_BUNDLE_PATH + VERSION, !isEditor(), (string version) =>
		{
			setStreamingAssetsVersion(version);
			if (++finishCount == 2)
			{
				callback?.Invoke();
			}
		});
		openTxtFileAsync(F_PERSISTENT_ASSETS_PATH + VERSION, false, (string version) =>
		{
			setPersistentDataVersion(version);
			if (++finishCount == 2)
			{
				callback?.Invoke();
			}
		});
	}
	public void setAssetReadPath(ASSET_READ_PATH read) { mAssetReadPath = read; }
	public string getRemoteVersion() { return mRemoteVersion; }
	public string getStreamingAssetsVersion() { return mStreamingAssetsVersion; }
	public string getPersistentDataVersion() { return mPersistentDataVersion; }
	public ASSET_READ_PATH getAssetReadPath() { return mAssetReadPath; }
	public Dictionary<string, GameFileInfo> getStreamingAssetsFile() { return mStreamingAssetsFileList; }
	public Dictionary<string, GameFileInfo> getPersistentAssetsFile() { return mPersistentAssetsFileList; }
	public Dictionary<string, GameFileInfo> getRemoteAssetsFile() { return mRemoteAssetsFileList; }
	public string generatePersistentAssetFileList()
	{
		StringBuilder fileString = new();
		fileString.Append(mPersistentAssetsFileList.Count);
		fileString.Append("\n");
		foreach (var item in mPersistentAssetsFileList)
		{
			item.Value.toString(fileString);
			fileString.Append("\n");
		}
		return fileString.ToString();
	}
	public string getLocalVersion()
	{
		if (mStreamingAssetsVersion == null && mPersistentDataVersion == null)
		{
			return null;
		}
		// 选择更高版本号的
		if (mPersistentDataVersion == null ||
			compareVersion3(mStreamingAssetsVersion, mPersistentDataVersion, out _, out _) == VERSION_COMPARE.LOCAL_LOWER)
		{
			return mStreamingAssetsVersion;
		}
		return mPersistentDataVersion;
	}
	// remoteFileListMD5是已经获取到的远端FileList的MD5,一般的对象存储都可以在不下载文件的情况下直接获取文件的MD5,这样就可以省掉每次下载FileList的耗时和流量消耗,只有对比后发现不一样,才会真的去下载
	// remoteFileListCallback是获取到最新的远端文件列表
	public string getRemoteFileListError() { return mRemoteFileListError; }
	public void startCheckFileList(string remoteFileListMD5, List<string> ignorePath, List<string> ignoreFile, Action successCallback, Action failCallback, DownloadFileListCallback remoteFileListCallback)
	{
		// 每次重新检查都生成新的代数。上一轮尚未返回的本地扫描/远端下载回调全部作废。
		int generation = ++mCheckFileListGeneration;
		logBase("Remote Version:" + mRemoteVersion +
				", Local Version:" + getLocalVersion() +
				", streamingAssetsVersion:" + mStreamingAssetsVersion +
				", persistVersion:" + mPersistentDataVersion +
				", streamingVersionPath:" + F_ASSET_BUNDLE_PATH + VERSION +
				", persistentVersionPath:" + F_PERSISTENT_ASSETS_PATH + VERSION);

		mRemoteFileListFailCallback = failCallback;
		mRemoteFileListError = null;
		mPersistentDone = false;
		mStreamingDone = false;
		mRemoteDone = false;
		mCheckFileListFailed = false;
		ignoreFile ??= new();
		ignoreFile.addUnique(VERSION);
		ignoreFile.addUnique(FILE_LIST);
		ignorePath ??= new();
		ignorePath.addUnique("/temp/");
		mSuccessCallback = successCallback;

		// 编辑器和不启用热更的版本不获取文件列表。
		if (isEditor() || !isEnableHotFix())
		{
			mStreamingDone = true;
			mPersistentDone = true;
			mRemoteDone = true;
			return;
		}

		bool localVersionHigher = compareVersion3(mRemoteVersion, getLocalVersion(), out _, out _) == VERSION_COMPARE.REMOTE_LOWER;
		if (!localVersionHigher && remoteFileListMD5.isEmpty())
		{
			notifyRemoteFileListFailed("远端FileList MD5为空", generation);
			return;
		}

		logBase("开始获取所有文件列表");
		// 获取StreamingAssets,PersistentPath的所有文件信息
		openFileList(F_ASSET_BUNDLE_PATH, generation, () =>
		{
			if (generation != mCheckFileListGeneration)
			{
				return;
			}
			logBase("获取StreamingAssets文件列表完成");
			mStreamingDone = true;
		}, ignorePath, ignoreFile);

		// 本地版本高于远端时只读取安装包清单，等待读取完成后再判断是否为全量包。
		if (localVersionHigher)
		{
			mPersistentDone = true;
			mRemoteDone = true;
			return;
		}

		openFileList(F_PERSISTENT_ASSETS_PATH, generation, () =>
		{
			if (generation != mCheckFileListGeneration)
			{
				return;
			}
			logBase("获取PersistentPath文件列表完成");
			mPersistentDone = true;
		}, ignorePath, ignoreFile);

		// 先读本地缓存的文件列表
		// 如果本地的信息与远端的不一致,再下载,因为要减少不必要的下载量
		// 减少流量消耗以及时间消耗,下载一次可能会需要消耗500毫秒
		string prefsKey = "FileListRemote";
		string content = UnityEngine.PlayerPrefs.GetString(prefsKey);
		if (content.isEmpty() || !string.Equals(remoteFileListMD5, generateFileMD5(stringToBytes(content)), StringComparison.OrdinalIgnoreCase))
		{
			if (remoteFileListCallback == null)
			{
				notifyRemoteFileListFailed("远端FileList下载回调为空", generation);
				return;
			}
			remoteFileListCallback((string content0) =>
			{
				if (generation != mCheckFileListGeneration)
				{
					return;
				}
				if (content0.isEmpty())
				{
					notifyRemoteFileListFailed("下载到的远端FileList为空", generation);
					return;
				}
				string downloadedMD5 = generateFileMD5(stringToBytes(content0));
				if (!string.Equals(downloadedMD5, remoteFileListMD5, StringComparison.OrdinalIgnoreCase))
				{
					notifyRemoteFileListFailed("远端FileList MD5校验失败,target:" + remoteFileListMD5 + ", local:" + downloadedMD5, generation);
					return;
				}
				if (checkRemoteList(content0, generation))
				{
					UnityEngine.PlayerPrefs.SetString(prefsKey, content0);
				}
			});
		}
		else
		{
			checkRemoteList(content, generation);
		}
	}
	// path为绝对路径
	protected void openFileList(string path, int generation, Action callback, List<string> ignorePath, List<string> ignoreFile)
	{
		if (generation != mCheckFileListGeneration)
		{
			return;
		}
		DateTime start = DateTime.Now;
		string fileListFullPath = path + FILE_LIST;
		bool isPersistentPath = path == F_PERSISTENT_ASSETS_PATH;
		// 本地已经有生成好的FileList文件,不过即使读取的是已经生成好的文件信息,也要再获取所有文件的文件名和大小进行校验,避免记录错误的信息
		openTxtFileAsync(fileListFullPath, false, (string content) =>
		{
			if (generation != mCheckFileListGeneration)
			{
				return;
			}
			if (!content.isEmpty())
			{
				Dictionary<string, GameFileInfo> fileInfoList = new();
				parseFileList(content, fileInfoList);
				List<string> fileList = null;
				// 扫描本地文件进行校验,只有PersistentPath中的才能扫描,且webgl无法扫描
				bool isSame = true;
				if (!isWebGL() && isPersistentPath)
				{
					// 旧版可能已把SQLite缓存写入本地清单,比较时两边都要排除。
					foreach (string file in new List<string>(fileInfoList.Keys))
					{
						if (isLegacySQLiteCacheFile(file))
						{
							fileInfoList.Remove(file);
						}
					}
					fileList = new();
					findFilesInternal(path, fileList, null, true);
					for (int i = 0; i < fileList.Count; ++i)
					{
						string file = fileList[i];
						string relativePath = file.removeStartCount(path.Length);
						if (isLegacySQLiteCacheFile(relativePath) || isIgnorePath(file, ignorePath) || ignoreFile.Contains(getFileNameWithSuffix(file)))
						{
							fileList.RemoveAt(i--);
						}
						else
						{
							fileList[i] = relativePath;
						}
					}
					isSame = fileInfoList.Count == fileList.Count;
					if (isSame)
					{
						List<string> existFileList = new(fileInfoList.Keys);
						existFileList.Sort();
						fileList.Sort();
						for (int i = 0; i < fileList.Count; ++i)
						{
							if (existFileList[i] != fileList[i])
							{
								logBase("因为文件列表中记录的文件与实际的不一致,所以重新扫描:" + fileListFullPath);
								isSame = false;
								break;
							}
						}
					}
					// 仅对Persistent做真实文件大小校验。大小检查成本很低,但能发现写盘中断/文件截断。
					// 只有发现不一致时才进入后面的完整扫描并重新计算MD5,避免每次启动都读取所有AB。
					if (isSame)
					{
						foreach (var item in fileInfoList)
						{
							long realSize = getFileSize(path + item.Key);
							if (realSize != item.Value.mFileSize)
							{
								logBase("因为文件实际大小与FileList记录不一致,所以重新扫描:" + item.Key +
									", record:" + item.Value.mFileSize + ", real:" + realSize);
								isSame = false;
								break;
							}
						}
					}
					else
					{
						logBase("因为文件列表中文件数量与实际的不一致,所以重新扫描:" + fileListFullPath + ", fileInfoList.Count:" + fileInfoList.Count + ", fileList.Count:" + fileList.Count);
					}
				}
				if (isSame)
				{
					setFileListToAssetSystem(path, fileInfoList);
					logBase("读取文件列表耗时:" + (int)(DateTime.Now - start).TotalMilliseconds + "毫秒, file:" + fileListFullPath);
					callback?.Invoke();
				}
				else if (fileList != null)
				{
					for (int i = 0; i < fileList.Count; ++i)
					{
						fileList[i] = path + fileList[i];
					}
					generateLocalFileList(path, fileList, generation, callback);
				}
			}
			// 本地没有FileList,则查找所有文件,生成文件信息列表
			else
			{
				List<string> fileList = new();
				// webgl无法去扫描文件列表
				if (!isWebGL())
				{
					if (path == F_ASSET_BUNDLE_PATH)
					{
						findStreamingAssetsFiles(path, fileList, null, true, true);
					}
					else
					{
						findFilesInternal(path, fileList, null, true);
					}
				}
				if (!fileList.isEmpty())
				{
					int count = fileList.Count;
					for (int i = 0; i < fileList.Count; ++i)
					{
						string file = fileList[i];
						if (isIgnorePath(file, ignorePath) || 
							ignoreFile.Contains(getFileNameWithSuffix(file)) ||
							isPersistentPath && isLegacySQLiteCacheFile(file.removeStartCount(path.Length)))
						{
							fileList.RemoveAt(i--);
						}
					}
					logBase("本地找不到文件列表,重新遍历本地文件生成," + path);
				}
				else
				{
					logBase("本地文件为空,path:" + path);
				}
				generateLocalFileList(path, fileList, generation, callback);
			}
		});
	}
	protected void generateLocalFileList(string path, List<string> fileList, int generation, Action callback)
	{
		if (generation != mCheckFileListGeneration)
		{
			return;
		}
		if (fileList.isEmpty())
		{
			setFileListToAssetSystem(path, null);
			if (path == F_PERSISTENT_ASSETS_PATH)
			{
				writeFileList(path, generatePersistentAssetFileList());
			}
			callback?.Invoke();
			return;
		}

		DateTime start = DateTime.Now;
		Dictionary<string, GameFileInfo> fileInfoList = new();
		int finishCount = 0;
		openFileListAsync(fileList, true, (string fileName, byte[] bytes) =>
		{
			if (generation != mCheckFileListGeneration)
			{
				return;
			}
			if (bytes != null)
			{
				string relativeFileName = fileName.removeStartCount(path.Length);
				GameFileInfo info = new()
				{
					mFileName = relativeFileName,
					mFileSize = bytes.Length,
					mMD5 = generateFileMD5(bytes)
				};
				fileInfoList[relativeFileName] = info;
			}
			else
			{
				logWarningBase("读取本地资源失败,将按本地缺失处理:" + fileName);
			}

			if (++finishCount == fileList.Count)
			{
				setFileListToAssetSystem(path, fileInfoList);
				if (path == F_PERSISTENT_ASSETS_PATH)
				{
					writeFileList(path, generatePersistentAssetFileList());
				}
				logBase("遍历本地文件生成文件列表耗时:" + (int)(DateTime.Now - start).TotalMilliseconds + "毫秒, path:" + path);
				callback?.Invoke();
			}
		});
	}
	protected bool checkRemoteList(string content, int generation)
	{
		if (generation != mCheckFileListGeneration)
		{
			return false;
		}
		Dictionary<string, GameFileInfo> remoteFileList = new();
		DateTime start0 = DateTime.Now;
		try
		{
			parseFileList(content, remoteFileList);
		}
		catch (Exception e)
		{
			logExceptionBase(e);
			notifyRemoteFileListFailed("远端FileList解析异常", generation);
			return false;
		}
		if (remoteFileList.isEmpty())
		{
			notifyRemoteFileListFailed("远端FileList没有有效文件记录", generation);
			return false;
		}
		if (generation != mCheckFileListGeneration)
		{
			return false;
		}
		logBase("获取远端文件列表耗时:" + (int)(DateTime.Now - start0).TotalMilliseconds + "毫秒");
		remoteFileList.Remove(VERSION);
		remoteFileList.Remove(FILE_LIST);
		setRemoteAssetsFile(remoteFileList);
		logBase("远端资源文件数量:" + remoteFileList.Count);
		mRemoteDone = true;
		return true;
	}
	protected void notifyRemoteFileListFailed(string reason, int generation)
	{
		if (generation != mCheckFileListGeneration || mCheckFileListFailed)
		{
			return;
		}
		logWarningBase("获取远端FileList失败:" + reason);
		mRemoteFileListError = reason;
		mCheckFileListFailed = true;
		mRemoteDone = false;
		mRemoteFileListFailCallback?.Invoke();
	}
	protected void setFileListToAssetSystem(string path, Dictionary<string, GameFileInfo> fileInfoList)
	{
		if (path == F_ASSET_BUNDLE_PATH)
		{
			setStreamingAssetsFile(fileInfoList);
			logBase("StreamingAssets资源文件数量:" + fileInfoList.count());
		}
		else if (path == F_PERSISTENT_ASSETS_PATH)
		{
			setPersistentAssetsFile(fileInfoList);
			logBase("PersistentPath资源文件数量:" + fileInfoList.count());
		}
		else
		{
			logErrorBase("setFileListToAssetSystem path error:" + path);
		}
	}
	protected static bool isLegacySQLiteCacheFile(string relativePath)
	{
		return relativePath.StartsWith(SQLITE_CACHE_DIRECTORY) &&
			   relativePath.EndsWith(".db") && 
			   relativePath.IndexOf('/', SQLITE_CACHE_DIRECTORY.Length) < 0;
	}
	protected bool isIgnorePath(string fullPath, List<string> ignorePath)
	{
		if (ignorePath == null)
		{
			return false;
		}
		foreach (string path in ignorePath)
		{
			if (fullPath.Contains(path))
			{
				return true;
			}
		}
		return false;
	}
	protected void setStreamingAssetsFile(Dictionary<string, GameFileInfo> infoList) { mStreamingAssetsFileList.setRange(infoList); }
	protected void setPersistentAssetsFile(Dictionary<string, GameFileInfo> infoList) { mPersistentAssetsFileList.setRange(infoList); }
	protected void setRemoteAssetsFile(Dictionary<string, GameFileInfo> infoList) { mRemoteAssetsFileList.setRange(infoList); }
}
