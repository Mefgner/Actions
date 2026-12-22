using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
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
    public string Meta => IndexedFile.Describe(FilePath, LastWriteUtcSeconds);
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

/// <summary>Fills FileIndex with recent and personal files and loads their thumbnails in the background.</summary>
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

    static readonly HashSet<string> VisualMediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".gif", ".webp", ".avif", ".bmp", ".tif", ".tiff", ".heic",
        ".mp4", ".mov", ".webm", ".mkv"
    };

    static readonly ConcurrentDictionary<string, ImageSource> IconCache = new(StringComparer.OrdinalIgnoreCase);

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

    const int MaxIndexed = 4000;
    static readonly ConcurrentDictionary<(string Link, DateTime Written), string> LinkTargets = [];

    /// <summary>
    /// Lists recent documents, then files in Downloads, on the desktop and in Documents, newest first.
    /// Reads names and dates only.
    /// </summary>
    public static IndexedFile[] Scan(CancellationToken token)
    {
        var found = new Dictionary<string, IndexedFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var link in Files(Environment.GetFolderPath(Environment.SpecialFolder.Recent), 0, "*.lnk", token)
            .OrderByDescending(f => f.LastWriteTimeUtc).Take(300))
        {
            token.ThrowIfCancellationRequested();
            var path = LinkTargets.GetOrAdd((link.FullName, link.LastWriteTimeUtc), key => LinkTarget(key.Link));
            if (Available(path)) found.TryAdd(path, new IndexedFile(path, Seconds(link.LastWriteTimeUtc), Used: true));
        }

        string downloads = "";
        try { downloads = WindowsActions.DownloadsPath(); }
        catch (Exception ex) when (ex is IOException or COMException or UnauthorizedAccessException) { }
        foreach (var (folder, depth) in new[]
        {
            (downloads, 1),
            (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), 1),
            (Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), 3)
        })
            foreach (var file in Files(folder, depth, "*", token))
            {
                if (found.Count >= MaxIndexed) break;
                // A copied or downloaded file keeps its old change date but is new here.
                if (Supported(file.FullName))
                    found.TryAdd(file.FullName, new IndexedFile(file.FullName,
                        Seconds(file.LastWriteTimeUtc > file.CreationTimeUtc ? file.LastWriteTimeUtc : file.CreationTimeUtc)));
            }
        return found.Values.OrderByDescending(file => file.Seconds).ToArray();
    }

    static long Seconds(DateTime utc) => new DateTimeOffset(utc).ToUnixTimeSeconds();

    static IEnumerable<FileInfo> Files(string folder, int depth, string pattern, CancellationToken token)
    {
        if (string.IsNullOrEmpty(folder) || Path.GetPathRoot(folder)?.Length != 3) yield break;
        IEnumerator<FileInfo> files;
        try
        {
            if (new DriveInfo(Path.GetPathRoot(folder)!).DriveType != DriveType.Fixed || !Directory.Exists(folder)) yield break;
            files = new DirectoryInfo(folder).EnumerateFiles(pattern, new EnumerationOptions
            {
                IgnoreInaccessible = true, RecurseSubdirectories = depth > 0, MaxRecursionDepth = depth,
                // Offline and reparse points are cloud files. Listing them could start a download.
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.Offline | FileAttributes.ReparsePoint
            }).GetEnumerator();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { yield break; }
        using (files)
            while (true)
            {
                token.ThrowIfCancellationRequested();
                try { if (!files.MoveNext()) yield break; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { yield break; }
                yield return files.Current;
            }
    }

    static readonly ConcurrentDictionary<string, Task<FileTile>> Tiles = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The artwork if it is loaded, otherwise the icon of the file's type for the meantime.</summary>
    internal static FileTile Tile(string path) =>
        Tiles.TryGetValue(path, out var tile) && tile.IsCompletedSuccessfully ? tile.Result : new FileTile(path, Icon: TryTypeIcon(path));

    /// <summary>Loads the thumbnail or icon away from the UI thread.</summary>
    internal static Task<FileTile> LoadTile(string path) => Tiles.GetOrAdd(path, key =>
    {
        var done = new TaskCompletionSource<FileTile>(TaskCreationOptions.RunContinuationsAsynchronously);
        ArtRequests.Value.Add(() =>
        {
            try { done.SetResult(CreateTile(key)); }
            catch (Exception ex) { done.SetException(ex); }
        });
        return done.Task;
    });

    static Thread? artThread;

    // Windows drops icons when several threads ask for them at once, so one thread with its own COM apartment does it all.
    static readonly Lazy<BlockingCollection<Action>> ArtRequests = new(() =>
    {
        var requests = new BlockingCollection<Action>();
        var worker = new Thread(() => { foreach (var request in requests.GetConsumingEnumerable()) request(); })
        {
            IsBackground = true, Name = "File artwork"
        };
        worker.SetApartmentState(ApartmentState.STA);
        artThread = worker;
        worker.Start();
        return requests;
    });

    /// <summary>Thumbnails change with the file, so each opening of the palette starts afresh.</summary>
    internal static void ForgetTiles() => Tiles.Clear();

    static ImageSource? TryTypeIcon(string path)
    {
        string type = Path.GetExtension(path);
        return type == "" ? null : Cached("ext:" + type, "file" + type, false);
    }

    // A failure is not remembered. The next request may succeed. The window asks here too, so it never waits long.
    static ImageSource? Cached(string key, string path, bool exists)
    {
        if (IconCache.TryGetValue(key, out var known)) return known;
        bool worker = Thread.CurrentThread == artThread;
        if (!Monitor.TryEnter(IconCache, worker ? Timeout.Infinite : exists ? 100 : 0)) return null;
        try
        {
            var icon = ExtractShellIcon(path, exists);
            if (icon != null) IconCache[key] = icon;
            return icon;
        }
        finally { Monitor.Exit(IconCache); }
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
        ImageSource? icon = thumb == null ? TryShellIcon(path, useAttributesFallback: true) ?? TryTypeIcon(path) : null;
        return new FileTile(path, thumb, written, icon);
    }

    internal static ImageSource? TryShellIcon(string path, bool useAttributesFallback = false)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        bool exists = File.Exists(path) || Directory.Exists(path);
        if (!exists && !useAttributesFallback) return null;

        string key = exists ? path : "ext:" + Path.GetExtension(path);
        if (!exists && key == "ext:") return null;

        return Cached(key, path, exists);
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
