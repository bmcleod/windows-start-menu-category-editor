using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;
using StartMenuCategoryEditor.Models;

namespace StartMenuCategoryEditor.Services;

public sealed record ResolvedAppLocation(string? FilePath, string? FolderPath);

public sealed class AppActionService
{
    private const string PackagesSubKey = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

    private static readonly (RegistryKey Hive, string Path)[] UninstallRoots =
    {
        (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
        (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
        (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall")
    };

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath(ref Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

    public void LaunchApp(StartMenuAppItem item)
    {
        // shell:AppsFolder\<AppId> works reliably for both Store/UWP AUMIDs and Desktop Start Menu entries
        if (item.IsInstalled)
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"shell:AppsFolder\\{item.AppId}",
                UseShellExecute = true
            });
            return;
        }

        var loc = ResolveLocation(item);
        if (!string.IsNullOrEmpty(loc.FilePath) && File.Exists(loc.FilePath))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = loc.FilePath,
                UseShellExecute = true
            });
            return;
        }

        throw new InvalidOperationException($"Could not launch '{item.DisplayName}'. The app may no longer be installed.");
    }

    public ResolvedAppLocation ResolveLocation(StartMenuAppItem item)
    {
        string appId = item.AppId;

        // 1. Direct file/folder path (e.g., C:\Users\...\app.exe)
        if (Path.IsPathRooted(appId))
        {
            if (File.Exists(appId))
                return new ResolvedAppLocation(appId, Path.GetDirectoryName(appId));
            if (Directory.Exists(appId))
                return new ResolvedAppLocation(null, appId);
        }

        // 2. Known Folder GUID prefix (e.g., {6D809377-6AF0-444B-8957-A3773F02200E}\Audacity\Audacity.exe)
        if (appId.StartsWith('{'))
        {
            int close = appId.IndexOf('}');
            if (close > 1 && Guid.TryParse(appId[1..close], out Guid folderGuid))
            {
                string? baseDir = GetKnownFolderPath(folderGuid);
                if (!string.IsNullOrEmpty(baseDir))
                {
                    string rel = appId[(close + 1)..].TrimStart('\\');
                    string full = Path.Combine(baseDir, rel);
                    if (File.Exists(full))
                        return new ResolvedAppLocation(full, Path.GetDirectoryName(full));
                    if (Directory.Exists(full))
                        return new ResolvedAppLocation(null, full);
                    string? parent = Path.GetDirectoryName(full);
                    if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                        return new ResolvedAppLocation(null, parent);
                }
            }
        }

        // 3. Store / UWP package root folder from AppModel Repository
        if (item.Prefix.Equals("P~", StringComparison.OrdinalIgnoreCase))
        {
            string? pkgRoot = FindUwpPackageRoot(appId);
            if (!string.IsNullOrEmpty(pkgRoot) && Directory.Exists(pkgRoot))
                return new ResolvedAppLocation(null, pkgRoot);
        }

        // 4. Desktop app fallback: search Uninstall registry keys for InstallLocation or DisplayIcon
        var uninstallInfo = FindUninstallEntry(item.DisplayName);
        if (uninstallInfo != null)
        {
            if (!string.IsNullOrEmpty(uninstallInfo.ExecutablePath) && File.Exists(uninstallInfo.ExecutablePath))
                return new ResolvedAppLocation(uninstallInfo.ExecutablePath, Path.GetDirectoryName(uninstallInfo.ExecutablePath));
            if (!string.IsNullOrEmpty(uninstallInfo.InstallLocation) && Directory.Exists(uninstallInfo.InstallLocation))
                return new ResolvedAppLocation(null, uninstallInfo.InstallLocation);
        }

        return new ResolvedAppLocation(null, null);
    }

    public bool OpenContainingFolder(StartMenuAppItem item)
    {
        var loc = ResolveLocation(item);
        if (!string.IsNullOrEmpty(loc.FilePath) && File.Exists(loc.FilePath))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{loc.FilePath}\"",
                UseShellExecute = true
            });
            return true;
        }

        if (!string.IsNullOrEmpty(loc.FolderPath) && Directory.Exists(loc.FolderPath))
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{loc.FolderPath}\"",
                UseShellExecute = true
            });
            return true;
        }

        return false;
    }

    public string GetBestCopyablePath(StartMenuAppItem item)
    {
        var loc = ResolveLocation(item);
        return loc.FilePath ?? loc.FolderPath ?? item.AppId;
    }

    public void SearchWeb(StartMenuAppItem item)
    {
        string query = Uri.EscapeDataString($"{item.DisplayName} Windows app");
        Process.Start(new ProcessStartInfo
        {
            FileName = $"https://www.google.com/search?q={query}",
            UseShellExecute = true
        });
    }

    public string UninstallApp(StartMenuAppItem item)
    {
        if (item.Prefix.Equals("P~", StringComparison.OrdinalIgnoreCase))
        {
            string? pkgFullName = FindUwpPackageFullName(item.AppId);
            if (!string.IsNullOrEmpty(pkgFullName))
            {
                var confirm = MessageBox.Show(
                    $"Uninstall Store app '{item.DisplayName}'?\n\n" +
                    $"Package: {pkgFullName}\n\n" +
                    "• Click Yes to uninstall directly.\n" +
                    "• Click No to open Windows Settings → Installed Apps instead.\n" +
                    "• Click Cancel to do nothing.",
                    "Uninstall App",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Warning);

                if (confirm == MessageBoxResult.Cancel)
                    return "Uninstall cancelled.";

                if (confirm == MessageBoxResult.Yes)
                {
                    string escaped = pkgFullName.Replace("'", "''");
                    var psi = new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        Arguments = $"-NoProfile -ExecutionPolicy Bypass -Command \"Remove-AppxPackage -Package '{escaped}'\"",
                        UseShellExecute = false,
                        CreateNoWindow = true,
                        RedirectStandardError = true
                    };
                    using var proc = Process.Start(psi);
                    if (proc != null)
                    {
                        string err = proc.StandardError.ReadToEnd();
                        proc.WaitForExit(30000);
                        if (proc.ExitCode == 0)
                            return $"Uninstalled '{item.DisplayName}'. Click Reload to refresh the list.";
                        throw new InvalidOperationException(string.IsNullOrWhiteSpace(err)
                            ? "Windows prevented uninstalling this package (it may be a built-in system app)."
                            : err.Trim());
                    }
                }
                else
                {
                    OpenInstalledAppsSettings();
                    return $"Opened Windows Settings → Installed Apps for '{item.DisplayName}'.";
                }
            }

            OpenInstalledAppsSettings();
            return $"Opened Windows Settings → Installed Apps for '{item.DisplayName}'.";
        }
        else
        {
            var entry = FindUninstallEntry(item.DisplayName);
            if (entry != null && !string.IsNullOrWhiteSpace(entry.UninstallString))
            {
                var confirm = MessageBox.Show(
                    $"Launch the uninstaller for '{item.DisplayName}'?\n\n" +
                    $"Command: {entry.UninstallString}\n\n" +
                    "• Click Yes to run the uninstaller.\n" +
                    "• Click No to open Windows Settings → Installed Apps instead.\n" +
                    "• Click Cancel to do nothing.",
                    "Uninstall App",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question);

                if (confirm == MessageBoxResult.Cancel)
                    return "Uninstall cancelled.";

                if (confirm == MessageBoxResult.Yes)
                {
                    LaunchCommandLine(entry.UninstallString);
                    return $"Launched uninstaller for '{item.DisplayName}'.";
                }

                OpenInstalledAppsSettings();
                return $"Opened Windows Settings → Installed Apps for '{item.DisplayName}'.";
            }

            OpenInstalledAppsSettings();
            return $"No direct uninstaller found for '{item.DisplayName}' — opened Windows Settings → Installed Apps.";
        }
    }

    private static void OpenInstalledAppsSettings()
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "ms-settings:appsfeatures",
            UseShellExecute = true
        });
    }

    private static void LaunchCommandLine(string commandLine)
    {
        string trimmed = commandLine.Trim();
        string fileName;
        string args = "";

        if (trimmed.StartsWith('"'))
        {
            int endQuote = trimmed.IndexOf('"', 1);
            if (endQuote > 1)
            {
                fileName = trimmed[1..endQuote];
                args = trimmed[(endQuote + 1)..].Trim();
            }
            else
            {
                fileName = trimmed.Trim('"');
            }
        }
        else
        {
            int space = trimmed.IndexOf(' ');
            if (space > 0 && File.Exists(trimmed[..space]))
            {
                fileName = trimmed[..space];
                args = trimmed[(space + 1)..].Trim();
            }
            else if (trimmed.StartsWith("MsiExec", StringComparison.OrdinalIgnoreCase))
            {
                int sp = trimmed.IndexOf(' ');
                fileName = sp > 0 ? trimmed[..sp] : trimmed;
                args = sp > 0 ? trimmed[(sp + 1)..].Trim() : "";
            }
            else
            {
                fileName = trimmed;
            }
        }

        Process.Start(new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = args,
            UseShellExecute = true
        });
    }

    private static string? GetKnownFolderPath(Guid rfid)
    {
        IntPtr pPath = IntPtr.Zero;
        try
        {
            if (SHGetKnownFolderPath(ref rfid, 0, IntPtr.Zero, out pPath) == 0 && pPath != IntPtr.Zero)
            {
                return Marshal.PtrToStringUni(pPath);
            }
        }
        finally
        {
            if (pPath != IntPtr.Zero)
                Marshal.FreeCoTaskMem(pPath);
        }
        return null;
    }

    private static (string NamePrefix, string PublisherId)? ParsePackageFamilyName(string appId)
    {
        int bang = appId.IndexOf('!');
        string pfn = bang > 0 ? appId[..bang] : appId;
        int lastUnderscore = pfn.LastIndexOf('_');
        if (lastUnderscore <= 0 || lastUnderscore >= pfn.Length - 1)
            return null;

        return (pfn[..lastUnderscore] + "_", "_" + pfn[(lastUnderscore + 1)..]);
    }

    private static string? FindUwpPackageFullName(string appId)
    {
        var parsed = ParsePackageFamilyName(appId);
        if (parsed == null) return null;

        using var root = Registry.CurrentUser.OpenSubKey(PackagesSubKey, writable: false);
        if (root == null) return null;

        foreach (string subName in root.GetSubKeyNames())
        {
            if (subName.StartsWith(parsed.Value.NamePrefix, StringComparison.OrdinalIgnoreCase) &&
                subName.EndsWith(parsed.Value.PublisherId, StringComparison.OrdinalIgnoreCase))
            {
                return subName;
            }
        }
        return null;
    }

    private static string? FindUwpPackageRoot(string appId)
    {
        string? fullName = FindUwpPackageFullName(appId);
        if (string.IsNullOrEmpty(fullName)) return null;

        using var pkgKey = Registry.CurrentUser.OpenSubKey($@"{PackagesSubKey}\{fullName}", writable: false);
        return pkgKey?.GetValue("PackageRootFolder") as string;
    }

    private sealed record UninstallEntry(string DisplayName, string? UninstallString, string? InstallLocation, string? ExecutablePath);

    private static UninstallEntry? FindUninstallEntry(string displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName)) return null;

        UninstallEntry? partialMatch = null;
        foreach (var (hive, path) in UninstallRoots)
        {
            using var root = hive.OpenSubKey(path, writable: false);
            if (root == null) continue;

            foreach (string subName in root.GetSubKeyNames())
            {
                using var sub = root.OpenSubKey(subName, writable: false);
                if (sub == null) continue;

                string? name = sub.GetValue("DisplayName") as string;
                if (string.IsNullOrWhiteSpace(name)) continue;

                bool exact = name.Equals(displayName, StringComparison.OrdinalIgnoreCase);
                bool starts = !exact && name.StartsWith(displayName, StringComparison.OrdinalIgnoreCase);
                if (!exact && !starts) continue;

                string? uninstall = sub.GetValue("UninstallString") as string;
                string? installLoc = (sub.GetValue("InstallLocation") as string)?.Trim('"');
                string? displayIcon = sub.GetValue("DisplayIcon") as string;
                string? exePath = CleanExecutablePath(displayIcon);

                var entry = new UninstallEntry(name, uninstall, installLoc, exePath);
                if (exact) return entry;
                partialMatch ??= entry;
            }
        }

        return partialMatch;
    }

    private static string? CleanExecutablePath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string cleaned = raw.Trim();
        int comma = cleaned.LastIndexOf(',');
        if (comma > 0) cleaned = cleaned[..comma];
        cleaned = cleaned.Trim('"').Trim();
        return cleaned.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? cleaned : null;
    }
}
