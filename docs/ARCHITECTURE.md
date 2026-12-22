# ConfigDeck Architecture

ConfigDeck uses a clean, modular 3-project layout separating business logic, persistence, and desktop UI.

## Solution Layout

- **`ConfigDeck.Core`**: Domain models, repository abstraction (`IConfigRepository`), cross-platform path resolution (`IAppPaths`), hashing/atomic file utilities, modular config parsers, validation, comparison, change detection, backup management, profile management, game management, and the safe configuration applier.
- **`ConfigDeck.Data`**: SQLite persistence using `Microsoft.Data.Sqlite` (`SqliteConnectionFactory`, `DatabaseInitializer`, `SqliteConfigRepository`).
- **`ConfigDeck.App`**: Avalonia UI desktop application using MVVM (`CommunityToolkit.Mvvm`), dark theme resources, compiled bindings, views, and lightweight composition root (`AppServices`).
- **`ConfigDeck.Tests`**: xUnit unit and integration test suite using isolated temporary directories and databases.

## Component Diagram

```mermaid
flowchart TD
    UI["ConfigDeck.App (Avalonia UI + MVVM)"]
    GM["GameManager"]
    PM["ProfileManager"]
    AP["ConfigApplier"]
    BM["BackupManager"]
    CD["ChangeDetectionService"]
    VS["ConfigValidationService"]
    CS["ConfigComparisonService"]
    PR["ConfigParserRegistry"]
    REPO["IConfigRepository (SqliteConfigRepository)"]
    FS["Local File System (AtomicFileWriter + SHA-256)"]

    UI --> GM
    UI --> PM
    UI --> AP
    UI --> BM
    UI --> CD
    UI --> VS
    UI --> CS

    GM --> REPO
    PM --> REPO
    PM --> PR
    PM --> BM
    BM --> REPO
    BM --> FS
    CD --> REPO
    CD --> FS
    VS --> PR
    CS --> PR
    AP --> REPO
    AP --> CD
    AP --> VS
    AP --> BM
    AP --> FS
```

## SQLite Schema

The database enables `PRAGMA foreign_keys = ON;`, `PRAGMA journal_mode = WAL;`, and `PRAGMA busy_timeout = 5000;`.

- `schema_migrations` — tracks schema version.
- `games` — registered games, install paths, optional icons, notes, active profile ID.
- `game_config_files` — per-game tracked file paths, format overrides, required flag, last applied/seen SHA-256 hashes (cascades on game delete).
- `profiles` — named configuration profiles unique per game (cascades on game delete).
- `profile_file_snapshots` — stored config file contents and SHA-256 hashes per `(profile_id, config_file_id)`.
- `backups` & `backup_files` — backup metadata and per-file checksums. **Intentionally omits a foreign-key cascade from `games`** so removing a game from ConfigDeck preserves backup history.
- `activity_logs` — chronological audit trail of user and safety actions.
- `app_settings` — local key/value application preferences.

## Safety Guarantees

Applying a configuration profile (`ConfigApplier.ApplyProfileAsync`) strictly follows a 5-step pipeline:

1. **External Change Detection:** Compares live disk SHA-256 hashes against the active profile snapshot. If any file was modified outside ConfigDeck, applying pauses and asks the user to confirm before overwriting.
2. **Pre-Apply Validation:** Validates snapshot syntax (per format parser), checks for empty overwrites of non-empty files, checks read-only attributes, and verifies required files have snapshots.
3. **Mandatory Verified Backup:** Creates a `PreApply` backup copying every existing tracked file, verifying source and destination SHA-256 hashes match. If backup or verification fails, applying aborts with zero disk modifications.
4. **Atomic Write with Rollback:** Writes each file via `AtomicFileWriter` (temp sibling file, `Flush(true)`, atomic `File.Move`). If any file fails (e.g., locked or access denied), previously modified files in the batch are rolled back from the verified backup.
5. **State Commit:** Updates `last_applied_hash`, `last_seen_hash`, `active_profile_id`, and appends an entry to `activity_logs`.

## Modular Parser System

Every parser implements `IConfigParser`:

- `JsonConfigParser` (`System.Text.Json`, comment/trailing-comma tolerant read, flattened dot/index paths, type-preserving node edits)
- `IniConfigParser` (comment-preserving, duplicate-key indexing for Unreal-style `.ini` files)
- `XmlConfigParser` (`System.Xml.Linq`, line info validation, element and attribute path editing)
- `TomlConfigParser` (custom parser supporting tables, array tables, comments, strings/numbers/booleans/arrays, duplicate-key detection)
- `PlainTextConfigParser` (`key=value`, `key: value`, `set key "value"`, `cvar "value"`, automatic fallback to unstructured mode if >50% of meaningful lines are unrecognized)
- `RawConfigParser` (safe non-destructive fallback with binary NUL byte detection)

`ConfigParserRegistry` selects a parser by explicit format, file extension, or content heuristics, defaulting safely to `Raw`.
