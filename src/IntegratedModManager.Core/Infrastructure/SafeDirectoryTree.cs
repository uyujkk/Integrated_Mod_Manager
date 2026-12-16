using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace IntegratedModManager.Core.Infrastructure;

public static class SafeDirectoryTree
{
    /// <summary>
    /// Lists every directory and file below <paramref name="rootPath"/>, sorted, and rejects
    /// the whole tree if the root or any entry is a junction or symbolic link. Inaccessible
    /// entries throw instead of being skipped, so a partial listing is never returned.
    /// </summary>
    public static (List<string> Directories, List<string> Files) Inspect(string rootPath)
    {
        string fullRoot = Path.GetFullPath(rootPath);
        if (!Directory.Exists(fullRoot))
        {
            throw new DirectoryNotFoundException($"Directory not found: {fullRoot}");
        }

        if ((File.GetAttributes(fullRoot) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidDataException("Directory junctions and symbolic links are not supported: " + fullRoot);
        }

        var directories = new List<string>();
        var files = new List<string>();
        var pending = new Stack<string>();
        pending.Push(fullRoot);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = false,
            ReturnSpecialDirectories = false,
            IgnoreInaccessible = false,
            AttributesToSkip = 0
        };

        while (pending.Count > 0)
        {
            string current = pending.Pop();
            foreach (FileSystemInfo entry in new DirectoryInfo(current).EnumerateFileSystemInfos("*", options))
            {
                FileAttributes attributes = entry.Attributes;
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    throw new InvalidDataException("Directory junctions and symbolic links are not supported: " + entry.FullName);
                }

                if ((attributes & FileAttributes.Directory) != 0)
                {
                    directories.Add(entry.FullName);
                    pending.Push(entry.FullName);
                }
                else
                {
                    files.Add(entry.FullName);
                }
            }
        }

        directories.Sort(StringComparer.OrdinalIgnoreCase);
        files.Sort(StringComparer.OrdinalIgnoreCase);
        return (directories, files);
    }

    /// <summary>
    /// Copies a link-free tree into <paramref name="targetPath"/>, overwriting files with the
    /// same relative path. Every destination is resolved inside the target directory.
    /// </summary>
    public static void Copy(string sourcePath, string targetPath)
    {
        (List<string> directories, List<string> files) = Inspect(sourcePath);
        Directory.CreateDirectory(targetPath);
        foreach (string directory in directories)
        {
            string destination = PathSafety.ResolveInsideDirectory(targetPath, Path.GetRelativePath(sourcePath, directory));
            Directory.CreateDirectory(destination);
        }

        foreach (string file in files)
        {
            string destination = PathSafety.ResolveInsideDirectory(targetPath, Path.GetRelativePath(sourcePath, file));
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file, destination, true);
        }
    }

    /// <summary>
    /// Deletes a directory tree without following links: a junction or symbolic link (the
    /// root or any nested one) is removed as a link, never by deleting what it points to.
    /// Read-only files are deleted too, unless they have other hard links: the attribute belongs to the file, not the
    /// name, so clearing it would change the copy kept elsewhere; such a file is refused with an
    /// <see cref="IOException"/> naming it. A read-only file that cannot be deleted keeps its attribute (PR #192
    /// re-check). A missing path is not an error.
    /// </summary>
    public static void Delete(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            Directory.Delete(path, false);
            return;
        }

        foreach (FileSystemInfo entry in new DirectoryInfo(path).EnumerateFileSystemInfos())
        {
            FileAttributes attributes = entry.Attributes;
            if ((attributes & FileAttributes.Directory) != 0)
            {
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    Directory.Delete(entry.FullName, false);
                }
                else
                {
                    Delete(entry.FullName);
                }
            }
            else
            {
                // File.Delete refuses a read-only file; copies of Mods and their backups keep that attribute. Read
                // from the file itself: a listing shows what the folder recorded, which for a hard link can be stale.
                attributes = File.GetAttributes(entry.FullName);
                if ((attributes & FileAttributes.ReadOnly) != 0)
                {
                    DeleteReadOnlyFile(entry.FullName, attributes);
                }
                else
                {
                    File.Delete(entry.FullName);
                }
            }
        }

        Directory.Delete(path, false);
    }

    private static void DeleteReadOnlyFile(string path, FileAttributes attributes)
    {
        if (HardLinkCount(path) > 1)
        {
            throw new IOException($"Not deleted: the read-only file has other hard links, and clearing its read-only attribute would change them too: {path}");
        }

        File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        try
        {
            File.Delete(path);
        }
        catch
        {
            try
            {
                if (File.Exists(path)) File.SetAttributes(path, attributes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The delete's own error says more.
            }
            throw;
        }
    }

    /// <summary>How many names the file has; 1 where it cannot be read (not NTFS, or not Windows).</summary>
    internal static uint HardLinkCount(string path)
    {
        if (!OperatingSystem.IsWindows()) return 1;
        using SafeFileHandle handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return GetFileInformationByHandle(handle, out ByHandleFileInformation information) ? information.NumberOfLinks : 1;
    }

    // BY_HANDLE_FILE_INFORMATION: its FILETIME fields are two DWORDs, so 4-byte packing keeps the layout.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public long CreationTime;
        public long LastAccessTime;
        public long LastWriteTime;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out ByHandleFileInformation information);
}
