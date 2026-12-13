# Windows 11 Start Menu Category Editor

<p align="center">
  <img src="StartMenuCategoryEditor/Assets/app-icon.png" alt="Start Menu Category Editor Icon" width="96" height="96" />
</p>

A lightweight, dark-mode Windows 11 desktop utility for viewing and editing how apps are grouped in the Windows 11 Start Menu's **All Apps Category View**—without digging through `regedit` by hand.

<p align="center">
  <img src="example.png" alt="Start Menu Category Editor Screenshot" width="900" />
</p>

## Features

- **Visual Category Management**: Browse all installed Store/UWP (`P~`) and Desktop (`W~`) apps resolved cleanly via `shell:AppsFolder`.
- **Drag-and-Drop & Inline Editing**: Drag one or more apps onto any category in the left sidebar, pick a category inline from the dropdown, or multi-select and **Move Selected**.
- **Guided 3-Step Workflow**: Clear live status bar (**1 Reassign Apps → 2 Save Changes → 3 Restart Start Menu**) with visual cues and a pulsing glow on **Restart Start Menu** after saving.
- **One-Click Start Menu Refresh**: Restarts `StartMenuExperienceHost.exe` directly so Windows applies your changes without rebooting.
- **Quick App Actions** (right-click context menu & bottom bar):
  - **Launch App** (`shell:AppsFolder`)
  - **Open Containing Folder** (resolves direct paths, Windows Known Folder GUIDs, Store/UWP `PackageRootFolder`, and `Uninstall` registry paths)
  - **Search Web** for the selected app
  - **Copy App Path / ID** or **Copy Registry Key Path**
  - **Uninstall App** (direct Store/UWP uninstall, Desktop uninstaller, or Windows Settings → Installed Apps)
- **Safe Backups & Power-User Controls**: Export/restore category layouts as `.json`, revert unsaved edits, filter by *Installed apps only* or *Modified only*, sort by any column, and edit raw `Category` DWORD IDs directly.

---

## How It Works

Windows 11 stores per-app category assignments in the current user's registry hive:

```text
HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Start\TileProperties
```

Each app subkey (`P~<PackageFamilyName!AppId>` for Store/MSIX apps or `W~<AppIdOrPath>` for Desktop apps) contains a `Category` `REG_DWORD` value.

### Built-in Windows 11 Category IDs

| Category | Primary DWORD ID | Related Sub-IDs |
| --- | :---: | --- |
| **Productivity** | `13` | `5`, `20` |
| **Utilities & Tools** | `9` | — |
| **Developer Tools** | `15` | — |
| **Creativity** | `23` | `6`, `7`, `22` |
| **Games** | `3` | — |
| **Entertainment** | `16` | `26` |
| **Music & Audio** | `17` | — |
| **Social** | `8` | `2` |
| **Information & Reading** | `14` | `21`, `24`, `25` |
| **Accessibility** | `1` | — |
| **Other / Uncategorized** | `0` | `4`, `10`, `11`, `12`, `18`, `19` |

> **Note on Windows 11 Limitations:** Windows hardcodes the built-in category names inside `StartMenuExperienceHost` and automatically manages icon ordering inside each category. Custom category names and custom per-app sort orders inside the Start Menu cannot be created via `TileProperties`.

---

## Building from Source

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) on Windows 11.

### Run in Development
```powershell
dotnet run --project .\StartMenuCategoryEditor\StartMenuCategoryEditor.csproj
```

### Publish a Standalone Single-File `.exe` (Self-Contained, No .NET Runtime Required)
```powershell
dotnet publish .\StartMenuCategoryEditor\StartMenuCategoryEditor.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -p:DebugType=none `
  -o .\publish\win-x64-standalone
```

### Publish a Lightweight Single-File `.exe` (Requires .NET 8 Desktop Runtime)
```powershell
dotnet publish .\StartMenuCategoryEditor\StartMenuCategoryEditor.csproj `
  -c Release `
  -r win-x64 `
  --self-contained false `
  -p:PublishSingleFile=true `
  -p:DebugType=none `
  -o .\publish\win-x64-framework-dependent
```

---

## Safety & Notes

- Only writes to `HKCU\Software\Microsoft\Windows\CurrentVersion\Start\TileProperties` (no administrator privileges required).
- Use **Backup...** before making large changes so you can restore your previous layout at any time.
- If a tile remains cached after clicking **Restart Start Menu**, signing out and back in or restarting Windows Explorer forces a full refresh.

## License

MIT — see [LICENSE](LICENSE).
