using System.Linq;

namespace Actions;

internal sealed record IndexedApp(string Name, string NormalizedName, string ShortcutPath);

/// <summary>Installed apps that search can offer. StartMenu fills it on Windows.</summary>
internal static class AppIndex
{
    static volatile IndexedApp[] apps = [];

    public static IndexedApp[] All => apps;

    public static void Set(IndexedApp[] installed) => apps = installed;

    internal static void SetForTest(params string[] names) =>
        apps = names.Select(name => new IndexedApp(name, name.ToLowerInvariant(), name + ".lnk")).ToArray();
}
