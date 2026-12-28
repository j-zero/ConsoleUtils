# Completion and helpers for ssh. The hosts come from known_hosts (read by the tool "known" if it is in the PATH),
# ~/.ssh/config and the bookmarks. Works with Windows PowerShell 5.1 and PowerShell 7.

function _Get-SSH-Directory {
    Join-Path ([Environment]::GetFolderPath('UserProfile')) '.ssh'
}

# the names behind "Host" in a config file, also in the files it includes, without patterns
function _Get-SSH-Host([string]$sshConfigPath, [int]$depth = 0) {
    if ($depth -gt 16 -or !(Test-Path -LiteralPath $sshConfigPath -PathType Leaf)) { return }
    foreach ($line in Get-Content -LiteralPath $sshConfigPath) {
        if ($line -match '^\s*Include[\s=]+(?<files>.+?)\s*$') {
            foreach ($file in [regex]::Matches($Matches.files, '"([^"]+)"|(\S+)')) {
                $path = $file.Value.Trim('"')
                if ($path -match '^~[\\/]') { $path = Join-Path ([Environment]::GetFolderPath('UserProfile')) $path.Substring(2) }
                elseif (![IO.Path]::IsPathRooted($path)) { $path = Join-Path (_Get-SSH-Directory) $path }
                Get-ChildItem -Path $path -File -ErrorAction SilentlyContinue | ForEach-Object { _Get-SSH-Host $_.FullName ($depth + 1) }
            }
        }
        elseif ($line -match '^\s*Host[\s=]+(?<names>.+?)\s*$') {
            $Matches.names -split '\s+' | ForEach-Object { $_.Trim('"') } | Where-Object { $_ -and $_ -notmatch '[*?!]' }
        }
    }
}

function Get-SSH-Hosts {
    _Get-SSH-Host (Join-Path (_Get-SSH-Directory) 'config') | Sort-Object -Unique
}

# the names in known_hosts as they are written there: host, 192.0.2.7 or [host]:2222
function ssh-find-known-host([string]$needle) {
    if (Get-Command known -CommandType Application -ErrorAction SilentlyContinue) {
        $names = known list --names
    }
    else {
        $path = Join-Path (_Get-SSH-Directory) 'known_hosts'
        if (!(Test-Path -LiteralPath $path)) { return }
        # hidden names start with |, revoked keys and authorities with @
        $names = Get-Content -LiteralPath $path `
            | Where-Object { $_ -match '^\s*[^\s#@|]' } `
            | ForEach-Object { $_.Trim().Split(' ')[0].Split(',') } `
            | Where-Object { $_ -and $_ -notmatch '[*?!]' }
    }
    $names | Sort-Object -Unique | Where-Object { $_.TrimStart('[').StartsWith($needle.TrimStart('['), [StringComparison]::OrdinalIgnoreCase) }
}

function _Get-SSH-Bookmark {
    $path = "$env:LOCALAPPDATA/.ssh_bookmarks"
    if (Test-Path -LiteralPath $path) { Get-Content -LiteralPath $path | Where-Object { $_ } }
}

function ssh-save-bookmark([string]$server) {
    if ($server -and @(_Get-SSH-Bookmark) -notcontains $server) {
        Add-Content -LiteralPath "$env:LOCALAPPDATA/.ssh_bookmarks" -Value $server
    }
}

# All hosts that start with the text, also as user@text. Hosts with another port are addresses like ssh://user@host:2222.
function ssh-find-bookmark([string]$needle, [string]$scheme = 'ssh') {
    $user = ''
    $text = $needle -replace '^(ssh|scp|sftp)://', ''
    if ($text -match '^(?<user>[^@]*@)(?<host>.*)$') {
        $user = $Matches.user
        $text = $Matches.host
    }

    $hosts = @(ssh-find-known-host $text) + @(Get-SSH-Hosts)
    foreach ($bookmark in _Get-SSH-Bookmark) {
        if ($bookmark -notmatch '@') { $hosts += $bookmark }
        elseif ($user -and $bookmark.StartsWith($user)) { $hosts += $bookmark.Substring($user.Length) }
        elseif (!$user -and ($bookmark -split '@')[-1].StartsWith($text, [StringComparison]::OrdinalIgnoreCase)) { $bookmark }
    }

    $hosts | Where-Object { $_ -and $_.TrimStart('[').StartsWith($text.TrimStart('['), [StringComparison]::OrdinalIgnoreCase) } | Sort-Object -Unique | ForEach-Object {
        if ($_ -match '^\[(?<host>[^\]]+)\]:(?<port>\d+)$') {
            $name = $Matches.host
            $port = $Matches.port
            if ($name.Contains(':')) { $name = "[$name]" } # IPv6
            "${scheme}://$user${name}:$port"
        }
        else { "$user$_" }
    }
}

function ssh-copy-id([string]$pubkey, [string]$server) {
    Get-Content (Join-Path (_Get-SSH-Directory) $pubkey) | ssh $server "mkdir ~/.ssh/ > /dev/null 2>&1; chmod 700 ~/.ssh; touch ~/.ssh/authorized_keys; chmod 600 ~/.ssh/authorized_keys; cat >> ~/.ssh/authorized_keys"
}

Register-ArgumentCompleter -CommandName ssh,scp,sftp -Native -ScriptBlock {
    param($wordToComplete, $commandAst, $cursorPosition)
    if ("$wordToComplete".StartsWith('-')) { return }
    $scheme = [IO.Path]::GetFileNameWithoutExtension($commandAst.GetCommandName())
    ssh-find-bookmark "$wordToComplete" $scheme
}

Register-ArgumentCompleter -CommandName 'ssh-copy-id' -ParameterName 'pubkey' -ScriptBlock {
    param($commandName, $parameterName, $wordToComplete, $commandAst, $fakeBoundParameter)
    Get-ChildItem -Path (Join-Path (_Get-SSH-Directory) "$wordToComplete*.pub") | Select-Object -ExpandProperty Name
}

Register-ArgumentCompleter -CommandName 'ssh-copy-id' -ParameterName 'server' -ScriptBlock {
    param($commandName, $parameterName, $wordToComplete, $commandAst, $fakeBoundParameter)
    ssh-find-bookmark "$wordToComplete"
}
