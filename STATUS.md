# ConsoleUtils – Status of the tools

Review of all tools: what they do, how finished they are, and what is left to do.
Based on reading the code and running every tool (with no arguments and with invalid input) on 2026-11-27.

Legend: **🟢 done** (does what it says, only polish left) · **🟡 usable** (works, but has known gaps or rough edges) · **🔴 half-finished** (core idea works only partly, or it is a prototype/stub)

## Overview

| Tool | State | One-line summary |
|---|:---:|---|
| `hash` | 🟡 | `--crc16` and `--crc64` not implemented |
| `sudo` | 🟡 | works, does not wait and does not return the exit code |
| `tulpn` | 🟡 | TCP listeners only |
| `unpack` | 🟡 | list/extract works, no progress |
| `download` | 🟡 | works (with progress), no stdout mode, no resume |
| `img` | 🟡 | works for images, no usage text, no size options |
| `bits` | 🟢 | finished, exact calculator for formulas |
| `certy` | 🟡 | works, no `--timeout`/`--sni` options |
| `seek` | 🟡 | works, needs the Windows Search index |
| `log` | 🟡 | works, error handling missing, small command set |
| `google` | 🟡 | works, only Google |
| `mk`, `path`, `open` | 🟡 | work, take only one path |
| `gremlins`, `chaos`, `coffee`, `d`, `events`, `file`, `free`, `list`, `hekate`, `subnet`, `rmline`, `recode`, `known`, `locks`, `rip`, `kb`, `consoleutils.update` | 🟢 | finished |

---

## 🟡 Usable, but with gaps

### `hash`
* `--crc16` and `--crc64`, `--crc64iso`, `--crc64ecma` have no implementation and end with an error (they used to print a SHA1 hash).
* **To do:** implement CRC16 and CRC64 or remove the options, add `--all`/several algorithms at once, `-c` check mode would be natural.

### `sudo`
* Starts a program with the `runas` verb – works.
* With no arguments it starts the command line of the parent process elevated.
* `GetSystem()` (impersonating the `winlogon` token) is never called; `IsAdministrator()` is only used by it.
* **To do:** remove dead code, return the child's exit code (`UseShellExecute` + `runas` makes that hard – consider `-w`/wait).

### `tulpn`
* Lists listening **TCP** ports with the command line of the owning process.
* **Missing:** UDP, established connections (the code has a commented-out "remote" part), process name/PID column, filtering and sorting. (It no longer waits for Enter at the end and works when piped; it only pauses when started from Explorer.)
* **To do:** `--udp`, `--all`, `--pid`.

### `unpack`
* Lists and extracts archives with [SharpCompress](https://github.com/adamhathcock/sharpcompress), iso with [DiscUtils](https://github.com/LTRData/DiscUtils), what they do not know (cab) with the `tar.exe` of Windows.
* **Rough edges:** no progress; no "extract single file", no `create`.
* **To do:** progress bar, `--include` pattern.

### `download`
* HTTP download with proxy/timeout/header options.
* **Missing:** the `TODO Output to STDOUT instead File Download`; a malformed URL now gives a one-line error; no resume of interrupted downloads. Uses the obsolete `WebClient`.
* **To do:** stdout mode (`-O -`), `HttpClient` instead of `WebClient`, resume.

### `img`
* Renders an image with background-colored cells, scaled to the console. Uses `System.Drawing` (Windows only, GDI+).
* **Missing:** no usage text (a missing argument or file ends in a one-line error now);  no option for width/height or for half-block rendering (2× vertical resolution); no animated GIFs.
* **To do:** usage text, `--width/--height`, consider `ImageSharp` to become cross-platform.

### `bits`
* Shows what an input can mean and calculates: `Input` reads numbers, `Parser`, `Expr`, `Functions`, `Algebra` and `Calculator` are the calculator,
  `Report` writes. Exact with any number of digits, checked against SymPy with random formulas.
* Units: `UnitTable` reads `scripts/*.bits`, each unit has one formula to its SI base unit. `Quantities` calculates with units and dates,
  `Extras` has the functions for programmers, lists, matrices and limits, `Plot` draws.
* **Missing:** systems of equations that are not linear, eigenvalues.

### `certy`
* Shows TLS certificate, chain and PEM of `host:port`.
* An unreachable host or a handshake error now prints one line and exits with code 1.
* **To do:** `--timeout`, `--sni`.

### `seek`
* Searches the Windows Search index (`SystemIndex` through OleDb).
* **To do:** add `--dirs-only`, default to the current directory, fall back to a normal file system search if the index is off.

### `log` (lognote)
* Interactive note taking with themes, history, auto-completion and clipboard/image import.
* **Missing:** four `todo error handling` markers (file writes); startup argument handling is commented out (`ParseLine(f)`), so it cannot be used as `log "my note"`; few commands (`:open`, `:image`, `:clear`, `:list`, `:quit`); no search, no export.
* **To do:** one-shot mode with arguments, error handling, `:search`/`:export`.

### `google`
* Opens a Google search in the browser.
* **To do:** optional `--engine`.

### `mk`, `path`, `open`
* `mk` (touch), `path` (print + copy full path), `open` (open with default app) all take **all arguments together as one path**: `mk a.txt b.txt` creates a single file called `a.txt b.txt`; a path with spaces works with and without quotes.
* `path` used to crash with an `ArgumentNullException` for a path that does not exist (empty clipboard text); it now prints `Not found:` and exits with code 1.
* **To do:** accept several paths. `mk` should also support `-d` for directories and `-t` for a timestamp.

---

## 🟢 Finished (only polish)

| Tool | Notes |
|---|---|
| `gremlins` | complete. `Exit()` (pause when started from Explorer) is commented out with a `Todo Windows/Linux`. |
| `events` | complete: live view with levels, channels, filter and query, settings in an overlay and in `~/.eventsrc`, log file as text, colored or XML. |
| `chaos` | complete (shuffle, sort, uniq, count, case, encoding). |
| `coffee` | complete (keep awake, optional command, always-on-top). |
| `d` | complete, tiny. Date/time/calendar overview. |
| `file` | complete. |
| `list` | complete; fixed in this session (redirected output, empty directories, owner parsing, 10× faster). `-i` loads assemblies with `Assembly.LoadFrom` to read the .NET version – better done with `System.Reflection.Metadata`. |
| `hekate` | complete credential manager tool. `GetWifiCreds.cs` is a separate stand-alone program with its own `Main`; it is **not compiled** (excluded in `hekate.csproj`) and is not part of the tool. |
| `subnet` | complete. |
| `kb` | complete clipboard tool: show/info/get, copy/cut/paste/move of files (Explorer compatible cut/copy flag), text/html/rtf/csv/image from file or stdin, save/load, raw/dump of any format, clear. Wildcards, `--force`, `--quiet`, exit codes. It replaced an older `kb` and understands its commands. `remove` shares the code with `rip`. |
| `rip` | complete: every argument and wildcard is expanded once (the old loop moved the first file N times), each file is reported, the exit code is 1 if something was not found or could not be moved, `-q` for no output. |
| `free` | complete: CPU load is measured over 500 ms (it always showed 0 % before). |
| `rmline` | complete: `rmline file.ext:LINE [...]` deletes the line(s), keeps encoding/BOM and line endings, replaces the file atomically, exit code 1 on errors. Also accepts `~/` paths and several lines per file. |
| `recode` | complete: encoding, line ends and byte order mark, guesses old encodings, never writes a file that would lose characters. |
| `known` | complete: editor for `known_hosts` (search, names, revoke, duplicates, check with `ssh-keyscan`, connect with `ssh`, undo), keys in ssh-agent, commands for scripts. The agent is tested with OpenSSH on Linux, not yet with the pipe of Windows. |
| `locks` | complete: Restart Manager for files, open handles and current directories for directories, `--kill`. |
| `consoleutils.update` | rewritten: GitHub API instead of a VERSION download, SHA-256 verification, zip-slip protection, files in use are renamed, rollback on errors, `check` with exit codes for scripts, `--yes`/`--force`. Removes files of earlier releases by their checksums (`FILES.sha256` in the release, `old-releases.txt` for those up to v0.14.0). Tested against a local fake server (success, wrong checksum, zip slip, missing checksum, failure with rollback); not yet against a real release made by the new workflow. |

---

## Cross-cutting work (all tools)

1. ~~Redirected input/output~~ **done:** `ConsoleHelper.Width`, `Height`, `IsInteractive`, `TryClear()`, `TrySetCursorVisible()` in `cross.core` never throw; the tools use them. `log` says that it needs a console instead of crashing.
2. ~~"Press any key" from Explorer~~ **done:** `windows.core.ConsoleWindow.PauseIfStartedFromExplorer()` replaces the copies (only if a person can press a key).
3. ~~Stack traces for bad input~~ **done:** `ConsoleHelper.Run(...)` wraps `Main` in `bits`, `img`, `download`, `certy`, `unpack`, `hash`, `free` and `tulpn`: one readable line and exit code 1. `CONSOLEUTILS_DEBUG=1` shows the complete exception. Tools that handle errors themselves are not wrapped yet.
4. **Exit codes.** Better, but not checked for every tool.
5. **Tests.** `cross.core.tests` covers the shared code and the overlays of `events` and `known`, and starts `bits`, `chaos`, `consoleutils.update`, `gremlins`, `known`, `recode`, `rmline` and `subnet` as programs. `windows.tests` starts `coffee`, `download`, `events`, `file`, `free`, `hash`, `hekate`, `img`, `kb`, `list`, `locks`, `mk`, `rip`, `tulpn` and `unpack` on Windows. `log`, `seek`, `open`, `google`, `path` and `sudo` have none yet.
6. **Tool-specific copies** of shared code: `rip` (own `FileAndDirectoryFilter`).
7. **Measuring colored text.** Use `AnsiText` from `cross.core` (`VisibleLength`, `PadRightVisible`, `TruncateVisible`, `Strip`) instead of `string.Length`/`PadRight` on strings that went through `.Pastel()`. `list`, `unpack` and `tulpn` still pad before coloring and could use it.
