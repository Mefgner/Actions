using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Actions;

internal sealed record FileTile(string FilePath, ImageSource? Thumbnail = null, long LastWriteUtcSeconds = 0, ImageSource? Icon = null)
{
    public string Name => Path.GetFileName(FilePath);
    public string Stem => Path.GetFileNameWithoutExtension(Name);
    public string Suffix => Path.GetExtension(Name);
    public string Extension => Suffix.TrimStart('.').ToUpperInvariant();
    public bool IsAudio => Extension is "MP3" or "WAV" or "M4A" or "FLAC";
    public string Meta
    {
        get
        {
            string? folder = Path.GetFileName(Path.GetDirectoryName(FilePath));
            if (string.IsNullOrWhiteSpace(folder) || folder.StartsWith('.')) folder = null;
            string? stamp = null;
            if (LastWriteUtcSeconds is > 0 and <= 253402300799)
            {
                var local = DateTimeOffset.FromUnixTimeSeconds(LastWriteUtcSeconds).LocalDateTime;
                stamp = local.ToString(local.Date == DateTime.Today ? "HH:mm" : "dd.MM");
            }
            if (stamp != null && folder != null) return $"{stamp} · {folder}";
            if (stamp != null) return string.IsNullOrEmpty(Extension) ? stamp : $"{stamp} · {Extension}";
            if (folder != null) return folder;
            return Extension;
        }
    }
    public string Paper => Extension switch
    {
        "PDF" => "#F96435",
        "XLS" or "XLSX" or "CSV" => "#209575",
        "DOC" or "DOCX" or "TXT" or "MD" => "#456DC2",
        "MP3" or "WAV" or "M4A" or "FLAC" => "#152736",
        "ZIP" or "7Z" or "RAR" => "#BB842B",
        _ => "#546478"
    };
}

internal sealed record FileShelf(FileTile[] Entries, bool Downloads);

internal static class RecentFiles
{
    // Only offer ordinary documents and media. Never shell-launch a recent shortcut itself.
    static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".csv", ".pptx", ".ppt", ".odt", ".ods",
        ".txt", ".rtf", ".md", ".json", ".png", ".jpg", ".jpeg", ".gif", ".webp", ".svg", ".avif",
        ".bmp", ".tif", ".tiff", ".heic", ".mp3", ".wav", ".m4a", ".flac", ".mp4", ".mov",
        ".webm", ".mkv", ".zip", ".7z", ".rar"
    };

    /// <summary>File types as people say them, such as PDF.</summary>
    internal static IEnumerable<string> FileTypes => Extensions.Select(e => e[1..].ToUpperInvariant());

    static readonly HashSet<string> VisualMediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".avif", ".bmp", ".tif", ".tiff", ".heic",
        ".mp4", ".mov", ".webm", ".mkv"
    };

    static readonly ConcurrentDictionary<string, ImageSource?> IconCache = new(StringComparer.OrdinalIgnoreCase);

    internal static bool Supported(string path) => Path.IsPathFullyQualified(path)
        && Path.GetPathRoot(path)?.Length == 3 && Extensions.Contains(Path.GetExtension(path));

    public static bool Available(string path)
    {
        if (!Supported(path)) return false;
        try
        {
            if (new DriveInfo(Path.GetPathRoot(path)!).DriveType != DriveType.Fixed) return false;
            var flags = File.GetAttributes(path);
            const FileAttributes skip = FileAttributes.Directory | FileAttributes.Offline | FileAttributes.Hidden
                | FileAttributes.System | FileAttributes.ReparsePoint;
            return (flags & skip) == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    public static FileShelf Load(CancellationToken token)
    {
        var paths = new List<string>(5);
        var recent = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
        Collect(recent, true);
        bool downloads = paths.Count == 0;
        if (downloads)
        {
            try { Collect(WindowsActions.DownloadsPath(), false); }
            catch (Exception ex) when (ex is IOException or COMException or UnauthorizedAccessException) { }
        }
        return new(paths.Select(path =>
        {
            token.ThrowIfCancellationRequested();
            return CreateTile(path);
        }).ToArray(), downloads);

        void Collect(string directory, bool shortcuts)
        {
            if (string.IsNullOrEmpty(directory) || Path.GetPathRoot(directory)?.Length != 3) return;
            try
            {
                if (new DriveInfo(Path.GetPathRoot(directory)!).DriveType != DriveType.Fixed) return;
                var entries = new DirectoryInfo(directory).EnumerateFiles(shortcuts ? "*.lnk" : "*")
                    .Where(f => { token.ThrowIfCancellationRequested(); return shortcuts || Supported(f.FullName); })
                    .OrderByDescending(f => f.LastWriteTimeUtc).Take(80);
                foreach (var entry in entries)
                {
                    token.ThrowIfCancellationRequested();
                    string path = shortcuts ? LinkTarget(entry.FullName) : entry.FullName;
                    if (paths.Contains(path, StringComparer.OrdinalIgnoreCase) || !Available(path)) continue;
                    paths.Add(path);
                    if (paths.Count == 5) break;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException) { }
        }
    }

    static string LinkTarget(string name)
    {
        var shell = new ShellLink();
        try
        {
            ((IPersistFile)shell).Load(name, 0);
            var buffer = new StringBuilder(1024);
            ((IShellLinkW)shell).GetPath(buffer, buffer.Capacity, 0, 4); // SLGP_RAWPATH, no Resolve or UI
            return buffer.ToString();
        }
        catch (Exception ex) when (ex is IOException or COMException or UnauthorizedAccessException) { return ""; }
        finally { Marshal.ReleaseComObject(shell); }
    }

    internal static FileTile CreateTile(string path)
    {
        long written = 0;
        bool exists = File.Exists(path);
        if (exists)
        {
            try { written = new DateTimeOffset(File.GetLastWriteTimeUtc(path)).ToUnixTimeSeconds(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        }
        ImageSource? thumb = exists && VisualMediaExtensions.Contains(Path.GetExtension(path))
            ? TryThumbnail(path)
            : null;
        ImageSource? icon = thumb == null ? TryShellIcon(path, useAttributesFallback: true) : null;
        return new FileTile(path, thumb, written, icon);
    }

    internal static ImageSource? TryShellIcon(string path, bool useAttributesFallback = false)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        bool exists = File.Exists(path) || Directory.Exists(path);
        if (!exists && !useAttributesFallback) return null;

        string key = exists ? path : "ext:" + Path.GetExtension(path);
        if (!exists && key == "ext:") return null;

        return IconCache.GetOrAdd(key, _ => ExtractShellIcon(path, exists));
    }

    static ImageSource? ExtractShellIcon(string path, bool exists)
    {
        const uint ShgfiIcon = 0x000000100;
        const uint ShgfiLargeIcon = 0x000000000;
        const uint ShgfiUseFileAttributes = 0x000000010;
        const uint FileAttributeNormal = 0x00000080;

        var info = new ShFileInfo();
        uint flags = ShgfiIcon | ShgfiLargeIcon | (exists ? 0u : ShgfiUseFileAttributes);
        nint res = SHGetFileInfo(path, exists ? 0u : FileAttributeNormal, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), flags);
        if (res == 0 || info.hIcon == 0) return null;
        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or NotSupportedException) { return null; }
        finally { DestroyIcon(info.hIcon); }
    }

    internal static ImageSource? TryThumbnail(string path)
    {
        nint bitmap = 0;
        IImageFactory? factory = null;
        try
        {
            Guid iid = typeof(IImageFactory).GUID;
            if (SHCreateItemFromParsingName(path, 0, ref iid, out factory) < 0 || factory == null) return null;
            // Request actual previews only. Use a Graphite file cover if Windows has none.
            if (factory.GetImage(new NativeSize { Width = 216, Height = 216 }, 8, out bitmap) < 0 || bitmap == 0)
                return null;
            var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is COMException or IOException or ArgumentException or NotSupportedException) { return null; }
        finally
        {
            if (bitmap != 0) DeleteObject(bitmap);
            if (factory != null) Marshal.ReleaseComObject(factory);
        }
    }

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }
    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int maxPath, nint data, uint flags);
    }

    [StructLayout(LayoutKind.Sequential)] struct NativeSize { public int Width, Height; }

    [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IImageFactory
    {
        [PreserveSig] int GetImage(NativeSize size, uint flags, out nint bitmap);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern int SHCreateItemFromParsingName(string path, nint context, ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IImageFactory? factory);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(nint handle);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct ShFileInfo
    {
        public nint hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern nint SHGetFileInfo(string pszPath, uint dwFileAttributes, ref ShFileInfo psfi, uint cbFileInfo, uint uFlags);
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool DestroyIcon(nint hIcon);
}
