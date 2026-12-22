# ConfigDeck

**ConfigDeck** is an offline, cross-platform desktop game configuration manager built with **C#**, **.NET 10**, **Avalonia UI**, and **SQLite**.

It helps PC gamers organize, edit, compare, back up, restore, and safely switch between configuration profiles across multiple games—without manually hunting for config files or risking silent overwrites.

---

## Features

- **Game Management**
  - Register games manually with custom installation directories, icons/cover images, and notes.
  - Track multiple configuration files per game across arbitrary locations (does not assume a fixed folder structure).
  - Remove games from ConfigDeck without deleting actual game files or backup history.

- **Configuration Profiles**
  - Create multiple profiles per game (presets: `Competitive`, `High Graphics`, `Low Graphics`, `Performance`, `Custom`).
  - Capture live configuration files from disk or start from a blank profile.
  - Duplicate, rename, edit, and delete profiles (with confirmation prompts).
  - Export and import portable `.configdeck.json` profile bundles that omit machine-specific absolute paths.

- **Modular Parser & Editor Engine**
  - Supports **JSON**, **INI** (including duplicate keys and comment preservation), **XML** (elements and attributes), **TOML** (tables, array tables, comments, duplicate-key validation), **Plain Text** (`key=value`, `key: value`, `set key "value"`, `cvar "value"`), and **Raw** fallback mode.
  - Visual key/value editor for structured formats, plus a monospace raw text editor for all formats.
  - Live syntax validation with line numbers before saving or applying.
  - Ambiguous or binary files are safely handled in Raw mode without destructive automatic parsing.

- **Configuration Comparison**
  - Compare any two profiles—or compare a profile against the live file on disk.
  - Highlights **Changed**, **Added**, **Removed**, and **Identical** settings with filter and search controls.
  - Line-by-line LCS diff for raw/unstructured configuration files.
  - Copy individual values directly from the right profile to the left profile.

- **Backup & Restoration**
  - Mandatory SHA-256 verified **Pre-Apply** backup before switching profiles.
  - Automatic **Initial Import** backup when capturing a game's first profile.
  - Automatic **Pre-Restore** safety backup before restoring an older backup.
  - Manual backup creation, backup integrity verification, and configurable auto-backup retention (manual and initial backups are never auto-pruned).

- **Change Detection & Safety**
  - Detects when live files are **In Sync**, **Modified Externally**, **Missing**, or **Inaccessible** (locked/permission error).
  - Debounced filesystem monitoring refreshes alerts when tracked files change outside ConfigDeck.
  - Never silently overwrites externally modified files—prompts with options to **Backup & Overwrite**, **Capture to New Profile**, or **Cancel**.
  - Atomic file writes (temp sibling + flush + move) with rollback if applying a multi-file profile fails mid-way.

---

## Offline & Privacy Guarantee

ConfigDeck runs **100% offline**:

- No cloud services, accounts, subscriptions, or external APIs.
- No telemetry, analytics, or network requests.
- All games, profiles, backups, and settings are stored strictly locally in SQLite and your local app data folder.
- Portable export bundles intentionally exclude machine-specific file paths.

Default local data directories:
- **Windows:** `%LOCALAPPDATA%\ConfigDeck`
- **Linux:** `$XDG_DATA_HOME/ConfigDeck` (or `~/.local/share/ConfigDeck`)
- **macOS:** `~/Library/Application Support/ConfigDeck`

---

## Supported Platforms

- **Primary:** Windows, Linux
- **Architectural support:** macOS (platform-aware path resolution and cross-platform Avalonia UI; macOS packaging/testing is planned)

---

## Technology Stack

- **Language:** C# (latest)
- **Framework:** .NET 10
- **Desktop UI:** Avalonia UI 11.3 (`Fluent` theme, `Inter` font, compiled bindings)
- **MVVM:** `CommunityToolkit.Mvvm`
- **Database:** SQLite via `Microsoft.Data.Sqlite`
- **Testing:** xUnit

---

## Getting Started (Windows Ready-to-Run)

No IDE, Visual Studio, internet connection, administrator privileges, or separate .NET runtime installation is required for the self-contained Windows builds.

### Option 1 — Windows Installer (Recommended)

1. Run `ConfigDeck-Setup-0.1.0-win-x64.exe`.
2. Choose an installation folder (defaults to `%LOCALAPPDATA%\Programs\ConfigDeck`).
3. Select whether to create Start Menu and Desktop shortcuts, then click **Install**.
4. Launch **ConfigDeck** from the Start Menu, Desktop shortcut, or the finish button.

To uninstall later, use Windows **Installed Apps** or run `Uninstall.exe` inside the installation folder. Uninstalling removes only ConfigDeck program files and shortcuts—your original game configuration files and saved backups/profiles in `%LOCALAPPDATA%\ConfigDeck` are preserved.

### Option 2 — Standalone Executable

Double-click `ConfigDeck.exe` directly from any folder.

### Option 3 — Portable ZIP

1. Extract `ConfigDeck-0.1.0-win-x64-portable.zip` anywhere you like.
2. Run `ConfigDeck.exe` inside the extracted folder.

All profiles, backups, and settings are stored strictly locally in `%LOCALAPPDATA%\ConfigDeck`.

---

## Building from Source

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

### Build & Run

```bash
git clone https://github.com/Patatatat/ConfigDeck.git
cd ConfigDeck
dotnet restore ConfigDeck.sln
dotnet build ConfigDeck.sln -c Release
dotnet run --project src/ConfigDeck.App/ConfigDeck.App.csproj -c Release
```

### Build Windows Standalone, Portable ZIP & Installer

```powershell
powershell -ExecutionPolicy Bypass -File scripts/build-release.ps1
```

Outputs are generated in `dist/` (gitignored):
- `dist/ConfigDeck.exe` — self-contained single-file executable
- `dist/ConfigDeck-0.1.0-win-x64-portable.zip` — portable Windows archive
- `dist/ConfigDeck-Setup-0.1.0-win-x64.exe` — per-user Windows installer & uninstaller

### Run Tests

```bash
dotnet test ConfigDeck.sln -c Release
```

### Verification Flags

```bash
# Headless DI, SQLite schema, service, and ViewModel smoke test
dotnet run --project src/ConfigDeck.App/ConfigDeck.App.csproj -c Release -- --smoke-test

# Launch the desktop window, render all 6 navigation pages, and exit cleanly
dist/ConfigDeck.exe --verify-ui
```

---

## Current Development Status

**Version `0.1.0` — Functional Core & Desktop App**

Implemented and verified:
- Modular solution (`ConfigDeck.Core`, `ConfigDeck.Data`, `ConfigDeck.App`, `ConfigDeck.Installer`, `ConfigDeck.Tests`).
- Full game registration, custom config file mapping, profile lifecycle, and portable bundle import/export.
- JSON, INI, XML, TOML, Plain Text, and Raw parsers with validation and diff comparison.
- SHA-256 verified backup/restore, retention pruning, atomic writes with rollback, and external change detection.
- Dark-themed Avalonia desktop UI with custom application icon, Dashboard, My Games, Profiles, Configuration Editor, Backups, and Settings views.
- Self-contained Windows `x64` single-file executable (`ConfigDeck.exe`), portable ZIP archive, and per-user Windows installer/uninstaller (`ConfigDeck-Setup-0.1.0-win-x64.exe`, no admin required).
- 19 automated unit/integration tests plus end-to-end verification of standalone launch, restart persistence, installation, post-install launch, and safe uninstall.

Not yet implemented / tested:
- Live macOS runtime testing and Linux/macOS native packages (`.AppImage`, `.dmg`, `.msi`).
- Automated game library discovery (e.g., scanning common launcher directories).
- Public release screenshots (to be added once captured in a clean, anonymized demo environment).

---

## Documentation

- [Architecture Overview](docs/ARCHITECTURE.md)
- [Development Guide](docs/DEVELOPMENT.md)

---

## License

Released under the [MIT License](LICENSE).
