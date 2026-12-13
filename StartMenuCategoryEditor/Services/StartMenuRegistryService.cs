using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using StartMenuCategoryEditor.Models;

namespace StartMenuCategoryEditor.Services;

public sealed record CategoryBackupEntry(string RegistryRelativePath, int CategoryId, string DisplayName);

public sealed record CategoryBackupFile(
    DateTime ExportedAtUtc,
    string MachineName,
    List<CategoryBackupEntry> Entries);

public sealed class StartMenuRegistryService
{
    public const string TilePropertiesSubKey = @"Software\Microsoft\Windows\CurrentVersion\Start\TileProperties";

    public List<StartMenuAppItem> LoadApps()
    {
        var installed = AppNameResolver.LoadInstalledApps();
        var itemsByRelPath = new Dictionary<string, StartMenuAppItem>(StringComparer.OrdinalIgnoreCase);
        var matchedAppIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        using var root = Registry.CurrentUser.OpenSubKey(TilePropertiesSubKey, writable: false);
        if (root != null)
        {
            CollectRegistryItems(root, "", installed, itemsByRelPath, matchedAppIds);
        }

        // Also include installed Start Menu apps that don't yet have a TileProperties entry
        foreach (var kvp in installed)
        {
            if (matchedAppIds.Contains(kvp.Key))
                continue;

            var app = kvp.Value;
            string relPath = app.SuggestedPrefix + app.AppId;
            if (itemsByRelPath.ContainsKey(relPath))
                continue;

            itemsByRelPath[relPath] = new StartMenuAppItem
            {
                RegistryRelativePath = relPath,
                Prefix = app.SuggestedPrefix,
                AppId = app.AppId,
                DisplayName = app.DisplayName,
                IsInstalled = true,
                HasRegistryEntry = false,
                OriginalCategoryId = 0,
                CategoryId = 0
            };
        }

        return itemsByRelPath.Values
            .OrderBy(a => a.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static void CollectRegistryItems(
        RegistryKey key,
        string relativePath,
        Dictionary<string, InstalledShellApp> installed,
        Dictionary<string, StartMenuAppItem> results,
        HashSet<string> matchedAppIds)
    {
        object? catVal = key.GetValue("Category");
        if (catVal != null && !string.IsNullOrEmpty(relativePath))
        {
            int categoryId = Convert.ToInt32(catVal);
            string prefix = "W~";
            string appId = relativePath;

            if (relativePath.StartsWith("P~", StringComparison.OrdinalIgnoreCase) ||
                relativePath.StartsWith("W~", StringComparison.OrdinalIgnoreCase))
            {
                prefix = relativePath[..2];
                appId = relativePath[2..];
            }

            bool isInstalled = installed.TryGetValue(appId, out var shellApp);
            if (isInstalled)
            {
                matchedAppIds.Add(appId);
            }

            string displayName = shellApp?.DisplayName ?? AppNameResolver.FallbackNameFromAppId(appId);

            results[relativePath] = new StartMenuAppItem
            {
                RegistryRelativePath = relativePath,
                Prefix = prefix,
                AppId = appId,
                DisplayName = displayName,
                IsInstalled = isInstalled,
                HasRegistryEntry = true,
                OriginalCategoryId = categoryId,
                CategoryId = categoryId
            };
        }

        foreach (string subName in key.GetSubKeyNames())
        {
            using var subKey = key.OpenSubKey(subName, writable: false);
            if (subKey == null) continue;

            string childPath = string.IsNullOrEmpty(relativePath)
                ? subName
                : $"{relativePath}\\{subName}";

            CollectRegistryItems(subKey, childPath, installed, results, matchedAppIds);
        }
    }

    public int SaveChanges(IEnumerable<StartMenuAppItem> items)
    {
        var modified = items.Where(i => i.IsModified).ToList();
        if (modified.Count == 0) return 0;

        using var root = Registry.CurrentUser.CreateSubKey(TilePropertiesSubKey, writable: true)
            ?? throw new InvalidOperationException($"Unable to open or create HKCU\\{TilePropertiesSubKey}.");

        int saved = 0;
        foreach (var item in modified)
        {
            using var appKey = root.CreateSubKey(item.RegistryRelativePath, writable: true)
                ?? throw new InvalidOperationException($"Unable to create subkey {item.RegistryRelativePath}.");

            appKey.SetValue("Category", item.CategoryId, RegistryValueKind.DWord);
            item.CommitChanges();
            saved++;
        }

        return saved;
    }

    public void ExportBackup(string filePath, IEnumerable<StartMenuAppItem> items)
    {
        var entries = items
            .Where(i => i.HasRegistryEntry || i.IsModified)
            .OrderBy(i => i.RegistryRelativePath, StringComparer.OrdinalIgnoreCase)
            .Select(i => new CategoryBackupEntry(i.RegistryRelativePath, i.CategoryId, i.DisplayName))
            .ToList();

        var backup = new CategoryBackupFile(DateTime.UtcNow, Environment.MachineName, entries);
        var json = JsonSerializer.Serialize(backup, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(filePath, json);
    }

    public int ApplyBackup(string filePath, IList<StartMenuAppItem> currentItems)
    {
        var json = File.ReadAllText(filePath);
        var backup = JsonSerializer.Deserialize<CategoryBackupFile>(json)
            ?? throw new InvalidDataException("Invalid backup file format.");

        var byRelPath = currentItems.ToDictionary(i => i.RegistryRelativePath, StringComparer.OrdinalIgnoreCase);
        int updated = 0;

        foreach (var entry in backup.Entries)
        {
            if (byRelPath.TryGetValue(entry.RegistryRelativePath, out var existing))
            {
                if (existing.CategoryId != entry.CategoryId)
                {
                    existing.CategoryId = entry.CategoryId;
                    updated++;
                }
            }
        }

        return updated;
    }

    public bool RestartStartMenuHost()
    {
        var procs = Process.GetProcessesByName("StartMenuExperienceHost");
        bool killedAny = false;
        foreach (var proc in procs)
        {
            try
            {
                proc.Kill(entireProcessTree: true);
                killedAny = true;
            }
            catch
            {
                // Ignore if already exited
            }
            finally
            {
                proc.Dispose();
            }
        }
        return killedAny;
    }
}
