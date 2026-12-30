# Shared by the recording scripts of the website and the introduction film: starts AnWa-IMAP-Archiver with invented mails and drives it.
# Needs $Exe and $Work of the calling script. The accounts, settings and archive of the user are not touched: ANWA_IMAP_ARCHIVER_DATA and
# ThunderbirdDirectory name folders below $Work, and both mailboxes are served by docs\videos\demo on the loopback interface.
. "$PSScriptRoot\..\..\..\video-kit\capture.ps1"

# The archive gets a drive letter of its own, so that no picture shows a real path. Stop-Program removes it again.
$drive = 'M:'
$archive = "$drive\Mailarchiv"

function Start-Program([string]$theme) {
    if (Test-Path "$drive\") { throw "The drive $drive is in use." }
    dotnet build "$PSScriptRoot\demo" --nologo -v q -clp:ErrorsOnly
    if ($LASTEXITCODE) { throw 'The demo server was not built.' }
    $script:root = [IO.Path]::GetFullPath("$Work\demo")
    Remove-Item $script:root -Recurse -Force -ErrorAction SilentlyContinue
    $null = New-Item -ItemType Directory -Force "$script:root\share\Mailarchiv"
    subst $drive "$script:root\share"
    $server = "$PSScriptRoot\demo\bin\Debug\net11.0-windows\DemoMailbox.exe"
    $script:server = Start-Process $server -ArgumentList "`"$script:root`"", $theme, $archive -WindowStyle Hidden -PassThru
    foreach ($try in 1..100) { if (Test-Path "$script:root\ready") { break }; Start-Sleep -Milliseconds 200 }
    if (!(Test-Path "$script:root\ready")) { throw 'The demo server did not start.' }
    $env:ANWA_IMAP_ARCHIVER_DATA = "$script:root\data"
    $env:ThunderbirdDirectory = "$script:root\thunderbird"
    try { Start-Recording -Exe $Exe -Work $Work -MainTitle 'AnWa-IMAP-Archiver' } finally { Remove-Item Env:ANWA_IMAP_ARCHIVER_DATA, Env:ThunderbirdDirectory }
    # The window answers before its content is there, so it is looked up again until the account list is filled.
    foreach ($try in 1..60) {
        Start-Sleep -Milliseconds 500
        $script:main = Find-Window 'AnWa-IMAP-Archiver'
        $list = $script:main.FindFirst($script:Inside, (Get-Condition $script:AE::AutomationIdProperty 'AccountList'))
        if ($list -and $list.FindAll([Windows.Automation.TreeScope]::Children, [Windows.Automation.Condition]::TrueCondition).Count -ge 3) { Start-Sleep 3; return }
    }
    throw 'The accounts did not appear.'
}

function Stop-Program {
    try { if ($script:app) { Stop-Recording } }
    finally {
        if ($script:server) {
            Set-Content "$script:root\stop" ''
            if (!$script:server.WaitForExit(5000)) { Write-Warning 'The demo server did not end. Remove the test passwords of the accounts 00000015-… in the Credential Manager.' }
            subst $drive /D
        }
    }
}

# Element by its x:Name, for elements without a name of their own.
function Find-Id([string]$id, [string]$title) {
    foreach ($try in 1..25) {
        $e = (Get-Captured $title).FindFirst($script:Inside, (Get-Condition $script:AE::AutomationIdProperty $id))
        if ($e) { return $e }
        Start-Sleep -Milliseconds 200
    }
    throw "Element missing: $id"
}

function Select-Account([string]$name) { Select-Row 'AccountList' $name; Start-Sleep 2 }
function Select-Folder([string]$name) { Select-Row 'FolderList' $name; Start-Sleep 2 }

# Row of a list or table whose texts contain $text.
function Get-Row([string]$list, [string]$text, [string]$title) {
    foreach ($try in 1..25) {
        foreach ($row in (Find-Id $list $title).FindAll([Windows.Automation.TreeScope]::Children, [Windows.Automation.Condition]::TrueCondition)) {
            if ($row.Current.Name -eq $text) { return $row }
            foreach ($t in $row.FindAll($script:Inside, [Windows.Automation.Condition]::TrueCondition)) { if ($t.Current.Name -eq $text) { return $row } }
        }
        Start-Sleep -Milliseconds 200
    }
    throw "Row missing: $list $text"
}

function Select-Row([string]$list, [string]$text, [string]$title) { (Get-Pattern (Get-Row $list $text $title) SelectionItem).Select(); Start-Sleep -Milliseconds 700 }
function Set-Check($element, [bool]$on) { $p = Get-Pattern $element Toggle; if (($p.Current.ToggleState -eq 'On') -ne $on) { $p.Toggle() }; Start-Sleep -Milliseconds 400 }
function Set-Mail([string]$subject, [bool]$on = $true) { Set-Check ((Get-Row 'MailGrid' $subject).FindFirst($script:Inside, (Get-Condition $script:AE::NameProperty 'Mail auswählen'))) $on }
function Set-Search([string]$text) { (Get-Pattern (Find-Id 'SearchBox') Value).SetValue($text); Start-Sleep 2 }
function Close-Window([string]$title) { (Get-Pattern (Find-Window $title) Window).Close(); Start-Sleep 1 }

# Presses a button by its name or by the text in it. It works in the background, because a dialog would block the script.
function Invoke-Labelled([string]$name) {
    $e = Find-Element $name
    while ($e -and $e.Current.ClassName -ne 'Button') { $e = [Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($e) }
    if (!$e) { throw "No button: $name" }
    $null = Start-ThreadJob { param($b) $b.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke() } -ArgumentList $e
    Start-Sleep -Milliseconds 700
}

# Opens a window with the button in the main window and gives it the size of the picture.
function Open-Window([string]$button, [string]$title, [switch]$Large) {
    Invoke-Labelled $button
    $window = Find-Window $title
    if ($Large) { (Get-Pattern $window Transform).Resize(1440, 900) }
    Start-Sleep 1
}

# Changes from the server to the archive.
function Show-Archive { (Get-Pattern (Find-Element 'Archiv' 'RadioButton') SelectionItem).Select(); Start-Sleep 2 }

# Copies the whole account into the archive; nothing is deleted on the demo server. Afterwards new mails arrive there.
function Initialize-Archive {
    Select-Account 'Privat'
    Open-Window 'Konto archivieren' 'Mails archivieren'
    Set-Check (Find-Id 'DeleteBox' 'Mails archivieren') $false
    (Get-Pattern (Find-Id 'StartButton' 'Mails archivieren') Invoke).Invoke()
    foreach ($try in 1..150) {
        Start-Sleep -Milliseconds 400
        if ((Get-Content "$script:root\data\accounts.json" -Raw) -match '"LastRunText": "\d+ Mails') { break }
    }
    Start-Sleep 1
    Invoke-Labelled 'Meldung ausblenden'
    Set-Content "$script:root\add" ''
    Start-Sleep 1
    Invoke-Labelled 'Neu laden'
    Start-Sleep 3
}

function Start-DryRun {
    Select-Tab 'Probelauf'
    Select-Item 'Mails aus' '^Privat'
    (Get-Pattern (Find-Id 'PlanButton' 'Regeln') Invoke).Invoke()
    foreach ($try in 1..60) { Start-Sleep -Milliseconds 500; if ((Find-Id 'StateText' 'Regeln').Current.Name -match 'geprüft') { break } }
    Start-Sleep 1
}
