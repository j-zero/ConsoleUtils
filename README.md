# ConsoleUtils

Collection of small console utilities for Windows (.NET 10). Some may not work, or not work for you.

* [TOOLS.md](TOOLS.md) – what each tool does, with options and examples
* [INVENTORY.md](INVENTORY.md) – all projects, libraries, dependencies and technical debt
* [STATUS.md](STATUS.md) – how finished each tool is and what is left to do

## Install

Download `ConsoleUtils.zip` from the [latest release](https://github.com/j-zero/ConsoleUtils/releases/latest), unpack it and add the folder to your `PATH`.
Each tool is a single `.exe`, you can also take only the ones you need.
Releases after v0.14.0 need the [.NET 10 runtime](https://dotnet.microsoft.com/download/dotnet/10.0) (Desktop Runtime).

## Build

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
cd ConsoleUtils
dotnet build ConsoleUtils.sln --configuration Release -p:Platform=x64
dotnet msbuild publish/publish.proj -t:Publish    # optional: one exe for each tool, in publish\
```

All executables end up in `bin\` in the repository root. Add that folder to your `PATH`.
The PowerShell helpers in [`powershell/`](powershell/README.md) can be loaded from your `$PROFILE`.

## Updating

`consoleutils.update` installs the newest release from GitHub:

```powershell
consoleutils.update            # check and ask
consoleutils.update check      # only check, exit code 10 = update available (for scripts)
consoleutils.update upgrade -y # install without asking
```

The download is verified with its SHA-256 checksum, files that are in use are renamed and replaced, and everything is
restored if the update fails. Programs and files of earlier releases that no longer exist are removed, but only if their
checksum shows that they are from ConsoleUtils. After the update from v0.14.0 or older start `consoleutils.update` once more for this. See `consoleutils.update help`.

## Releases

A release is made from `main` with a tag. The GitHub workflow builds, tests and publishes
`ConsoleUtils.zip`, `ConsoleUtils.zip.sha256` and `VERSION`:

```powershell
.\release.ps1 0.15.0          # checks, builds, tests and creates the tag v0.15.0
.\release.ps1 0.15.0 -Push    # ... and pushes branch and tag, which starts the release build
```

## Tools

| Tool | Description |
|---|---|
| [`bits`](TOOLS.md#bits) | show what a number or text can mean, calculator for formulas, units and dates |
| [`certy`](TOOLS.md#certy) | show the TLS certificate (and chain) of a host |
| [`chaos`](TOOLS.md#chaos) | shuffle, sort and de-duplicate lines of text |
| [`coffee`](TOOLS.md#coffee) | keep the system awake, optionally while running a command |
| [`consoleutils.update`](TOOLS.md#consoleutilsupdate) | update ConsoleUtils from the latest GitHub release |
| [`d`](TOOLS.md#d) | date, time, week number, Unix time and a calendar |
| [`download`](TOOLS.md#download) | download a URL, optionally show headers |
| [`events`](TOOLS.md#events) | watch the Windows Event Log live and write it into a file |
| [`file`](TOOLS.md#file) | identify file types (magic, MIME type, encoding) |
| [`free`](TOOLS.md#free) | CPU, RAM and drive usage |
| [`google`](TOOLS.md#google) | google from the command line |
| [`gremlins`](TOOLS.md#gremlins) | show strange characters in text files |
| [`hash`](TOOLS.md#hash) | checksums and hashes (CRC, MD5, SHA, …) |
| [`hekate`](TOOLS.md#hekate) | Windows Credential Manager utility |
| [`hexe`](https://github.com/j-zero/hexe) | hex viewer and editor, moved into its own repository |
| [`img`](TOOLS.md#img) | show an image in the console |
| [`kb`](TOOLS.md#kb) | clipboard for the console: text, html, rtf, csv, images, files, raw formats |
| [`known`](TOOLS.md#known) | editor for the servers in `known_hosts`, keys in ssh-agent |
| [`list`](TOOLS.md#list) | `ls`-like file listing |
| [`locks`](TOOLS.md#locks) | show which programs use a file or directory |
| [`log`](TOOLS.md#log) | log book for texts and screenshots with their time, makes a document of them |
| [`mk`](TOOLS.md#mk) | create files (`touch`) |
| [`open`](TOOLS.md#open) | open a file/folder/URL with the default application |
| [`path`](TOOLS.md#path) | print the full path and copy it to the clipboard |
| [`recode`](TOOLS.md#recode) | convert encoding and line ends of text files |
| [`rip`](TOOLS.md#rip) | put files in the recycle bin instead of deleting them |
| [`rmline`](TOOLS.md#rmline) | delete a line from a file: `rmline file.ext:LINE` |
| [`seek`](TOOLS.md#seek) | search files with Windows Search |
| [`subnet`](TOOLS.md#subnet) | simple subnet calculator |
| [`sudo`](TOOLS.md#sudo) | run a command elevated |
| [`tulpn`](TOOLS.md#tulpn) | list listening TCP ports and their processes |
| [`unpack`](TOOLS.md#unpack) | list and extract archives |

### Colors

The tools use the 16 colors of the terminal, so they look like the color theme of your console. Only `events`, the editor of `known` and the full screen of `log` start with Monokai like `hexe`, `--theme terminal` changes that. Files and pipes get no colors.
`NO_COLOR=1` switches colors off, `FORCE_COLOR=1` switches them on for pipes, too.

## License

[MIT](LICENSE). Some parts are by others and have their own licenses.
They are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
