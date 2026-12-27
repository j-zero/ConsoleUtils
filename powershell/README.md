# PowerShell helpers

Small helpers for the PowerShell profile. Load them all with one line in your `$PROFILE` (create the file if it does not exist):

```powershell
. "[PATH TO THIS FOLDER]\autostart.ps1"
```

`autostart.ps1` sets the execution policy of the current user to `Bypass`, so scripts run without a question. Remove its first line if you do not want that.

| Command | Meaning |
|---|---|
| Tab | opens a menu with the completions |
| `ls` | is replaced by `list` if that is in the `PATH` |
| `mkd <directory>` | create a directory and change into it |
| `rdp <server>` | open a remote desktop connection |
| `killall <process>` | stop all processes with this name |
| `… \| grep <pattern>` | filter the output of a command |
| `commit <message>` | `git commit -a -m` with all words as the message |
| `which <command>` | show where a command is |

`autostart.ps1` also loads `profile-snippet-sshtools.ps1`. It completes host names from `~/.ssh/known_hosts` for `ssh`, `scp` and `sftp`, and adds:

| Command | Meaning |
|---|---|
| `ssh-copy-id <public key> <server>` | allow the login with this key on a server |
| `Get-SSH-Hosts` | list the hosts in `~/.ssh/config` |
| `ssh-find-bookmark <text>` | find a host in `known_hosts`, also as `user@text` |
| `ssh-save-bookmark <server>` | write a server into `%LOCALAPPDATA%\.ssh_bookmarks`, which is not used by the completion yet |

`check_updates.ps1` asks `consoleutils.update` for a new release:

```powershell
. .\check_updates.ps1
if (Test-ConsoleUtilsUpdate) { consoleutils.update upgrade }
```
