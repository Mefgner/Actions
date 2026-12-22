using System;
using System.IO;

namespace Actions;

/// <summary>Finds the repository root during development.</summary>
internal static class AppPaths
{
    /// <summary>Repository root when running from a build folder, otherwise null.</summary>
    public static string? ProjectRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Actions.csproj")))
            dir = dir.Parent;
        return dir?.FullName;
    }
}
