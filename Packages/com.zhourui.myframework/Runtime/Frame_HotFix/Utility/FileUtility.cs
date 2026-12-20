using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using static FrameBaseDefine;
using static FrameBaseUtility;
using static FrameDefine;
using static StringUtility;
using static UnityUtility;

// 文件工具函数类
public class FileUtility
{
	private static List<string> mTempPatternList = new();   // 用于避免GC
	private static List<string> mTempFileList = new();      // 用于避免GC
	private static List<string> mTempFileList1 = new();     // 用于避免GC
	private static byte[] BOM = new byte[] { 0xEF, 0xBB, 0xBF };    // UTF8的BOM头
	public static void validPath(ref string path)
	{
		// 不以/结尾,则加上/
		if (!path.isEmpty() && path[^1] != '/')
		{
			path += "/";
		}
	}
	public static string validPath(string path)
	{
		// 不以/结尾,则加上/
		if (!path.isEmpty() && path[^1] != '/')
		{
			path += "/";
		}
		return path;
	}
	// fileNameList为绝对路径
	public static IEnumerator openFileListAsyncInternal(List<string> fileNameList, bool errorIfNull, StringBytesCallback callback)
	{
		int count = fileNameList.Count;
		if (count == 0)
		{
			callback?.Invoke(null, null);
			yield break;
		}
		for (int i = 0; i < count; ++i)
		{
			string fileName = fileNameList[i];
			yield return openFileAsyncInternal(fileName, errorIfNull, (byte[] bytes) =>
			{
				callback?.Invoke(fileName, bytes);
			});
		}
	}
	// fileName为绝对路径
	public static void openFileAsync(string fileName, bool errorIfNull, BytesCallback callback)
	{
		if (!isFileExist(fileName))
		{
			if (errorIfNull)
			{
				logError("file not exist:" + fileName);
			}
			try
			{
				callback?.Invoke(null);
			}
			catch (Exception e)
			{
				logException(e);
			}
			return;
		}
		GameEntryBase.startCoroutine(openFileAsyncInternal(fileName, errorIfNull, callback));
	}
	// fileNameList为绝对路径
	public static void openFileListAsync(List<string> fileNameList, bool errorIfNull, StringBytesCallback callback)
	{
		GameEntryBase.startCoroutine(openFileListAsyncInternal(fileNameList, errorIfNull, callback));
	}
	public static void openTxtFileAsync(string fileName, bool errorIfNull, StringCallback callback)
	{
		openFileAsync(fileName, errorIfNull, (byte[] bytes) =>
		{
			if (bytes == null)
			{
				callback?.Invoke(null);
				return;
			}
			int offset = 0;
			if (bytes.Length >= BOM.Length &&
				bytes[0] == BOM[0] &&
				bytes[1] == BOM[1] &&
				bytes[2] == BOM[2])
			{
				offset = BOM.Length;
			}
			callback?.Invoke(bytes.bytesToString(offset, bytes.Length - offset));
		});
	}
	public static void openTxtFileLinesAsync(string fileName, bool errorIfNull, StringArrayCallback callback)
	{
		openFileAsync(fileName, errorIfNull, (byte[] bytes) =>
		{
			if (bytes == null)
			{
				callback?.Invoke(null);
				return;
			}
			int offset = 0;
			if (bytes.Length >= BOM.Length &&
				bytes[0] == BOM[0] &&
				bytes[1] == BOM[1] &&
				bytes[2] == BOM[2])
			{
				offset = BOM.Length;
			}
			callback?.Invoke(bytes.bytesToString(offset, bytes.Length - offset).splitLine());
		});
	}
	// 打开一个二进制文件,fileName为绝对路径,返回值为文件长度
	// 使用完毕后需要使用releaseFile回收文件内存
	// 这里添加Sync后缀是为了避免跟EditorFileUtility命名冲突
	public static byte[] openFileSync(string fileName, bool errorIfNull)
	{
		byte[] fileBuffer = null;
		try
		{
			if (isEditor() || isIOS() || isWindows())
			{
				using FileStream fs = new(fileName, FileMode.Open, FileAccess.Read);
				if (fs == null)
				{
					if (errorIfNull)
					{
						logError("文件加载失败! : " + fileName);
					}
					return null;
				}
				int fileSize = (int)fs.Length;
				fileBuffer = new byte[fileSize];
				fs.Read(fileBuffer, 0, fileSize);
				return fileBuffer;
			}
			else if (isAndroid())
			{
				// 安卓平台如果要读取StreamingAssets下的文件,只能使用AssetManager
				if (fileName.startWith(F_STREAMING_ASSETS_PATH))
				{
					// 改为相对路径
					fileName = fileName.removeStartCount(F_STREAMING_ASSETS_PATH.Length);
					fileBuffer = AndroidAssetLoader.loadAsset(fileName, errorIfNull);
				}
				// 安卓平台如果要读取persistentDataPath的文件,则可以使用File
				else if (fileName.startWith(F_PERSISTENT_DATA_PATH))
				{
					fileBuffer = AndroidAssetLoader.loadFile(fileName, errorIfNull);
				}
				else
				{
					logError("openFile invalid path : " + fileName);
				}
				if (fileBuffer == null && errorIfNull)
				{
					logError("open file failed! filename : " + fileName);
				}
				return fileBuffer;
			}
#if UNITY_WEBGL
			else if (isWebGL())
			{
				if (isByteDance())
				{
					return TTFileSystem.readBytes(fileName);
				}
				else if (isWeiXin())
				{
					return WeChatFileSystem.readBytes(fileName);
				}
				else if (isOppo() || isVivo())
				{
					return QuickGameFileSystem.readBytes(fileName);
				}
				else
				{
					return File.ReadAllBytes(fileName);
				}
			}
#endif
		}
		catch (Exception e)
		{
			if (errorIfNull)
			{
				logException(e, "文件加载失败! : " + fileName);
			}
		}
		return null;
	}
	// 打开一个文本文件,fileName为绝对路径
	public static string openTxtFileSync(string fileName, bool errorIfNull)
	{
		byte[] fileContent = openFileSync(fileName, errorIfNull);
		if (fileContent == null)
		{
			return EMPTY;
		}
		// 如果有BOM头,则需要去掉
		int offset = 0;
		if (fileContent.Length >= BOM.Length &&
			fileContent[0] == BOM[0] &&
			fileContent[1] == BOM[1] &&
			fileContent[2] == BOM[2])
		{
			offset = BOM.Length;
		}
		return fileContent.bytesToString(offset, fileContent.Length - offset);
	}
	// 打开一个文本文件,fileName为绝对路径,并且自动将文件拆分为多行,移除末尾的换行符(\r或者\n),存储在fileLines中,包含空行,返回值是行数
	public static int openTxtFileLinesSync(string fileName, out string[] fileLines, bool errorIfNull = true, bool keepEmptyLine = true)
	{
		string fileContent = openTxtFileSync(fileName, errorIfNull);
		if (fileContent.isEmpty())
		{
			fileLines = null;
			return 0;
		}
		fileContent.splitLine(out fileLines, !keepEmptyLine);
		return fileLines.count();
	}
	// 打开一个文本文件,fileName为绝对路径,并且自动将文件拆分为多行,移除末尾的换行符(\r或者\n),存储在fileLines中,包含空行,返回值是行数
	public static string[] openTxtFileLinesSync(string fileName, bool errorIfNull = true, bool keepEmptyLine = true)
	{
		openTxtFileLinesSync(fileName, out string[] lines, errorIfNull, keepEmptyLine);
		return lines;
	}
	public static void writeFile(string fileName, byte[] buffer)
	{
		writeFile(fileName, buffer, buffer.Length, false);
	}
	// 写一个文本文件,fileName为绝对路径,content是写入的字符串
	public static void writeFile(string fileName, byte[] buffer, int size, bool addBOM)
	{
		if (fileName == null)
		{
			return;
		}
		// 检测路径是否存在,如果不存在就创建一个
		createDir(getFilePath(fileName));
		// Android 资源缓存可直接写入，避免大块字节数组跨 JNI 传递。
		if (isEditor() || isIOS() || isWindows() ||
			(isAndroid() && fileName.StartsWith(F_PERSISTENT_ASSETS_PATH, StringComparison.Ordinal)))
		{
			using FileStream file = new(fileName, FileMode.Create, FileAccess.Write);
			if (!buffer.isEmpty() && size > 0)
			{
				if (addBOM)
				{
					file.Write(BOM, 0, BOM.Length);
				}
				file.Write(buffer, 0, size);
			}
			file.Flush();
		}
		else if (isAndroid())
		{
			AndroidAssetLoader.writeFile(fileName, buffer, size, false);
		}
#if UNITY_WEBGL
		else if (isWebGL())
		{
			if (buffer.Length > size)
			{
				logWarningBase("写入的文件长度小于buffer的长度,将会产生一次复制和GC");
				byte[] buffer0 = new byte[size];
				Buffer.BlockCopy(buffer, 0, buffer0, 0, buffer0.Length);
				buffer = buffer0;
			}
			if (isWeiXin())
			{
				WeChatFileSystem.writeBytes(fileName, buffer);
			}
			else if (isByteDance())
			{
				TTFileSystem.writeBytes(fileName, buffer);
			}
			else if (isOppo() || isVivo())
			{
				if (addBOM && size > 0)
				{
					byte[] bytes = new byte[BOM.Length + buffer.Length];
					Buffer.BlockCopy(BOM, 0, bytes, 0, BOM.Length);
					Buffer.BlockCopy(buffer, 0, bytes, BOM.Length, buffer.Length);
					buffer = bytes;
				}
				QuickGameFileSystem.writeBytes(fileName, buffer);
			}
			else
			{
				using FileStream file = new(fileName, FileMode.Create, FileAccess.Write);
				if (addBOM && size > 0)
				{
					file.Write(BOM, 0, BOM.Length);
				}
				file.Write(buffer, 0, size);
			}
		}
#endif
	}
	// 写一个文本文件,fileName为绝对路径,content是写入的字符串
	public static void writeTxtFile(string fileName, string content, bool addBOM = false)
	{
		if (isEditor() || isIOS() || isWindows())
		{
			byte[] bytes = content.toBytes();
			if (bytes != null)
			{
				writeFile(fileName, bytes, bytes.Length, addBOM);
			}
		}
		else if (isAndroid())
		{
			// 检测路径是否存在,如果不存在就创建一个
			createDir(getFilePath(fileName));
			AndroidAssetLoader.writeTxtFile(fileName, content, false);
		}
#if UNITY_WEBGL
		else if (isWebGL())
		{
			if (isWeiXin())
			{
				WeChatFileSystem.writeText(fileName, content);
			}
			else if (isByteDance())
			{
				TTFileSystem.writeText(fileName, content);
			}
			else if (isOppo() || isVivo())
			{
				byte[] bytes = content.toBytes();
				writeFile(fileName, bytes, bytes.Length, addBOM);
			}
			else
			{
				byte[] bytes = content.toBytes();
				writeFile(fileName, bytes, bytes.Length, addBOM);
			}
		}
#endif
	}
	// 重命名文件,参数为绝对路径
	public static bool renameFile(string fileName, string newName)
	{
#if UNITY_WEBGL
		if (!isEditor() && isWebGL() && (isOppo() || isVivo()))
		{
			return QuickGameFileSystem.renameFile(fileName, newName);
		}
#endif
		if (!isEditor() && (isAndroid() || isWebGL()))
		{
			logError("can not rename file on android or webgl!");
			return false;
		}
		if (!isFileExist(fileName) || isFileExist(newName))
		{
			return false;
		}
		try
		{
			Directory.Move(fileName, newName);
		}
		catch (Exception e)
		{
			logException(e, "fileName:" + fileName + ", newName:" + newName);
		}
		return true;
	}
	// 删除目录,参数为绝对路径
	public static void deleteFolder(string path)
	{
		validPath(ref path);
		if (!isDirExist(path))
		{
			return;
		}
		if (isEditor() || isIOS() || isWindows())
		{
			// 先删除所有文件夹
			foreach (string dir in Directory.GetDirectories(path))
			{
				deleteFolder(dir);
			}
			// 再删除所有文件
			foreach (string file in Directory.GetFiles(path))
			{
				deleteFile(file);
			}
			// 再删除文件夹自身
			Directory.Delete(path);
		}
		else if (isAndroid())
		{
			if (!AndroidAssetLoader.deleteDirectory(path))
			{
				logWarning("删除目录失败:" + path);
			}
		}
#if UNITY_WEBGL
		else if (isWebGL())
		{
			if (isByteDance())
			{
				TTFileSystem.deleteDirectory(path);
			}
			else if (isWeiXin())
			{
				WeChatFileSystem.deleteDirectory(path);
			}
			else if (isOppo() || isVivo())
			{
				QuickGameFileSystem.deleteDirectory(path);
			}
			else
			{
				Directory.Delete(path);
			}
		}
#endif
	}
	// 删除path中的所有空目录,参数为绝对路径,deleteSelfIfEmpty表示path本身为空时是否需要删除
	public static bool deleteEmptyFolder(string path, bool deleteSelfIfEmpty = true)
	{
		if (!isEditor() && (isAndroid() || isWebGL()))
		{
			logError("can not delete empty dir on android or webgl!");
			return false;
		}
		validPath(ref path);
		// 先删除所有空的文件夹
		bool isEmpty = true;
		foreach (string dir in Directory.GetDirectories(path))
		{
			isEmpty = deleteEmptyFolder(dir, true) && isEmpty;
		}
		isEmpty = isEmpty && Directory.GetFiles(path).Length == 0;
		if (isEmpty && deleteSelfIfEmpty)
		{
			Directory.Delete(path);
			File.Delete(removeEndSlash(path) + ".meta");
		}
		return isEmpty;
	}
	// 移动文件,参数为绝对路径
	public static bool moveFile(string source, string dest, bool overwrite = true)
	{
#if UNITY_WEBGL
		if (!isEditor() && isWebGL() && (isOppo() || isVivo()))
		{
			if (!isFileExist(source) || !overwrite && isFileExist(dest))
			{
				return false;
			}
			QuickGameFileSystem.copyFile(source, dest, overwrite);
			QuickGameFileSystem.deleteFile(source);
			return true;
		}
#endif
		if (!isEditor() && (isAndroid() || isWebGL()))
		{
			logError("can not move file on android or webgl!");
			return false;
		}
		if (!isFileExist(source))
		{
			return false;
		}
		if (isFileExist(dest))
		{
			// 先删除目标文件,因为File.Move不支持覆盖文件,目标文件存在时,File.Move会失败
			if (!overwrite)
			{
				return false;
			}
			deleteFile(dest);
		}
		else
		{
			// 如果目标文件所在的目录不存在,则先创建目录
			createDir(getFilePath(dest));
		}
		File.Move(source, dest);
		return true;
	}
	// 拷贝文件,参数为绝对路径
	public static void copyFileAsync(string source, string dest, Action doneCallback)
	{
		openFileAsync(source, true, (byte[] bytes) =>
		{
			if (bytes != null)
			{
				// 如果目标文件所在的目录不存在,则先创建目录
				createDir(getFilePath(dest));
				writeFile(dest, bytes, bytes.Length, false);
			}
			doneCallback?.Invoke();
		});
	}
	// 删除文件,参数为绝对路径
	public static bool deleteFile(string path)
	{
		path = path.rightToLeft();
		if (!isFileExist(path))
		{
			return false;
		}
		try
		{
			if (isEditor() || isIOS() || isWindows())
			{
				File.Delete(path);
			}
			else if (isAndroid())
			{
				return AndroidAssetLoader.deleteFile(path);
			}
#if UNITY_WEBGL
			else if (isWebGL())
			{
				if (isByteDance())
				{
					TTFileSystem.deleteFile(path);
				}
				else if (isWeiXin())
				{
					WeChatFileSystem.deleteFile(path);
				}
				else if (isOppo() || isVivo())
				{
					QuickGameFileSystem.deleteFile(path);
				}
				else
				{
					File.Delete(path);
				}
			}
#endif
		}
		catch (Exception e)
		{
			logWarning(e.Message);
			return false;
		}
		return true;
	}
	// 获得文件大小,file为绝对路径
	public static int getFileSize(string file)
	{
		file = file.rightToLeft();
		try
		{
			if (isEditor() || isIOS() || isWindows())
			{
				return (int)new FileInfo(file).Length;
			}
			else if (isAndroid())
			{
				return AndroidAssetLoader.getFileSize(file);
			}
#if UNITY_WEBGL
			else if (isWebGL())
			{
				if (isOppo() || isVivo())
				{
					return (int)QuickGameFileSystem.getFileSize(file);
				}
				if (!isByteDance() && !isWeiXin())
				{
					return (int)new FileInfo(file).Length;
				}
				logError("not supported getFileSize");
			}
#endif
			return 0;
		}
		catch (Exception e)
		{
			logException(e, "getFileSize error! file:" + file);
			return 0;
		}
	}
	// 目录是否存在,dir是绝对路径
	public static bool isDirExist(string dir)
	{
		if (dir.isEmpty() || dir == "./" || dir == "../")
		{
			return true;
		}
		validPath(ref dir);
		if (isEditor() || isIOS() || isWindows())
		{
			return Directory.Exists(dir);
		}
		else if (isAndroid())
		{
			// 安卓平台如果要读取StreamingAssets下的文件,只能使用AssetManager
			if (dir.startWith(F_STREAMING_ASSETS_PATH))
			{
				// 改为相对路径
				return AndroidAssetLoader.isAssetExist(dir.removeStartCount(F_STREAMING_ASSETS_PATH.Length));
			}
			// 安卓平台如果要读取persistentDataPath的文件,则可以使用File
			if (dir.startWith(F_PERSISTENT_DATA_PATH))
			{
				return AndroidAssetLoader.isDirExist(dir);
			}
			logError("isDirExist invalid path : " + dir);
			return false;
		}
#if UNITY_WEBGL
		else if (isWebGL())
		{
			// 由于小游戏的接口本身无法访问StreamingAssets,所以只要是StreamingAssets中的就直接返回true
			if (dir.startWith(F_STREAMING_ASSETS_PATH))
			{
				return true;
			}
			if (isByteDance())
			{
				return TTFileSystem.isDirectoryExist(dir);
			}
			else if (isWeiXin())
			{
				return WeChatFileSystem.isFileExist(dir);
			}
			else if (isOppo() || isVivo())
			{
				return QuickGameFileSystem.isDirectoryExist(dir);
			}
			else
			{
				return Directory.Exists(dir);
			}
		}
#endif
		return false;
	}
	// 文件是否存在,fileName为绝对路径
	public static bool isFileExist(string fileName)
	{
		if (fileName.isEmpty())
		{
			return false;
		}
		if (isEditor() || isIOS() || isWindows())
		{
			return File.Exists(fileName);
		}
		else if (isAndroid())
		{
			// 安卓平台如果要读取StreamingAssets下的文件,只能使用AssetManager
			if (fileName.startWith(F_STREAMING_ASSETS_PATH))
			{
				// 改为相对路径
				return AndroidAssetLoader.isAssetExist(fileName.removeStartCount(F_STREAMING_ASSETS_PATH.Length));
			}
			// 安卓平台如果要读取persistentDataPath的文件,则可以使用File
			if (fileName.startWith(F_PERSISTENT_DATA_PATH))
			{
				return AndroidAssetLoader.isFileExist(fileName);
			}
			logError("isFileExist invalid path : " + fileName);
			return false;
		}
#if UNITY_WEBGL
		else if (isWebGL())
		{
			// 由于小游戏的接口本身无法访问StreamingAssets,所以只要是StreamingAssets中的就直接返回true
			if (fileName.startWith(F_STREAMING_ASSETS_PATH))
			{
				return true;
			}
			if (isByteDance())
			{
				return TTFileSystem.isFileExist(fileName);
			}
			else if (isWeiXin())
			{
				return WeChatFileSystem.isFileExist(fileName);
			}
			else if (isOppo() || isVivo())
			{
				return QuickGameFileSystem.isFileExist(fileName);
			}
			else
			{
				return File.Exists(fileName);
			}
		}
#endif
		return false;
	}
	// 创建文件夹,dir绝对路径
	public static void createDir(string dir)
	{
		if (dir.isEmpty() || isDirExist(dir))
		{
			return;
		}
		// 如果有上一级目录,并且上一级目录不存在,则先创建上一级目录
		string parentDir = getFilePath(dir);
		if (parentDir != dir)
		{
			createDir(parentDir);
		}
		if (isEditor() || isIOS() || isWindows())
		{
			Directory.CreateDirectory(dir);
		}
		else if (isAndroid())
		{
			AndroidAssetLoader.createDirectoryRecursive(dir);
		}
#if UNITY_WEBGL
		else if (isWebGL())
		{
			if (isByteDance())
			{
				TTFileSystem.createDirectory(dir);
			}
			else if (isWeiXin())
			{
				WeChatFileSystem.createDirectory(dir);
			}
			else if (isOppo() || isVivo())
			{
				QuickGameFileSystem.createDirectory(dir);
			}
			else
			{
				Directory.CreateDirectory(dir);
			}
		}
#endif
	}
	// 查找指定目录下的所有文件,path为GameResources下的相对路径
	public static List<string> findResourcesFilesNonAlloc(string path, string pattern, bool recursive = true, bool keepAbsolutePath = false)
	{
		mTempPatternList.Clear();
		mTempPatternList.addNotEmpty(pattern);
		mTempFileList.Clear();
		findResourcesFiles(path, mTempFileList, mTempPatternList, recursive, keepAbsolutePath);
		return mTempFileList;
	}
	// 查找指定目录下的所有文件,path为GameResources下的相对路径
	public static List<string> findResourcesFilesNonAlloc(string path, List<string> patterns = null, bool recursive = true, bool keepAbsolutePath = false)
	{
		mTempFileList.Clear();
		findResourcesFiles(path, mTempFileList, patterns, recursive, keepAbsolutePath);
		return mTempFileList;
	}
	// 查找指定目录下的所有文件,path为GameResources下的相对路径
	public static void findResourcesFiles(string path, List<string> fileList, string pattern, bool recursive = true, bool keepAbsolutePath = false)
	{
		if (!isEditor() && (isAndroid() || isWebGL()))
		{
			logError("can not find resources files on android or webgl!");
			return;
		}
		mTempPatternList.Clear();
		mTempPatternList.addNotEmpty(pattern);
		findResourcesFiles(path, fileList, mTempPatternList, recursive);
	}
	// 查找指定目录下的所有文件,path为GameResources下的相对路径
	public static void findResourcesFiles(string path, List<string> fileList, List<string> patterns = null, bool recursive = true, bool keepAbsolutePath = false)
	{
		if (!isEditor() && (isAndroid() || isWebGL()))
		{
			logError("can not find resources files on android or webgl!");
			return;
		}
		validPath(ref path);
		path = path.ensurePrefix(F_GAME_RESOURCES_PATH);
		findFilesInternal(path, fileList, patterns, null, recursive);
		if (!keepAbsolutePath)
		{
			int removeLength = F_GAME_RESOURCES_PATH.Length;
			for (int i = 0; i < fileList.Count; ++i)
			{
				fileList[i] = fileList[i].removeStartCount(removeLength);
			}
		}
	}
	// 查找指定目录下的所有文件,path为StreamingAssets下的相对路径
	public static List<string> findStreamingAssetsFilesNonAlloc(string path, string pattern, bool recursive = true, bool keepAbsolutePath = false)
	{
		mTempPatternList.Clear();
		mTempPatternList.addNotEmpty(pattern);
		mTempFileList.Clear();
		findStreamingAssetsFiles(path, mTempFileList, mTempPatternList, recursive, keepAbsolutePath);
		return mTempFileList;
	}
	// 查找指定目录下的所有文件,path为StreamingAssets下的相对路径
	public static List<string> findStreamingAssetsFilesNonAlloc(string path, List<string> patterns = null, bool recursive = true, bool keepAbsolutePath = false)
	{
		mTempFileList.Clear();
		findStreamingAssetsFiles(path, mTempFileList, patterns, recursive, keepAbsolutePath);
		return mTempFileList;
	}
	// 查找指定目录下的所有文件,path为StreamingAssets下的相对路径
	public static void findStreamingAssetsFiles(string path, List<string> fileList, string pattern, bool recursive = true, bool keepAbsolutePath = false)
	{
		mTempPatternList.Clear();
		mTempPatternList.addNotEmpty(pattern);
		findStreamingAssetsFiles(path, fileList, mTempPatternList, recursive, keepAbsolutePath);
	}
	// 查找指定目录下的所有文件,path为StreamingAssets下的相对路径,返回的路径列表为绝对路径
	public static void findStreamingAssetsFiles(string path, List<string> fileList, List<string> patterns = null, bool recursive = true, bool keepAbsolutePath = false)
	{
#if UNITY_WEBGL
		if (isEditor() || isIOS() || isWindows() || isWebGL() && (isOppo() || isVivo()))
#else
		if (isEditor() || isIOS() || isWindows())
#endif
		{
			path = path.ensurePrefix(F_STREAMING_ASSETS_PATH);
			findFilesInternal(path, fileList, patterns, null, recursive);
			if (!keepAbsolutePath)
			{
				int removeLength = F_STREAMING_ASSETS_PATH.Length;
				for (int i = 0; i < fileList.Count; ++i)
				{
					fileList[i] = fileList[i].removeStartCount(removeLength);
				}
			}
		}
		else if (isAndroid())
		{
			// 转换为相对路径
			path = path.removeStart(F_STREAMING_ASSETS_PATH);
			AndroidAssetLoader.findAssets(path, fileList, patterns, recursive);
			// 查找后的路径本身就是相对路径,如果需要保留绝对路径,则需要将路径加上
			if (keepAbsolutePath)
			{
				for (int i = 0; i < fileList.Count; ++i)
				{
					fileList[i] = F_STREAMING_ASSETS_PATH + fileList[i];
				}
			}
		}
#if UNITY_WEBGL
		else if (isWebGL())
		{
			logError("not supported findStreamingAssetsFiles");
		}
#endif
	}
	// 查找指定目录下的所有目录,path为StreamingAssets下的相对路径,返回的路径列表为绝对路径
	public static void findStreamingAssetsFolders(string path, List<string> folderList, bool recursive = true, bool keepAbsolutePath = false)
	{
#if UNITY_WEBGL
		if (isEditor() || isIOS() || isWindows() || isWebGL() && (isOppo() || isVivo()))
#else
		if (isEditor() || isIOS() || isWindows())
#endif
		{
			// 非安卓平台则查找普通的文件夹
			path = path.ensurePrefix(F_STREAMING_ASSETS_PATH);
			findFolders(path, folderList, null, recursive);
			if (!keepAbsolutePath)
			{
				int removeLength = F_STREAMING_ASSETS_PATH.Length;
				for (int i = 0; i < folderList.Count; ++i)
				{
					folderList[i] = folderList[i].removeStartCount(removeLength);
				}
			}
		}
		if (isAndroid())
		{
			// 转换为相对路径
			path = path.removeStart(F_STREAMING_ASSETS_PATH);
			AndroidAssetLoader.findAssetsFolder(path, folderList, recursive);
			// 查找后的路径本身就是相对路径,如果需要保留绝对路径,则需要将路径加上
			if (keepAbsolutePath)
			{
				for (int i = 0; i < folderList.Count; ++i)
				{
					folderList[i] = F_STREAMING_ASSETS_PATH + folderList[i];
				}
			}
		}
#if UNITY_WEBGL
		else if (isWebGL() && !isOppo() && !isVivo())
		{
			logError("not supported findStreamingAssetsFolders");
		}
#endif
	}
	// 查找指定目录下的所有文件,path为绝对路径
	public static List<string> findFilesNonAlloc(string path, string pattern, bool recursive = true)
	{
		mTempPatternList.Clear();
		mTempPatternList.addNotEmpty(pattern);
		mTempFileList1.Clear();
		findFilesInternal(path, mTempFileList1, mTempPatternList, null, recursive);
		return mTempFileList1;
	}
	// 查找指定目录下的所有文件,path为绝对路径
	public static List<string> findFilesNonAlloc(string path, List<string> patterns = null, bool recursive = true)
	{
		mTempFileList1.Clear();
		findFilesInternal(path, mTempFileList1, patterns, null, recursive);
		return mTempFileList1;
	}
	public static void findFiles(string path, List<string> fileList, List<string> patterns)
	{
		findFilesInternal(path, fileList, patterns, null, true);
	}
	public static void findFiles(string path, List<string> fileList, string pattern, bool recursive = true)
	{
		if (isMainThread())
		{
			mTempPatternList.Clear();
			mTempPatternList.addNotEmpty(pattern);
			findFilesInternal(path, fileList, mTempPatternList, null, recursive);
		}
		else
		{
			findFilesInternal(path, fileList, new List<string>() { pattern }, null, true);
		}
	}
	public static void findFiles(string path, List<string> fileList, bool recursive = true)
	{
		findFilesInternal(path, fileList, null, null, recursive);
	}
	public static List<string> findFilesExcludeNonAlloc(string path, List<string> excludePatterns, bool recursive = true)
	{
		mTempFileList1.Clear();
		findFilesInternal(path, mTempFileList1, null, excludePatterns, recursive);
		return mTempFileList1;
	}
	// 查找指定目录下的所有文件,path为绝对路径
	public static void findFilesInternal(string path, List<string> fileList, List<string> patterns, List<string> excludePatterns, bool recursive)
	{
		try
		{
			if (isEditor() || isIOS() || isWindows())
			{
				validPath(ref path);
				if (!isDirExist(path))
				{
					return;
				}
				DirectoryInfo folder = new(path);
				foreach (FileInfo info in folder.GetFiles())
				{
					string fileName = info.Name;
					bool isExclude = false;
					foreach (string pattern in excludePatterns.safe())
					{
						if (fileName.endWith(pattern, false))
						{
							isExclude = true;
							break;
						}
					}
					if (isExclude)
					{
						continue;
					}
					// 不需要过滤,则直接放入列表
					fileList.addIf(path + fileName, patterns.isEmpty());
					// 如果需要过滤后缀名,则判断后缀
					foreach (string pattern in patterns.safe())
					{
						if (fileList.addIf(path + fileName, fileName.endWith(pattern, false)))
						{
							break;
						}
					}
				}
				// 查找所有子目录
				if (recursive)
				{
					foreach (string dir in Directory.GetDirectories(path))
					{
						findFilesInternal(dir, fileList, patterns, excludePatterns, recursive);
					}
				}
			}
			else if (isAndroid())
			{
				AndroidAssetLoader.findFiles(path, fileList, patterns, recursive);
			}
#if UNITY_WEBGL
			else if (isWebGL())
			{
				if (isOppo() || isVivo())
				{
					QuickGameFileSystem.findFiles(path, fileList, patterns, excludePatterns, recursive);
				}
				else
				{
					logError("not supported findFilesInternal");
				}
			}
#endif
		}
		// 此处暂时不抛出异常信息
		catch (Exception e)
		{
			if (isEditor())
			{
				log(e.Message);
			}
		}
	}
	// 得到指定目录下的所有第一级子目录,path为绝对路径
	public static bool findFolders(string path, List<string> dirList, List<string> excludeList, bool recursive = true)
	{
		// 非安卓平台则查找普通文件夹
		try
		{
			validPath(ref path);
			if (!isDirExist(path))
			{
				return false;
			}
			if (isEditor() || isIOS() || isWindows())
			{
				foreach (string dir in Directory.GetDirectories(path))
				{
					if (excludeList.contains(getFileNameThread(dir)))
					{
						continue;
					}
					dirList.Add(dir);
					if (recursive)
					{
						findFolders(dir, dirList, excludeList, recursive);
					}
				}
			}
			else if (isAndroid())
			{
				AndroidAssetLoader.findFolders(path, dirList, recursive);
			}
#if UNITY_WEBGL
			else if (isWebGL())
			{
				if (isOppo() || isVivo())
				{
					QuickGameFileSystem.findFolders(path, dirList, excludeList, recursive);
				}
				else
				{
					logError("not supported findFolders");
				}
			}
#endif
		}
		// 只捕获异常,暂时不抛出报错信息
		catch (Exception e)
		{
			if (isEditor())
			{
				log(e.Message);
			}
		}
		return true;
	}
	// 计算一个文件的MD5,fileName为绝对路径
	public static void generateFileMD5(string fileName, StringCallback callback)
	{
		if (callback == null)
		{
			return;
		}
		if (isEditor() || isIOS() || isWindows() || isWebGL())
		{
			openFileAsync(fileName, true, (byte[] fileContent) =>
			{
				callback(generateFileMD5(fileContent, fileContent.Length));
			});
		}
		// 安卓平台下容易oom,所以调用java的函数通过流的方式来计算md5
		else if (isAndroid())
		{
			string md5 = AndroidAssetLoader.generateMD5(fileName);
			if (md5 == null)
			{
				return;
			}
			callback(md5.ToLower());
		}
	}
	public static void generateMD5List(List<string> fileNameList, StringListCallback callback)
	{
		if (callback == null)
		{
			return;
		}
		if (isEditor() || isWindows() || isWebGL())
		{
			GameEntryBase.startCoroutine(generateMD5ListAsyncInternal(fileNameList, callback));
		}
		else if (isIOS())
		{
			callback?.Invoke(generateMD5ListInternalIOS(fileNameList));
		}
		// 安卓平台下容易oom,所以调用java的函数通过流的方式来计算md5
		else if (isAndroid())
		{
			List<string> list = new();
			AndroidAssetLoader.generateMD5List(fileNameList, list);
			int count = list.Count;
			for (int i = 0; i < count; ++i)
			{
				list[i] = list[i].ToLower();
			}
			callback(list);
		}
	}
	// 计算一个文件的MD5
	public static string generateFileMD5(byte[] fileContent, int length = -1)
	{
		if (fileContent.count() == 0)
		{
			return EMPTY;
		}
		if (length < 0)
		{
			length = fileContent.Length;
		}
		byte[] md5Bytes = null;
		try
		{
			using MD5CryptoServiceProvider md5Obj = new();
			md5Bytes = md5Obj.ComputeHash(fileContent, 0, length);
		}
		catch (Exception e)
		{
			logError(e.Message);
		}
		return bytesToHEXString(md5Bytes, 0, 0, false, false);
	}
	// 筛选出新增和内容被修改的文件
	public static List<string> checkNeedUploadFile(Dictionary<string, GameFileInfo> remoteList, Dictionary<string, GameFileInfo> localInfoList)
	{
		List<string> modifyList = new();
		checkNeedUploadFile(modifyList, remoteList, localInfoList);
		return modifyList;
	}
	// 筛选出新增和内容被修改的文件
	public static void checkNeedUploadFile(List<string> modifyList, Dictionary<string, GameFileInfo> remoteList, Dictionary<string, GameFileInfo> localInfoList)
	{
		// 新增文件和已修改文件都认为是已修改文件
		// 遍历本地文件列表
		foreach (var item in localInfoList)
		{
			GameFileInfo localInfo = item.Value;
			// 如果不在远端文件列表中,则是新增的文件,在远端文件中,但是大小或MD5不同,则是已修改的文件
			if (!remoteList.TryGetValue(localInfo.mFileName, out GameFileInfo info) ||
				info.mFileSize != localInfo.mFileSize ||
				info.mMD5 != localInfo.mMD5)
			{
				modifyList.Add(localInfo.mFileName);
				if (remoteList.ContainsKey(localInfo.mFileName))
				{
					if (info.mFileSize != localInfo.mFileSize)
					{
						log("文件:" + localInfo.mFileName + "与本地大小不一致,本地大小:" + localInfo.mFileSize + ", 远端大小:" + info.mFileSize);
					}
					else if (info.mMD5 != localInfo.mMD5)
					{
						log("文件:" + localInfo.mFileName + "与本地MD5不一致,本地:" + localInfo.mMD5 + ", 远端:" + info.mMD5);
					}
				}
				else
				{
					log("文件在远端不存在:" + localInfo.mFileName);
				}
			}
		}
	}
	// 检查两个文件列表是否一致
	public static bool checkDiff(Dictionary<string, GameFileInfo> list0, Dictionary<string, GameFileInfo> list1, bool checkMD5, bool showError = true)
	{
		if (list0.Count != list1.Count)
		{
			if (showError)
			{
				logError("file count not same, local count:" + list0.Count + ", remote count:" + list1.Count);
			}
			return false;
		}
		foreach (var item in list0)
		{
			GameFileInfo info0 = item.Value;
			if (!list1.TryGetValue(item.Key, out GameFileInfo info1) ||
				info0.mFileSize != info1.mFileSize ||
				(checkMD5 && info0.mMD5 != info1.mMD5))
			{
				if (showError)
				{
					if (info1.mFileName == null)
					{
						logError("remote file missing:" + item.Key);
					}
					else if (info0.mFileSize != info1.mFileSize)
					{
						logError("file size not same:" + item.Key);
					}
					else if (info0.mMD5 != info1.mMD5)
					{
						logError("file md5 not same:" + item.Key);
					}
				}
				return false;
			}
		}
		return true;
	}
	// AES 加密
	public static byte[] encryptAES(byte[] data, byte[] key, byte[] iv)
	{
		using Aes aesAlg = Aes.Create();
		aesAlg.Key = key;
		aesAlg.IV = iv;
		using MemoryStream msEncrypt = new();
		using CryptoStream csEncrypt = new(msEncrypt, aesAlg.CreateEncryptor(), CryptoStreamMode.Write);
		csEncrypt.Write(data, 0, data.Length);
		csEncrypt.FlushFinalBlock();
		return msEncrypt.ToArray();
	}
	// AES 解密
	public static byte[] decryptAES(byte[] data, byte[] key, byte[] iv)
	{
		if (key.isEmpty() || iv.isEmpty())
		{
			return data;
		}
		using Aes aesAlg = Aes.Create();
		aesAlg.Key = key;
		aesAlg.IV = iv;
		using MemoryStream msDecrypt = new(data);
		using CryptoStream csDecrypt = new(msDecrypt, aesAlg.CreateDecryptor(), CryptoStreamMode.Read);
		using MemoryStream msResult = new();
		csDecrypt.CopyTo(msResult);
		return msResult.ToArray();
	}
	// 筛选出需要删除的文件
	public static List<string> checkDeleteFile(Dictionary<string, GameFileInfo> standardInfoList, Dictionary<string, GameFileInfo> willModifyInfoList)
	{
		List<string> deleteList = new();
		checkDeleteFile(standardInfoList, willModifyInfoList, deleteList);
		return deleteList;
	}
	// 筛选出需要删除的文件
	public static void checkDeleteFile(Dictionary<string, GameFileInfo> standardInfoList, Dictionary<string, GameFileInfo> willModifyInfoList, List<string> deleteList)
	{
		// 遍历本地文件列表
		foreach (var item in willModifyInfoList)
		{
			// 如果已经不在远端文件列表中,则是已删除的文件
			// 在本地,但是与远端文件不一致,也需要删除,因为动态下载的文件不会在启动时下载,所以为了避免加载到旧的文件,需要删除本地的旧文件,虽然在资源版本系统中已经判断了是否一致了
			if (!standardInfoList.TryGetValue(item.Key, out GameFileInfo remoteInfo) || remoteInfo.mMD5 != item.Value.mMD5)
			{
				deleteList.Add(item.Key);
			}
		}
	}
	//------------------------------------------------------------------------------------------------------------------------------
	protected static IEnumerator generateMD5ListAsyncInternal(List<string> fileNameList, StringListCallback callback)
	{
		List<string> md5List = new();
		int count = fileNameList.Count;
		md5List.addCount(EMPTY, count);
		for (int i = 0; i < count; ++i)
		{
			int index = i;
			yield return openFileAsyncInternal(fileNameList[i], true, (byte[] bytes) =>
			{
				md5List[index] = generateFileMD5(bytes);
			});
		}
		try
		{
			callback?.Invoke(md5List);
		}
		catch (Exception e)
		{
			logException(e);
		}
	}
	protected static byte[] openFileIOS(string fileName)
	{
		using FileStream fs = new(fileName, FileMode.Open, FileAccess.Read);
		if (fs == null)
		{
			logError("文件加载失败! : " + fileName);
			return null;
		}
		int fileSize = (int)fs.Length;
		byte[] fileBuffer = new byte[fileSize];
		fs.Read(fileBuffer, 0, fileSize);
		return fileBuffer;
	}
	protected static List<string> generateMD5ListInternalIOS(List<string> fileNameList)
	{
		List<string> md5List = new();
		int count = fileNameList.Count;
		md5List.addCount(EMPTY, count);
		for (int i = 0; i < count; ++i)
		{
			md5List[i] = generateFileMD5(openFileIOS(fileNameList[i]));
		}
		return md5List;
	}
}