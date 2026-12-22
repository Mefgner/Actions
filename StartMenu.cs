using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Actions;

/// <summary>Scans Start Menu shortcuts into AppIndex.</summary>
internal static class StartMenu
{
    static readonly string[] ExcludedTerms = ["uninstall", "readme", "help", "manual", "license", "documentation", "website"];

    public static void RefreshAsync() => _ = Task.Run(Refresh);

    public static void Refresh()
    {
        try
        {
            string[] roots =
            [
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Programs"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs")
            ];

            var excluded = ExcludedTerms.Concat(Localization.Overlays.SelectMany(p => p.Search?.HiddenApps ?? []))
                .Where(t => !string.IsNullOrWhiteSpace(t)).ToArray();
            var seen = new Dictionary<string, IndexedApp>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in roots)
            {
                if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
                foreach (var file in EnumerateShortcuts(root))
                {
                    var name = Path.GetFileNameWithoutExtension(file).Trim();
                    if (name.Length < 2) continue;
                    var lower = name.ToLowerInvariant();
                    if (excluded.Any(t => lower.Contains(t, StringComparison.Ordinal))) continue;
                    // Avoid duplicating Actions itself or Windows built-in entries already in ActionCatalog.
                    if (lower is "actions" or "notepad" or "calculator" or "блокнот" or "калькулятор") continue;
                    seen.TryAdd(name, new IndexedApp(name, lower.Replace('ё', 'е'), file));
                }
            }

            AppIndex.Set(seen.Values.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToArray());
        }
        catch { }
    }

    static IEnumerable<string> EnumerateShortcuts(string root)
    {
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            string[] files;
            try { files = Directory.GetFiles(dir, "*.lnk"); }
            catch { continue; }
            foreach (var f in files) yield return f;

            string[] subdirs;
            try { subdirs = Directory.GetDirectories(dir); }
            catch { continue; }
            foreach (var sub in subdirs) stack.Push(sub);
        }
    }
}
