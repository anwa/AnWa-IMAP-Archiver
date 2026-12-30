<#
Captures the views of the introduction film with invented mails, in the dark theme.
pwsh docs\videos\intro\record.ps1 -Exe <folder>\AnWa-IMAP-Archiver.exe
#>
param([Parameter(Mandatory)][string]$Exe, [string]$Work = "$PSScriptRoot\..\..\..\dist\videos\work\intro")
. "$PSScriptRoot\..\program.ps1"

try {
    Start-Program 'Dark'
    Initialize-Archive
    Select-Folder 'INBOX'
    Select-Row 'MailGrid' 'Jahresabrechnung Strom'
    Start-Sleep 3
    Save-Still 'mail'

    # The advanced filter with a saved filter of its own
    Set-Check (Find-Element 'Erweiterter Filter' 'Button') $true
    Select-Item 'Filter oder Regel' 'Rechnungen mit Anhang'
    Start-Sleep 2
    Save-Still 'filter'
    Set-Check (Find-Element 'Erweiterter Filter' 'Button') $false

    Open-Window 'Regeln' 'Regeln' -Large
    Select-Tab 'Formular'; Save-Still 'form' 'Regeln'
    Select-Tab 'Code'; Save-Still 'code' 'Regeln'
    Select-Tab 'Grafisch'; Invoke-Labelled 'Alles zeigen'; Save-Still 'rules' 'Regeln'
    Start-DryRun
    Select-Row 'MailGrid' 'Jahresabrechnung Strom' 'Regeln'
    Save-Still 'dry-run' 'Regeln'
    Close-Window 'Regeln'

    Open-Window 'Ordnerstruktur' 'Ordnerstruktur' -Large
    Select-Item 'Abgleichen mit' 'Privat'
    Start-Sleep 3
    Save-Still 'structure' 'Ordnerstruktur'
    Close-Window 'Ordnerstruktur'

    Open-Window 'Server aufräumen…' 'Server aufräumen' -Large
    Invoke-Labelled 'Vorschau laden'
    Start-Sleep 4
    Save-Still 'cleanup' 'Server aufräumen'
    Close-Window 'Server aufräumen'

    # Only the dialog is shown; it is never started, because it would close the Thunderbird of the user.
    Open-Window 'Thunderbird aufräumen' 'Thunderbird aufräumen'
    Save-Still 'thunderbird' 'Thunderbird aufräumen'
    Close-Window 'Thunderbird aufräumen'

    Set-Mail 'Fotos vom Sommerfest'
    Set-Mail 'Rechnung Gartenmöbel'
    Open-Window 'Verschieben…' 'Auf dem Server verschieben'
    Select-Item 'Zielkonto' 'Verein'
    Start-Sleep 1
    Select-Row 'FolderList' 'Mitglieder' 'Auf dem Server verschieben'
    Save-Still 'move' 'Auf dem Server verschieben'
    Close-Window 'Auf dem Server verschieben'

    Open-Window 'Archivieren…' 'Mails archivieren'
    Save-Still 'archive' 'Mails archivieren'
    (Get-Pattern (Find-Id 'StartButton' 'Mails archivieren') Invoke).Invoke()
    Start-Sleep 4
    Save-Still 'result'
    Invoke-Labelled 'Meldung ausblenden'

    Show-Archive
    Select-Folder 'Alle Ordner'
    Set-Search 'Ferienhaus'
    Select-Row 'MailGrid' 'Buchung Ferienhaus am See'
    Start-Sleep 2
    Save-Still 'search'

    Invoke-Labelled 'Handbuch'
    (Get-Pattern (Find-Window 'Handbuch') Transform).Resize(1440, 900)
    Select-Row 'TopicList' 'Mails archivieren' 'Handbuch'
    Save-Still 'manual' 'Handbuch'
    Close-Window 'Handbuch'

    # Dark, then like Windows, then light
    Invoke-Labelled 'Design'
    Start-Sleep 1
    Invoke-Labelled 'Design'
    Start-Sleep 1
    Save-Still 'light'
}
finally { Stop-Program }
