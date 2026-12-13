using System.IO;
using System.Runtime.InteropServices;

namespace StartMenuCategoryEditor.Services;

public sealed record InstalledShellApp(string DisplayName, string AppId, string SuggestedPrefix);

public static class AppNameResolver
{
    /// <summary>
    /// Queries shell:AppsFolder via Shell.Application COM to discover installed Start Menu apps
    /// and map their AUMID / executable paths to human-readable display names.
    /// </summary>
    public static Dictionary<string, InstalledShellApp> LoadInstalledApps()
    {
        var result = new Dictionary<string, InstalledShellApp>(StringComparer.OrdinalIgnoreCase);

        object? shellObj = null;
        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType == null) return result;

            shellObj = Activator.CreateInstance(shellType);
            if (shellObj == null) return result;

            dynamic shell = shellObj;
            dynamic? folder = shell.NameSpace("shell:AppsFolder");
            if (folder == null) return result;

            foreach (dynamic item in folder.Items())
            {
                try
                {
                    string name = item.Name ?? "";
                    string path = item.Path ?? "";
                    if (string.IsNullOrWhiteSpace(path)) continue;

                    string prefix = IsPackagedAppId(path) ? "P~" : "W~";
                    if (!result.ContainsKey(path))
                    {
                        result[path] = new InstalledShellApp(
                            string.IsNullOrWhiteSpace(name) ? FallbackNameFromAppId(path) : name,
                            path,
                            prefix);
                    }
                }
                catch
                {
                    // Skip any inaccessible shell item
                }
            }
        }
        catch
        {
            // Fallback gracefully if Shell.Application is unavailable
        }
        finally
        {
            if (shellObj != null && Marshal.IsComObject(shellObj))
            {
                Marshal.ReleaseComObject(shellObj);
            }
        }

        return result;
    }

    private static bool IsPackagedAppId(string appId)
    {
        // Packaged (MSIX / Store / UWP) AUMIDs contain '!' and an underscore-delimited publisher hash
        int bang = appId.IndexOf('!');
        if (bang <= 0) return false;
        string pfn = appId[..bang];
        return pfn.Contains('_');
    }

    public static string FallbackNameFromAppId(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return "(Unknown App)";

        // Strip known folder GUID prefix like {1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\
        string clean = appId;
        if (clean.StartsWith('{'))
        {
            int close = clean.IndexOf('}');
            if (close > 0 && close + 1 < clean.Length)
            {
                clean = clean[(close + 1)..].TrimStart('\\');
            }
        }

        // If it looks like a file path, take the filename without extension
        if (clean.Contains('\\'))
        {
            string file = Path.GetFileNameWithoutExtension(clean);
            if (!string.IsNullOrWhiteSpace(file))
                return file;
        }

        // If it's a packaged AUMID like Publisher.AppName_hash!App
        int bangIdx = clean.IndexOf('!');
        if (bangIdx > 0)
        {
            string pkg = clean[..bangIdx];
            int underscoreIdx = pkg.LastIndexOf('_');
            if (underscoreIdx > 0)
                pkg = pkg[..underscoreIdx];

            // Prefer the last dot-segment if readable
            string[] parts = pkg.Split('.', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
                return $"{parts[^1]} ({parts[0]})";
            return pkg;
        }

        return clean;
    }
}
