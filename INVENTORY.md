# ConsoleUtils – Inventory

Stand: 2026-11-27 · Target: **.NET 10** (`net10.0` / `net10.0-windows`) · 35 projects (31 executables, 3 libraries, 1 test project)

Options and examples are in [TOOLS.md](TOOLS.md). How finished each tool is, and what is left to do, is in [STATUS.md](STATUS.md).

## Repository layout

| Path | Content |
|---|---|
| `ConsoleUtils/` | solution `ConsoleUtils.sln`, one folder per project, shared build files |
| `ConsoleUtils/Directory.Build.props` | settings shared by all projects (output folder `bin\`, company, copyright, unsafe blocks); `<Description>` is in each project file |
| `ConsoleUtils/Directory.Packages.props` | central NuGet package versions |
| `ConsoleUtils/build.cmd`, `build.sh` | local build helpers |
| `LICENSE`, `THIRD-PARTY-NOTICES.md`, `licenses/` | MIT license, origin and licenses of the parts by others; copied into every release |
| `powershell/` | PowerShell helpers (profile snippets, autostart, update check) |
| `.github/workflows/build.yml` | CI: build, test and smoke test on every push/PR; on a `v*` tag it publishes the release (`ConsoleUtils.zip`, `.sha256`, `VERSION`) |
| `.github/dependabot.yml` | monthly pull requests for NuGet packages and GitHub actions |
| `release.ps1` | checks, tests and tags a release (`.\release.ps1 0.15.0 [-Push]`) |
| `bin/` | build output (not versioned, every project builds into it) |

Every project folder has the name of its executable, the project file has the same name (`list/list.csproj` → `list.exe`).
The solution is organised in the solution folders *Libraries*, *Tools* and *Prototypes*.

## Tools (alphabetical)

"Platform": **any** = builds for plain `net10.0`, **win** = `net10.0-windows` (Windows only).
"Uses": `cross` = `cross.core`, `win` = `windows.core`.

| Executable | Purpose | Platform | Uses | LOC |
|---|---|---|---|---:|
| `bits` | show what a number or text can mean, calculator with formulas and units | any | cross | 4785 |
| `certy` | show the TLS certificate (and chain) of `host:port` | any | cross | 700 |
| `chaos` | shuffle, sort and de-duplicate lines of text | any | cross | 322 |
| `coffee` | keep the system awake, optionally while running a command | win | cross, win | 196 |
| `consoleutils.update` | self-updater: checks the latest GitHub release, verifies its SHA-256, replaces files in use, rolls back on errors | win | cross | 470 |
| `d` | date/time overview: week, day of year, UTC, Unix time, Swatch beats, calendar | any | cross | 77 |
| `download` | download a URL, optionally show headers | win | cross, win | 328 |
| `events` | read / export the Windows Event Log (XML, append) | win | cross, win | 888 |
| `file` | identify file type: magic description, MIME type, encoding | win | cross, win | 105 |
| `free` | CPU, RAM and drive usage | win | cross, win | 169 |
| `google` | web search from the command line | any | – | 82 |
| `gremlins` | show strange / invisible characters in text files | any | cross | 616 |
| `hash` | checksums and hashes (CRC32/64, ELF32, MD5, SHA1, SHA256 …) | win | cross, win | 185 |
| `hekate` | Windows Credential Manager utility | win | cross, win | 661 |
| `img` | render an image in the console | win | cross | 150 |
| `kb` | console clipboard tool (text, html, rtf, csv, images, files, raw formats) | win | cross | 1057 |
| `known` | editor for `known_hosts` with a view of ssh-agent | any | cross | 1402 |
| `list` | `ls`-like file listing with owner, attributes, git state, MIME info, ADS | win | cross, win | 1028 |
| `locks` | show the programs that use a file or directory, and end them | win | cross | 467 |
| `log` | log book for texts and screenshots in `Documents\LogNote`, with export as HTML or Markdown | any | cross | 2407 |
| `mk` | `touch` – create files | any | – | 83 |
| `open` | open a file/folder/URL with the default application | win | – | 151 |
| `path` | print the full path and copy it to the clipboard | win | – | 86 |
| `recode` | convert encoding and line ends of text files | any | cross | 351 |
| `rip` | move files to the recycle bin instead of deleting them (wildcards, exit code) | win | – | 330 |
| `rmline` | delete a line from a file: `rmline file.ext:LINE` | any | – | 168 |
| `seek` | search files with Windows Search | win | cross, win | 168 |
| `subnet` | subnet calculator | any | cross | 456 |
| `sudo` | run a command elevated | win | cross, win | 163 |
| `tulpn` | list listening TCP ports with the owning process command line | win | cross, win | 249 |
| `unpack` | list / extract archives (SharpCompress, DiscUtils) | win | cross, win | 366 |

## Libraries

| Library | Purpose | Platform | LOC |
|---|---|---|---:|
| `cross.core` | command line parser, console helpers and colors (Pastel), `AnsiText` (measure/pad/truncate colored strings), console helpers (`Width`, `IsInteractive`, `Run` error frame), hashes/CRC (`Crc32/64`, `Elf32`), MIME detection, `ReadLine`, file type definitions, encoding/convert/string/unit helpers, `Git` (reads repositories without git), full screen (`Canvas`, `FullScreen`, `ScreenTheme`, `TextInput`), `SafeFile` (replaces a file safely), `PixelImage` (PNG and preview) | any | 6476 |
| `windows.core` | file system entries with owner/ACL/links/ADS (`FilesystemEntryInfo`), wildcard file filter, network shares, NTFS data streams, parent process, `ConsoleWindow` (started from Explorer?), `PathHelper`, Windows helpers | win | 2162 |

`windows.core` references `cross.core`; tools that reference `windows.core` get `cross.core` through it, but list both explicitly.
The former .NET Framework library `leviathan.core` was split into these two and removed.

## NuGet packages

Versions are defined once in `ConsoleUtils/Directory.Packages.props`.

| Package | Used by |
|---|---|
| `Mime`, `MimeTypesMap` | `cross.core` (MIME detection), inside of `file` and `list` |
| `SharpCompress`, `LTRData.DiscUtils.Udf` | `unpack` |
| `System.Management` | `windows.core` |
| `System.Drawing.Common` | `img`, `kb` (through Windows Forms) |
| `System.Diagnostics.EventLog` | `events` |
| `System.Security.Cryptography.ProtectedData` | `hekate` |
| `System.Data.OleDb` | `seek` |
| `TimeZoneNames` | `d` |

## Tests

| Project | Covers |
|---|---|
| `cross.core.tests` (xUnit) | `AnsiText`: stripping escape sequences, visible length (wide/combining characters), padding, truncating |

Run with `dotnet test ConsoleUtils/cross.core.tests`; the CI workflow runs them before the release step.

## PowerShell helpers (`powershell/`)

| File | Purpose |
|---|---|
| `autostart.ps1` | profile setup (dot-source from `$PROFILE`): tab menu completion, replaces the `ls` alias with `list`, small helper functions such as `mkd` |
| `check_updates.ps1` | `Test-ConsoleUtilsUpdate`: asks `consoleutils.update check` if a newer release exists |
| `profile-snippet-sshtools.ps1` | tab completion for `ssh`/`scp`/`sftp` from `~/.ssh/config`, SSH bookmark helpers (`ssh-copy-id`, …) |

## Remaining technical debt

* **Tool-specific copies of shared code:** `rip` has its own `FileAndDirectoryFilter.cs` (different API than the one in `windows.core`),
  `events` has its own list of color names `EventColors`.
* **Command line handling:** `mk`, `path` and `open` use the raw command line as one path instead of the parsed arguments.
* **Few tests:** see `STATUS.md`.
* **CI:** the release job of the workflow has not run on GitHub yet.
