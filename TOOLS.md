# The tools

What each tool does and how it is called. `<…>` has to be replaced, `[…]` is optional.
Most tools show all options with `--help`. How finished they are is in [STATUS.md](STATUS.md).

**Platform:** *any* also builds and runs on Linux and macOS, *Windows* needs Windows.

**Files:** [chaos](#chaos) · [file](#file) · [gremlins](#gremlins) · [hash](#hash) · [hexe](https://github.com/j-zero/hexe) · [img](#img) · [list](#list) · [locks](#locks) · [mk](#mk) · [open](#open) · [path](#path) · [recode](#recode) · [rip](#rip) · [rmline](#rmline) · [seek](#seek) · [unpack](#unpack)
**Clipboard and notes:** [kb](#kb) · [log](#log)
**Network:** [certy](#certy) · [download](#download) · [google](#google) · [known](#known) · [subnet](#subnet) · [tulpn](#tulpn)
**System:** [coffee](#coffee) · [events](#events) · [free](#free) · [hekate](#hekate) · [sudo](#sudo)
**Numbers and dates:** [bits](#bits) · [d](#d)
**Others:** [consoleutils.update](#consoleutilsupdate)

## bits

Shows everything an input can mean and calculates like a small Mathematica. *Platform: any*

    bits 255
    bits 0xff            # also ff, #ff, 0b11111111, 0o377, 0377
    bits 4GiB            # sizes: kB, KiB, Mbit, ...
    bits "de ad be ef"   # bytes in hex
    bits 2026-12-27      # date, also as unix time and ticks
    bits "1/3 + 1/6"     # calculate
    bits "5 km in mi"    # convert units
    bits "100 GB / (50 Mbit/s)"

| Input | Shows |
|---|---|
| number | decimal, hex, octal, binary, prime factors, size; where it fits also signed, float, character, color, IPv4, permissions, date |
| size, address, date | the same for its number |
| bytes in hex | hex dump, text, number in both byte orders |
| text | length, Rot13, Base64 in both directions, hex |
| formula | the exact result, then its decimal value |

| Option | Meaning |
|---|---|
| `-a`, `--all` | everything a number can mean, also what is not likely |
| `-s`, `--short` | only the result |
| `-x`, `--hex`, `-d`, `--decimal`, `-o`, `--octal`, `-b`, `--binary` | only the result, in this notation: `bits --hex "1 << 20"` |
| `-g`, `--grid` | also the single bits with their numbers |
| `--no-rc` | do not read `~/.bitsrc` |

Without an input it asks for it. There the options are commands with the same names (`all`, `short`, `hex`, ...), and `vars`, `clear`, `help`
and `quit`, `units` shows the units, `units mile` searches them. The tab key completes commands, functions and your own names. Put formulas in quotes, the shell uses characters like `*`, `^` and `<` itself.

The calculator is exact: `0.1 + 0.2` is `3/10`, `sqrt(8)` is `2*sqrt(2)`, numbers can have any length.

| Formula | Meaning |
|---|---|
| `+ - * / ^ !`, `a % b`, `& \| xor ~ << >>` | calculate, also with bits |
| `x = 5`, `f(x) = x^2 + 1`, `%` | variable, own function, the last result |
| `pi e i`, `sin cos tan asin acos atan sinh cosh tanh sqrt cbrt exp ln log log2 log10 abs` | constants and functions, `log(b, x)` to the base b |
| `floor ceil round trunc sign min max mod gcd lcm` | numbers |
| `factorial binomial fibonacci isprime nextprime factors modpow popcount bitlen` | whole numbers |
| `solve(x^2 - x == 1, x)`, `solve({x + y == 3, x - y == 1}, {x, y})` | solve equations |
| `diff(x^3, x)`, `integrate(x^2, x)`, `integrate(x^2, {x, 0, 1})` | derivative, integral, area |
| `simplify expand factor together` | change formulas: `factor(x^2 - 1)` |
| `sum(i^2, {i, 1, 10})`, `product`, `table` | for each i |
| `taylor(sin(x), x, 0, 5)` | series |
| `N(pi)`, `N(pi, 50)` | as a decimal number, with 50 digits |
| `limit(sin(x)/x, x -> 0)`, `limit(f, x -> inf)` | limit |
| `plot(sin(x), {x, 0, 10})`, `plot({sin(x), cos(x)})` | draw functions in the terminal |
| `det({{1, 2}, {3, 4}})`, `inverse transpose dot` | matrices and vectors |
| `mean({1, 2, 4})`, `median stdev variance total sort length` | lists |
| `int8(200)`, `uint32(-1)`, `int(x, 24)` | the value in a fixed size (8, 16, 32, 64 or any other) |
| `rol(x, 3)`, `ror(x, 3, 16)`, `swapbytes reversebits` | rotate, 32 bits if the size is missing, turn around |
| `bits(x, 15..12)`, `fields(x, {4, 4, 8})`, `testbit setbit clearbit togglebit` | single bits |
| `crc32("text")`, `md5 sha1 sha256 sha512`, `sha256(bytes("de ad"))` | checksums of text or bytes |
| `x^2 /. x -> 3`, `if(x > 0, 1, -1)` | insert a value, decide |

The notation of Mathematica also works: `Solve[x^2 == 2, x]`, `Sin[Pi/3]`, `f[x_] := x^2`, `x^3 Sin[x]`.

Equations and integrals without an exact solution are calculated approximately, equations between -100 and 100.

**Units and dates**

| Input | Result |
|---|---|
| `5 km + 300 m` | `5.3 km` |
| `100 km/h in m/s`, `72 °F in °C`, `4 GiB to MB` | converted |
| `100 GB / (50 Mbit/s)` | `16000 s (4 h 26 min 40 s)` |
| `80 kg * 9.81 m/s^2` | `784.8 N` |
| `2026-12-27 + 90 days`, `2026-01-31 + 1 month` | a date |
| `today - 2000-01-01`, `now + 45 min`, `weekday(today)` | days, date with time, 1 (Monday) to 7 |

A unit has to stand behind a number. `20 °C - 5 °C` is a difference of 15 K, and `m` stays a normal name: `solve(2m + 3 == 7)`.

Each unit only knows the formula to its SI base unit, that is enough to convert it into every other. They are in `scripts/bits/units.bits`
beside the program, constants like `speedoflight` in `constants.bits`. Your own ones belong into `~/.bitsrc`.

**Settings:** `~/.bitsrc` (or the file named by `$BITSRC`) contains the same lines that can be typed, and the names of the options:

    # comment
    grid
    unit league = 3 mi
    unit °Re, reaumur = (x*5/4 + 273.15) K    # x is the number
    prefix foo = 12 kg                        # also kfoo, mfoo
    area(r) = pi*r^2
    include more.bits
    history off

The inputs are kept in `~/.bits_history`, `history off` stops this.

## certy

Shows the TLS certificate of a host: names, issuer, key, validity. *Platform: any*

    certy example.org
    certy example.org -p 8443 --chain
    certy example.org --pem > cert.pem

| Option | Meaning |
|---|---|
| `-h`, `--host <name>` | host, can be given without the option |
| `-p`, `--port <n>` | port, 443 if missing |
| `-P`, `--protocol <name>` | `tcp`/`ssl` (default), `http` or `smtp` (STARTTLS, port 25 if missing, no mail is sent) |
| `-c`, `--chain` | the whole chain |
| `-e`, `--extended` | all extensions |
| `--pem` | only the certificate in PEM format |
| `--no-proxy` | ignore the proxy of the system |

## chaos

Sorts, shuffles and de-duplicates the lines of a file or of stdin. *Platform: any*

    chaos --sort --uniq names.txt
    type names.txt | chaos --shuffle

| Option | Meaning |
|---|---|
| `-s`, `--sort` / `-S`, `--sort-ignore-case` | sort |
| `-d`, `--desc` | descending |
| `-u`, `--uniq` / `-U`, `--uniq-ignore-case` | each line only once |
| `--shuffle` | random order |
| `-l`, `--to-lower` / `-L`, `--to-upper` | change the case of the output |
| `-c`, `--count` | number of lines |
| `-e`, `--encoding <name>` | ascii, utf8, utf16, utf16be, utf32, utf7 |

## coffee

Keeps the display on until Enter is pressed, or the computer from sleeping while a command runs. *Platform: Windows*

    coffee
    coffee --topmost --start ping -t 192.168.0.1

| Option | Meaning |
|---|---|
| `-s`, `--start <command> [arguments]` | stay awake while the command runs |
| `--awake` | prevent idling (default) |
| `--no-sleep` | prevent only sleeping, the display may turn off |
| `--topmost`, `--no-topmost` | keep the window in front or not |
| `--use-shell-execute` | start the command through the shell |

## consoleutils.update

Installs the newest release from GitHub, after comparing its SHA-256 checksum. *Platform: Windows*

    consoleutils.update               # check and ask
    consoleutils.update check         # exit code 10 = update available
    consoleutils.update upgrade -y    # install without asking

| Option | Meaning |
|---|---|
| `-y`, `--yes` | do not ask |
| `-f`, `--force` | install even if the version is the same |
| `-q`, `--quiet` | only errors |
| `--repo <owner/name>` | another repository |

It also removes files of earlier releases that the new one no longer has. Files with another content stay, for example a newer `hexe.exe`.

## d

Shows date, time, UTC, Unix time, day and week of the year, Swatch beats and the calendar of the month. It has no options. *Platform: any*

    d

## download

Downloads a file. *Platform: Windows*

    download https://example.org/file.zip
    download https://example.org/file.zip -O other.zip

| Option | Meaning |
|---|---|
| `-O`, `--outfile <file>` | name of the file |
| `--headers` | show the HTTP headers |
| `-t`, `--timeout <n>` | timeout in milliseconds, none if missing |
| `-p`, `--proxy <url>` / `-P`, `--no-proxy` | another proxy or none |

## events

Shows the events of the Windows Event Log as they arrive, and writes them into a log file. *Platform: Windows*

    events -c System Application -l 3
    events -q "*[System[(EventID='15')]]" -L

| Option | Meaning |
|---|---|
| `-c`, `--channel <name> [...]` | channels, all if missing |
| `-l`, `--level <0-5>` | 1 critical, 2 error, 3 warning, 4 info, 5 verbose (default) |
| `-q`, `--query <xpath>` | own query |
| `-F`, `--filter <words>` | only events that contain these words, `-word` must not be there |
| `--view <full\|line>` | the whole text, or one line for each event |
| `--theme <monokai\|terminal>` | the colors of hexe (default), or those of your console |
| `-f`, `--file <file>` | log file, a temporary file if missing |
| `-a`, `--append` / `-o`, `--overwrite` | append, or overwrite without asking |
| `-x`, `--xml` / `-C`, `--colored-log` | save XML, or text with colors |
| `-L`, `--disable-logging` | no log file |
| `--no-rc` | do not read `~/.eventsrc` |

Keys: `O` or F2 opens the settings, `0` to `5` change the level, `P` pauses, `F` switches the log file on and off, `C` clears the screen, Space prints a line.

The settings lie over the lower part of the screen while the events go on above them, and each change can be seen there at once:
level, channels (with a search), filter, query, view, log file and its format, colors. `S` saves them in `~/.eventsrc` (or `$EVENTSRC`) for the next start.
Options of the command line win over this file.

## file

Names the type of a file: description, MIME type, encoding and usual extension. *Platform: Windows*

    file <file>

## free

Shows the load of the CPU and the free space of memory and drives. It has no options. *Platform: Windows*

    free

## google

Opens a Google search in the browser. The words can also come from stdin. *Platform: any*

    google some words

## gremlins

Finds strange and invisible characters in text files, such as zero-width characters or spaces at the end of a line. *Platform: any*

    gremlins file.txt
    gremlins --all --hex file.txt
    gremlins --all --plain --remove-cr --trim-end -o clean.txt file.txt

The marks are the same as in the text mode of [hexe](https://github.com/j-zero/hexe):

| Shown | Meaning |
|---|---|
| `␊` `␍␊` `␍` | line ends: LF, CRLF, CR alone |
| `→` | tab |
| `·` | space at the end of a line |
| `⍽` | non-breaking space |
| `<1b>` `<200b>` `<bom>` | control characters, zero-width and other special characters |
| `<ff>` in red | bytes that are no valid text |
| `<00>×12` | repeated 12 times |

The last line counts the findings and the line ends and names the encoding. It is left out if the output is redirected, unless `--summary` is given.

| Option | Meaning |
|---|---|
| `-a`, `--all` / `-v`, `--invert` | all lines, or only those without findings |
| `-x`, `--hex` / `--dec` | show all findings as numbers, also visible ones like `ä`: `<00e4>` or `<228>` |
| `-I`, `-E`, `-S` | ignore visible characters up to 0xff like `ä`, empty lines, spaces at the end of a line |
| `-W`, `--crlf` / `-L`, `--lf` | expected line end |
| `-r`, `--regex <pattern> [...]` / `-R`, `--regex-only` | also, or only, look for own patterns |
| `-h`, `--head` / `-t`, `--tail`, with `-n <lines>` | only the beginning or the end |
| `-e`, `--encoding <name>` | ascii, latin1, utf8, utf16, utf16be, utf32, utf7 or the number of a code page; recognized without this option |
| `-o`, `--output <file>` / `-A`, `--output-append` | write into a file |
| `-C`, `--remove-cr`, `--trim`, `--trim-start`, `--trim-end` | clean up the output |
| `-p`, `--plain` | the original bytes without marks, numbers and colors |

## hash

Checksum of a file or of stdin. *Platform: Windows*

    hash --sha256 setup.exe
    type file.txt | hash --md5

`--md5`, `--sha1` (default), `--sha256`, `--sha384`, `--sha512`, `--crc32`, `--elf32`. If stdin is redirected, the file name is ignored.

## hekate

Lists, reads, writes and deletes entries of the Windows Credential Manager of the current user. *Platform: Windows*

    hekate list
    hekate read <name> -s
    hekate write <name> -u <user> -p <password>
    hekate delete <name>

| Option | Meaning |
|---|---|
| `-n`, `--name <name>` | name of the entry, can be given without the option |
| `-u`, `--user <name>` | user |
| `-p`, `--password <text>` / `-h`, `--password-hex <hex>` | password |
| `-f`, `--file <file>` | file for input or for `dump` |
| `-s`, `--string` | show as text |

Passwords given as an argument end up in the history of the shell. `dump` shows the passwords of all entries.

## img

Shows an image in the console, scaled to its size. *Platform: Windows*

    img <file>

## kb

The clipboard for the console. *Platform: Windows*

    git diff | kb                # copy the output of a command
    kb get | sort                # use the text of the clipboard
    kb copy *.txt                # copy files, then paste them in the Explorer or with: kb paste
    kb save picture.png          # save an image from the clipboard

| Command | Meaning |
|---|---|
| `show`, `info` | what is on the clipboard, all of its formats |
| `string <text>` | copy text |
| `text`, `html`, `rtf`, `csv`, `image` | copy from a file or stdin, or write the clipboard |
| `get` | write the clipboard to stdout |
| `copy`, `cut`, `paste`, `move` | files and directories, works together with the Explorer |
| `path` | copy the full path of files |
| `load`, `save` | from or into a file, the type depends on the extension, or on the format in `save <format> <file>` |
| `remove` | move files to the recycle bin, with `-f` delete them for good |
| `raw`, `dump` | the data of one or all formats |
| `clear` | empty the clipboard |

`-f` overwrites files, `-q` shows no messages. `kb help` lists everything. The old form `kb force <command>` still works.

## known

Editor for the servers in `~/.ssh/known_hosts`, with a view of the keys in ssh-agent. *Platform: any*

    known                             # the editor
    known list example.com            # also finds hidden (hashed) names, if the name is complete
    known list --names                # only the names, for scripts
    known check example.com host:2222 # does the server still have the same key?
    known remove example.com
    known agent                       # the keys in ssh-agent

| Key in the editor | Meaning |
|---|---|
| `/` | search for a name, fingerprint, key type or comment |
| `Enter` | connect with `ssh`; type `user@` in front of the name if you need another user. Afterwards you are back in the list |
| `E` | change the names of the entry; a hidden name has to be typed once |
| `Del` or `D` | delete the entry |
| `R` | revoke the key (`@revoked`), so ssh never accepts it, or allow it again |
| `K` | ask the server for its keys with `ssh-keyscan` and compare them |
| `X`, `C` | show only entries with a problem, remove the duplicates |
| `A` | keys in ssh-agent and in `~/.ssh`: `Enter` adds or removes one, `ssh-add` asks for its passphrase |
| `U`, `S` | undo, save |
| `Esc` | back, end |

Problems are duplicates, several keys of the same type for a host, DSA keys, RSA keys below 2048 bits and lines that ssh cannot read.

Nothing is written before you save. Comments and lines it does not know stay as they are, also what `ssh` has added in the meantime. The old file is kept as `known_hosts.old`.
A changed key is only accepted after a question: it can also mean that somebody pretends to be the server. `ssh-keyscan` cannot tell the difference, so compare the fingerprint with the administrator. Revoked keys are never accepted.

On Windows the service of ssh-agent is off by default. Start it as administrator with `Set-Service ssh-agent -StartupType Automatic; Start-Service ssh-agent`.

`-f`, `--file` uses another file, `--theme terminal` the colors of your console. Exit code of `check`: 0 the same, 10 changed or revoked, 11 not in the file, 1 error.
The [PowerShell helpers](powershell/README.md) use `known` to complete host names.

## list

Lists files like `ls`, with the options and the look of [eza](https://eza.rocks). *Platform: Windows*

    list -l
    list -la --sort=size C:\Windows
    list -T -L 2 src
    list -l --time-style=relative *.cs

| Option | Meaning |
|---|---|
| `-1`, `--oneline`, `-G`, `--grid`, `-x`, `--across` | one entry per line, grid (default), grid sorted across |
| `-l`, `--long` | table with attributes, size, owner and time |
| `-R`, `--recurse`, `-T`, `--tree`, `-L`, `--level <n>` | with all subdirectories, as a tree, only n levels deep |
| `-a`, `--all` | hidden files and names that start with a dot, too |
| `-d`, `--treat-dirs-as-files`, `-D`, `--only-dirs`, `-f`, `--only-files` | directories themselves, only directories, only files |
| `-I`, `--ignore-glob <patterns>`, `--no-symlinks` | leave out names (`"*.obj\|bin"`) or links |
| `-s`, `--sort <field>`, `-r`, `--reverse` | name, Name, .name, .Name, size, extension, modified, age, accessed, created, type, none; the other way round |
| `--group-directories-first`, `--group-directories-last` | directories first or last |
| `-F`, `--classify`, `--icons`, `--hyperlink`, `--absolute`, `--no-quotes`, `-w`, `--width <n>` | how names are shown |
| `--color <when>` | always, auto, never |
| `-h`, `--header`, `-b`, `--binary`, `-B`, `--bytes` | header line, sizes in Ki/Mi, exact sizes |
| `-m`, `--modified`, `-u`, `--accessed`, `-U`, `--created`, `-t`, `--time <field>` | which times |
| `--time-style <style>` | default, iso, long-iso, full-iso, relative, `"+%d.%m.%Y"` |
| `--no-permissions`, `--no-filesize`, `--no-user`, `--no-time` | leave out columns |
| `--git` | state in git, see below |
| `--git-ignore` | leave out what `.gitignore` excludes |
| `--git-repos`, `--git-repos-no-status` | branch of repositories and `+` for changes, or only the branch |
| `--no-git` | switches the options for git off |

Not in eza:

| Option | Meaning |
|---|---|
| `-i`, `--info`, `--encoding` | file type, .NET version and signature; text encoding |
| `-@`, `--extended`, `--streams` | alternate data streams |
| `--full` | everything there is |
| `list \\server` | the shares of a computer |

Attributes: `d` directory, `l` link, `a` archive, `r` read-only, `W` no permission to write, `h` hidden, `s` system, `x` program,
`!` permissions not readable.

`list -l --git` shows two letters: the first is what was added for the next commit, the second what changed since. `N` new, `M` modified,
`D` deleted, `T` other type, `I` ignored, `U` conflict. A directory shows the state of its content. git does not have to be installed.

## locks

Shows which programs use a file, or a directory and anything in it, so that it cannot be deleted or renamed. *Platform: Windows*

    locks report.docx
    locks C:\projects\old
    locks --kill C:\projects\old

It names the files, open directories and programs whose current directory is there. `-k`, `--kill` ends these programs and asks for each one, `-y`, `--yes` does not ask.
The shell it was started from, services and programs of Windows are never ended. Some programs of other users only show up with administrator rights (`sudo locks ...`).

Exit code: 0 nothing uses it, 10 it is used, 1 error.

## log

A log book for your work, for example for the analysis of an incident: write or paste texts and screenshots, they are saved with their time. At the end it makes a document of them. *Platform: any*

    log                                   # the shell
    log checked the mail gateway          # save a note in the last topic
    log -t case-12 "user opened the mail"
    ipconfig /all | log -t case-12 "config of the client" -
    log export case-12 --title "Phishing on Monday" report.html

### Shell

| Input | Meaning |
|---|---|
| any text | save it as a note in the current topic |
| `Alt+V`, `Ctrl+V` | paste a screenshot, copied image files or text; it can stand in the middle of a note. Windows Terminal keeps `Ctrl+V` for text, so use `Alt+V` for images |
| `Alt+Enter` | a new line |
| `#topic`, `#topic text` | change the topic, save one note there |
| `## heading` | begin a new section of the document |
| `[ ] text` | a task, `:done` checks it |
| `Tab`, `Up` | complete commands, topics and images; earlier input |
| `F2`, `Ctrl+D` | all notes on the full screen, quit |

A pasted text of several lines gets lines with ` ``` ` around it, so columns stay as they are in the document.

### Commands

They work in the shell with `:` in front, and as `log <command>`.

| Command | Meaning |
|---|---|
| `list` | the topics |
| `cat [topic] [filter]` | show the notes; the filter is `today`, `yesterday`, `2026-12-28`, `7d` or `20` for the last 20 |
| `today`, `yesterday`, `search <text>`, `tasks` | notes of all topics |
| `show`, `edit`, `delete`, `done [number]`, `move [number] <topic>` | one note; in the shell the last one without a number |
| `undo` | take back the last changes, only in the shell |
| `image [file] [text]` | add an image file, or the image on the clipboard |
| `iocs [topic]` | IP addresses, URLs, domains, mail addresses, hashes and CVEs in the notes |
| `export [topic] [filter] [file]` | make a document |
| `view` | the full screen |
| `open [number]` | open the folder of the topic, or the image of a note |

If a note begins with a command, write `log -- delete the old server`, or a space in front of `:` and `#` in the shell.

### Document

`export` writes one `.html` file with all images inside, without a file name into the folder of the topic. Print it in the browser for a PDF. A name with `.md` gives Markdown and a folder with the images, `-` writes Markdown to the console.
It has the entries sorted by time, your sections, numbered images with their SHA-256, and a list of the indicators it has found, written like `evil[.]example`. This list is only a help, please check it. `--no-iocs` leaves it out, `--force` replaces a file.
Nothing in the document can be clicked, runs scripts or loads something from the internet.

### Files

The notes are text files in `Documents\LogNote`, a folder for each topic with its images beside it. Notes of older versions still work.
On Linux the clipboard needs `wl-clipboard` (Wayland) or `xclip` (X11).

`~/.logrc` keeps your settings, all of them are also options like `--author`:

    folder = ~/notes
    author = Your name
    language = en          # of the document: en or de
    theme = monokai        # or terminal

## mk

Creates a file with its directories, or sets the time of an existing file to now. A path that ends with `\` creates a directory. *Platform: any*

    mk new\directory\file.txt
    mk new\directory\

It takes one path, without quotes, even if it contains spaces.

## open

Opens a file, a directory or a URL with the default application, without an argument the current directory. *Platform: Windows*

    open report.pdf
    open -w report.pdf        # choose the application

## path

Prints the full path of a file, or of the current directory, and copies it to the clipboard. *Platform: Windows*

    path [file]

## recode

Converts the encoding and the line ends of text files. *Platform: any*

    recode *.txt                      # only show what they have
    recode --to utf8 --lf *.txt
    recode --from 850 --to utf8 old.txt -o new.txt
    type old.txt | recode --to utf8 > new.txt

| Option | Meaning |
|---|---|
| `-t`, `--to <encoding>` | utf8, utf8bom, utf16, utf16be, utf32, latin1, ascii, a name like windows-1252 or the number of a code page |
| `-f`, `--from <encoding>` | encoding of the files, recognized if missing |
| `-L`, `--lf` / `-W`, `--crlf` | line ends |
| `--bom` / `--no-bom` | with or without byte order mark |
| `-o`, `--output <file>` | write into another file, `-` for stdout |
| `-n`, `--dry-run` | only show what would change |
| `--replace` | write `?` for characters that the new encoding does not have, instead of an error |

Files are changed in place, but only completely: with invalid bytes, characters that the new encoding does not have, or no text at all, a file stays as it is.
Old 8-bit encodings can only be guessed. Then a piece of the text is shown, so you can see if the guess is right.

## rip

Moves files and directories to the recycle bin instead of deleting them. *Platform: Windows*

    rip old.txt *.tmp

`-q` shows no messages. The exit code is 1 if something could not be moved.

## rmline

Deletes lines from a file, for example the one that `ssh` complains about. Encoding and line ends are kept. *Platform: any*

    rmline ~/.ssh/known_hosts:125
    rmline notes.txt:3 notes.txt:7

## seek

Finds files with the index of Windows Search, `*` is a wildcard. *Platform: Windows*

    seek -r *.docx
    seek *report* -d C:\Users

`-r` includes subdirectories, `-d <directory>` sets where to look (default: the current directory). Only indexed places are found.

## subnet

Calculates networks: mask, hosts, broadcast, the networks before and after. *Platform: any*

    subnet 192.168.0.1/24
    subnet 192.168.0.1 255.255.255.0
    subnet 192.168.0.1 500        # room for 500 hosts
    subnet 500
    subnet /24

## sudo

Starts a program as administrator, after the question of Windows (UAC). *Platform: Windows*

    sudo notepad C:\Windows\System32\drivers\etc\hosts

## tulpn

Lists the TCP ports that are listened on, with the command lines of the processes. It has no options. *Platform: Windows*

    tulpn

## unpack

Lists and extracts archives: 7z, zip, rar, tar (also gz, bz2, xz, zst), arj, iso (also UDF), single gz/bz2/xz/zst files, and with the `tar.exe` of Windows cab and more. *Platform: Windows*

    unpack list archive.7z
    unpack extract archive.7z -o target

`-o`, `--outdir <directory>` is the current directory if missing, `-O`, `--overwrite` replaces existing files, `-v` shows more,
`-p`, `--password <password>` opens encrypted archives. Links in an archive are not created.
