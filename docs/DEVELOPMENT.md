# Development Guide

## Prerequisites

- .NET 10 SDK
- Git

## Building & Testing

```bash
# Restore dependencies
dotnet restore ConfigDeck.sln

# Build in Release configuration
dotnet build ConfigDeck.sln -c Release

# Run automated tests
dotnet test ConfigDeck.sln -c Release

# Run the desktop app
dotnet run --project src/ConfigDeck.App/ConfigDeck.App.csproj

# Run headless startup smoke test
dotnet run --project src/ConfigDeck.App/ConfigDeck.App.csproj -- --smoke-test
```

## Cross-Platform Publishing

```powershell
# Full Windows x64 standalone exe, portable ZIP, and per-user installer into dist/
powershell -ExecutionPolicy Bypass -File scripts/build-release.ps1
```

```bash
# Windows (x64, self-contained single-file)
dotnet publish src/ConfigDeck.App/ConfigDeck.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true

# Linux (x64, framework-dependent)
dotnet publish src/ConfigDeck.App/ConfigDeck.App.csproj -c Release -r linux-x64 --self-contained false
```

## Adding a New Configuration Parser

1. Add a value to `ConfigFormat` in `src/ConfigDeck.Core/Models/ConfigFormat.cs`.
2. Create a class implementing `IConfigParser` in `src/ConfigDeck.Core/Parsing/`.
3. Register the parser in the default list inside `ConfigParserRegistry` (`src/ConfigDeck.Core/Parsing/ConfigParserRegistry.cs`), placing more specific formats before `PlainTextConfigParser` and `RawConfigParser`.
4. Add unit tests covering valid parsing, comment preservation, edits, and malformed input reporting in `tests/ConfigDeck.Tests/ParserTests.cs`.

## Privacy Checklist for Contributions

Before submitting changes:
- Do not commit local databases (`*.db`), backups (`backups/`), `.env` files, or build artifacts.
- Use fictional placeholder names and paths in tests, docs, and sample configs.
- Never log or transmit personal paths, credentials, or telemetry.
