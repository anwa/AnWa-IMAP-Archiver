<#
.SYNOPSIS
    Lets Thunderbird rebuild its local copy of an IMAP account from the server.
.DESCRIPTION
    Moves the local cache of the chosen account aside (nothing is deleted) and keeps the message
    filters. At the next start Thunderbird loads the folders and mails from the server again.
    "Local Folders", passwords and account settings are not touched. The server is not contacted.
#>
[CmdletBinding()]
param(
    [string]$ThunderbirdRoot = (Join-Path $env:APPDATA 'Thunderbird'),
    # Numbers of the accounts, separated by commas; asked for when missing.
    [string]$Account
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 3.0

function Get-ImapAccount([string]$ProfilePath) {
    $prefsPath = Join-Path $ProfilePath 'prefs.js'
    if (-not (Test-Path -LiteralPath $prefsPath)) { return }
    $servers = @{}
    foreach ($line in [IO.File]::ReadAllLines($prefsPath)) {
        if ($line -match '^user_pref\("mail\.server\.(server\d+)\.(type|directory-rel|userName|name)", "(.*)"\);$') {
            if (-not $servers.ContainsKey($Matches[1])) { $servers[$Matches[1]] = @{} }
            $servers[$Matches[1]][$Matches[2]] = $Matches[3]
        }
    }
    foreach ($key in $servers.Keys | Sort-Object) {
        $server = $servers[$key]
        # Only a plain folder directly below ImapMail is accepted.
        if ($server['type'] -ne 'imap' -or "$($server['directory-rel'])" -notmatch '^\[ProfD\]ImapMail/([^/\\]+)$') { continue }
        $folder = $Matches[1]
        if ($folder -in '.', '..') { continue }
        $cache = Join-Path (Join-Path $ProfilePath 'ImapMail') $folder
        if (-not (Test-Path -LiteralPath $cache -PathType Container)) { continue }
        $label = if ($server['name']) { $server['name'] } elseif ($server['userName']) { $server['userName'] } else { $folder }
        [pscustomobject]@{ Label = $label; Folder = $folder; Cache = $cache; ProfilePath = $ProfilePath }
    }
}

function Test-ProfileInUse([string]$ProfilePath) {
    $lock = Join-Path $ProfilePath 'parent.lock'
    if (-not (Test-Path -LiteralPath $lock)) { return $false }
    try { [IO.File]::Open($lock, 'Open', 'ReadWrite', 'None').Dispose(); return $false } catch { return $true }
}

$isDefaultRoot = -not $PSBoundParameters.ContainsKey('ThunderbirdRoot')
if ($isDefaultRoot -and (Get-Process -Name thunderbird -ErrorAction SilentlyContinue)) {
    Write-Host 'Thunderbird läuft noch. Bitte ganz beenden und das Skript neu starten. Es wurde nichts geändert.' -ForegroundColor Yellow
    exit 1
}

$profiles = Join-Path $ThunderbirdRoot 'Profiles'
$accounts = @(if (Test-Path -LiteralPath $profiles) { Get-ChildItem -LiteralPath $profiles -Directory | ForEach-Object { Get-ImapAccount $_.FullName } })
if ($accounts.Count -eq 0) {
    Write-Host 'Kein IMAP-Konto in Thunderbird gefunden.' -ForegroundColor Yellow
    exit 1
}

Write-Host 'IMAP-Konten in Thunderbird:'
for ($i = 0; $i -lt $accounts.Count; $i++) {
    $size = (Get-ChildItem -LiteralPath $accounts[$i].Cache -Recurse -File -Force | Measure-Object Length -Sum).Sum
    Write-Host ('  {0}  {1}  ({2:N1} GB lokal)' -f ($i + 1), $accounts[$i].Label, ($size / 1GB))
}
if (-not $Account) { $Account = Read-Host 'Welche Konten neu laden? (z. B. 1 oder 1,2; leer = Abbruch)' }
$numbers = @($Account -split '[,\s]+' | Where-Object { $_ } | Select-Object -Unique)
if ($numbers.Count -eq 0) { Write-Host 'Abgebrochen. Es wurde nichts geändert.'; exit 0 }
foreach ($number in $numbers) {
    if ($number -notmatch '^\d{1,4}$' -or [int]$number -lt 1 -or [int]$number -gt $accounts.Count) {
        Write-Host "Ungültige Auswahl: $number. Es wurde nichts geändert." -ForegroundColor Yellow
        exit 1
    }
}
$chosen = @($numbers | ForEach-Object { $accounts[[int]$_ - 1] })
foreach ($item in $chosen) {
    if (Test-ProfileInUse $item.ProfilePath) {
        Write-Host 'Thunderbird läuft noch. Bitte ganz beenden. Es wurde nichts geändert.' -ForegroundColor Yellow
        exit 1
    }
}

$stamp = Get-Date -Format 'yyyy-MM-dd_HHmmss'
foreach ($group in $chosen | Group-Object ProfilePath) {
    $backup = Join-Path $group.Name "ImapMail-Sicherung_$stamp"
    New-Item -ItemType Directory -Path $backup | Out-Null
    foreach ($item in $group.Group) {
        $saved = Join-Path $backup $item.Folder
        # A rename on the same drive: it succeeds completely or changes nothing.
        [IO.Directory]::Move($item.Cache, $saved)
        New-Item -ItemType Directory -Path $item.Cache | Out-Null
        $filters = Join-Path $saved 'msgFilterRules.dat'
        if (Test-Path -LiteralPath $filters) { Copy-Item -LiteralPath $filters -Destination $item.Cache }
        $summary = "$($item.Cache).msf"
        if (Test-Path -LiteralPath $summary) { Move-Item -LiteralPath $summary -Destination $backup }
        Write-Host "Zurückgesetzt: $($item.Label)" -ForegroundColor Green
    }
    # Cached folder list of the profile; Thunderbird creates it again.
    $folderCache = Join-Path $group.Name 'folderCache.json'
    if (Test-Path -LiteralPath $folderCache) { Move-Item -LiteralPath $folderCache -Destination $backup }
    Write-Host "Alter Stand liegt in: $backup"
}
Write-Host 'Fertig. Jetzt Thunderbird starten; es lädt die Ordner neu vom Server.'
