<#
Takes the pictures of the website again with invented mails. The interface is German only, so one set serves both languages.
pwsh docs\website\screenshots.ps1 -Exe <folder>\AnWa-IMAP-Archiver.exe
#>
param([Parameter(Mandatory)][string]$Exe, [string]$Work = "$PSScriptRoot\..\..\dist\website\work")
. "$PSScriptRoot\..\videos\program.ps1"

try {
    Start-Program 'Light'
    Initialize-Archive
    Select-Folder 'INBOX'
    Select-Row 'MailGrid' 'Jahresabrechnung Strom'
    Start-Sleep 3
    Save-Still 'main'

    Open-Window 'Regeln' 'Regeln' -Large
    Select-Tab 'Grafisch'
    Invoke-Labelled 'Alles zeigen'
    Save-Still 'rules' 'Regeln'
    Start-DryRun
    Select-Row 'MailGrid' 'Jahresabrechnung Strom' 'Regeln'
    Save-Still 'dry-run' 'Regeln'
    Close-Window 'Regeln'

    Open-Window 'Server aufräumen…' 'Server aufräumen' -Large
    Invoke-Labelled 'Vorschau laden'
    Start-Sleep 4
    Save-Still 'cleanup' 'Server aufräumen'
    Close-Window 'Server aufräumen'

    Open-Window 'Ordnerstruktur' 'Ordnerstruktur' -Large
    Select-Item 'Abgleichen mit' 'Privat'
    Start-Sleep 3
    Save-Still 'structure' 'Ordnerstruktur'
    Close-Window 'Ordnerstruktur'

    Show-Archive
    Select-Folder 'Alle Ordner'
    Set-Search 'Ferienhaus'
    Select-Row 'MailGrid' 'Buchung Ferienhaus am See'
    Start-Sleep 2
    Save-Still 'search'
}
finally { Stop-Program }
try {
    Start-Program 'Dark'
    Initialize-Archive
    Select-Folder 'INBOX'
    Select-Row 'MailGrid' 'Jahresabrechnung Strom'
    Start-Sleep 3
    Save-Still 'dark'
}
finally { Stop-Program }
foreach ($name in 'main', 'search', 'rules', 'dry-run', 'cleanup', 'structure', 'dark') { Copy-Item "$Work\clips\$name\0000.png" "$PSScriptRoot\screenshots\$name.png" }
