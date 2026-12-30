# WinPack

WinPack is a Windows package manager for `.winpack` packages. It installs each application into its own sandboxed directory, keeps multiple versions side by side, exposes CLI commands through generated shims, and creates Start Menu shortcuts for GUI applications — all per user, without administrator privileges.

## Features

- Per-application directory sandbox under `%LOCALAPPDATA%\WinPack`
- Multiple installed versions with active version switching
- Stable per-application `current` directory junction pointing to the active version
- Sandboxed environment variables with `${APP_DIR}`, `${APP_DATA}`, and `${APP_CACHE}` placeholders
- CLI command shims in `%LOCALAPPDATA%\WinPack\bin` with automatic user `PATH` management
- Start Menu shortcuts for GUI applications in `%APPDATA%\Microsoft\Windows\Start Menu\Programs\WinPack`
- Windows toast notifications for application actions and non-layout-shifting in-app status overlays
- Process termination before uninstall, with optional deletion of user data
- Transactional SQLite registration and version activation with rollback on failure
- No administrator rights required
- No external package dependencies beyond the .NET runtime and Windows App SDK

## Repository layout

| Path | Description |
| --- | --- |
| `src/WinPack.Core` | Domain models, manifest validation, package format constants, interfaces, and application query services |
| `src/WinPack.Infrastructure` | SQLite persistence, filesystem sandboxing, package installation, command shims, Start Menu shortcuts, and logging |
| `src/WinPack.App` | WinUI 3 desktop application using MVVM and dependency injection |
| `src/WinPack.Cli` | `winpack` command-line tool for packing `.winpack` archives and launching installed applications |
| `WinPack.slnx` | Solution file |

Dependencies point inward: `WinPack.App` references `WinPack.Core` and `WinPack.Infrastructure`, and `WinPack.Infrastructure` references `WinPack.Core`. `WinPack.Core` has no dependency on WinUI, SQLite, or Windows-specific infrastructure.

## Requirements

- Windows 10 version 1809 or newer
- .NET 10 SDK
- Visual Studio 2022/2026 with Windows App SDK tooling or the .NET CLI
- No elevated privileges are needed to build or run the application

## Build

```powershell
dotnet build WinPack.slnx -p:Platform=x64
```

The application assembly is named `WinPack.exe`. The CLI is built as `winpack.exe` and is also published as a single-file executable into the application output under `Cli\winpack.exe`. At startup WinPack deploys the CLI to `%LOCALAPPDATA%\WinPack\bin\winpack.exe` so it is available on the user `PATH` whenever WinPack shims are installed.

```powershell
src\WinPack.Cli\bin\Debug\net10.0\winpack.exe help
```

The CLI exposes two commands:

```text
winpack pack <source-directory> [output.winpack]
winpack launch <application-id>
```

## Creating `.winpack` files

A `.winpack` file is a ZIP archive containing:

- `winpack.json` at the archive root
- All application files under `payload/`

To create a package, prepare a source directory with that same layout:

```text
MyApplication\
  winpack.json
  payload\
    MyApplication.exe
    ...other application files...
```

Then run the CLI:

```powershell
winpack pack .\MyApplication .\MyApplication.winpack
```

Or from the repository without adding it to `PATH`:

```powershell
dotnet run --project src\WinPack.Cli -- pack .\MyApplication .\MyApplication.winpack
```

If the output path is omitted, the CLI writes `<id>-<version>.winpack` to the current directory:

```powershell
winpack pack .\MyApplication
```

The CLI validates the manifest, checks that the executable and every command target exist in `payload/`, rejects symbolic links/junctions and invalid paths, enforces the package limits, and writes the archive atomically. Invalid manifests report each validation error and return a non-zero exit code.

### Manifest example: GUI application

```json
{
  "formatVersion": 1,
  "id": "my-application",
  "name": "My Application",
  "version": "1.0.0",
  "description": "Example WinPack GUI application",
  "publisher": "Example Publisher",
  "architecture": "x64",
  "kind": "gui",
  "executable": "MyApplication.exe",
  "launchArguments": "--data-dir=\"${APP_DATA}\"",
  "commands": [],
  "environment": {
    "MY_APPLICATION_HOME": "${APP_DATA}"
  }
}
```

### Manifest example: CLI application

```json
{
  "formatVersion": 1,
  "id": "example-tool",
  "name": "Example Tool",
  "version": "2.1.0",
  "publisher": "Example Publisher",
  "architecture": "x64",
  "kind": "cli",
  "executable": "bin/example-tool.exe",
  "commands": [
    {
      "name": "example-tool",
      "target": "bin/example-tool.exe"
    }
  ],
  "environment": {
    "EXAMPLE_CONFIG": "${APP_DATA}\\config.toml"
  }
}
```

### Manifest rules

| Field | Rules |
| --- | --- |
| `formatVersion` | Must be `1` |
| `id` | 1–100 characters of lowercase letters, digits, `.`, `-`, or `_`; must start and end with a letter or digit; no `..` or reserved Windows device names |
| `name` | Required, up to 128 characters |
| `version` | Required semantic version, up to 64 characters |
| `description` / `publisher` | Optional, must not be blank when present; description up to 2000 characters |
| `architecture` | `x64`, `x86`, or `arm64` |
| `kind` | `gui` or `cli`; CLI packages must define at least one command |
| `executable` | Relative path inside `payload/` to an `.exe` file |
| `launchArguments` | Optional, up to 1024 characters |
| `commands` | Up to 64 entries; names use letters, digits, `.`, `_`, `+`, or `-`; names starting with `winpack-`/`winpack.` and the name `winpack` are reserved for WinPack shims; targets are relative `.exe`, `.cmd`, or `.bat` files |
| `environment` | Up to 64 variables; names are letters, digits, or `_`; `PATH`, `PATHEXT`, `COMSPEC`, `WINDIR`, `SYSTEMROOT`, `SYSTEMDRIVE`, and `WINPACK_*` are reserved; values cannot contain quotes, `%`, or line breaks; only `${APP_DIR}`, `${APP_DATA}`, and `${APP_CACHE}` placeholders are allowed |

Payload limits: up to 100,000 files and 8 GB uncompressed; manifest up to 256 KB.

## Data layout

WinPack stores all managed data under `%LOCALAPPDATA%\WinPack`:

```text
WinPack\
  apps\
    <id>\
      current\                 directory junction to the active version
      versions\
        <version>\             extracted package payload
  data\
    <id>\
      home\                    sandboxed USERPROFILE/HOME
      home\AppData\Roaming\
      home\AppData\Local\
      home\Desktop\             junction to the real user Desktop folder
      home\Documents\           junction to the real user Documents folder
      home\Downloads\           junction to the real user Downloads folder
      home\Pictures\            junction to the real user Pictures folder
      home\Videos\              junction to the real user Videos folder
  cache\
    <id>\
      temp\
  metadata\
    <id>\
      <version>.json           installed package manifest
  bin\                         deployed winpack.exe, app launcher shims, and CLI command shims
  staging\                     temporary extraction directories
  logs\winpack.log             rotating application log
  database\winpack.db          SQLite application database
```

### Install lifecycle

1. Validate package path and extension.
2. Inspect archive structure and manifest.
3. Check for duplicate versions, existing version folders, and command-name conflicts.
4. Extract payload into staging.
5. Move extracted files into `apps\<id>\versions\<version>`.
6. Ensure sandbox directories exist.
7. Run root `payload\setup.exe` if present, with the sandbox environment.
8. Save installed manifest metadata.
9. Register application, version, and active state in a SQLite transaction.
10. Point `apps\<id>\current` at the new version.
11. Create or update the Start Menu shortcut for GUI packages, targeting the application launcher shim.
12. Synchronize CLI command shims and the `winpack-<id>.cmd` launcher shim last.

Any failure after the version directory is placed triggers rollback of the database registration, metadata, active version link, shortcut, version directory, and newly created sandbox directories.

### Uninstall lifecycle

1. Stop processes running from the application's directory, including respawned processes.
2. Remove optional user data (when requested), cache, application directory, and metadata directory.
3. Remove the application and its versions from SQLite.
4. Remove owned command shims, the `winpack-<id>.cmd` launcher shim, and an unused `bin` entry from user `PATH`.
5. Remove the Start Menu shortcut.

User data under `data\<id>` is kept by default unless deletion is selected during uninstall.

## Launching sandboxed applications

Each application sandbox home links the real user `Desktop`, `Documents`, `Downloads`, `Pictures`, and `Videos` folders into `data\<id>\home` using directory junctions, so applications can access those user folders through their sandboxed `USERPROFILE`/`HOME`. Existing non-empty sandbox folders are preserved rather than overwritten, and removing an application's data deletes only the links, never the real user folders.

Every installed application gets a launcher shim in `%LOCALAPPDATA%\WinPack\bin`:

```text
winpack-<application-id>.cmd
```

The shim invokes `winpack.exe launch <application-id>` (the CLI `launch` command), which loads the application record and manifest, prepares the sandbox directories, updates the `current` junction, builds the sandbox environment and launch arguments, and starts the application executable. Start Menu shortcuts for GUI applications target this launcher shim rather than the raw executable, so launching from the Start Menu uses the same sandboxing as launching from WinPack or the CLI.

CLI packages also receive per-command shims for their manifest `commands`. These shims set the sandbox environment directly and forward arguments to the command target. For CLI packages the real `USERPROFILE`/`HOME`/`HOMEDRIVE`/`HOMEPATH` are preserved so tools such as Git can find user credentials, while `APPDATA`, `LOCALAPPDATA`, `TEMP`, and the per-app `WINPACK_APP_DATA`/`WINPACK_APP_CACHE` directories remain sandboxed or overridden by the manifest.

## Package trust and security

- WinPack does not request administrator privileges.
- Arbitrary installers are never executed. The only executable hook run from a package is the optional root `payload\setup.exe` during installation.
- Manifest identifiers, command names, relative paths, environment variables, and archive entries are validated before use.
- Paths are constrained inside their managed directories; archive extraction rejects traversal and unexpected entries.
- Recursive deletion handles read-only files and never follows reparse points.
- `.winpack` files are treated as trusted local packages. Authenticode or hash-based package signing is not implemented yet.

## Logging and database

- Logs are written to `%LOCALAPPDATA%\WinPack\logs\winpack.log` and rotate to `winpack.previous.log` at 5 MB.
- SQLite schema changes are applied as versioned migrations in `%LOCALAPPDATA%\WinPack\database\winpack.db`.
- Current schema version: `2` (schema version 2 removed the legacy unused `installation_records` table).

## Development conventions

- No test projects or test frameworks are included.
- Source code contains no comments; names are descriptive and unabbreviated.
- ViewModels depend on Core abstractions and presentation services only; Windows-specific behavior stays in Infrastructure or App services.
