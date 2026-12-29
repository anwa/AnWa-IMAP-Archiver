# AnWa-IMAP-Archiver

[English](README.md) | **Deutsch**

Windows-Programm, das die Postfächer beliebig vieler IMAP-Konten zeigt und ihre Mails in ein lokales, durchsuchbares Archiv verschiebt oder kopiert. Die Oberfläche ist deutsch.

Das [Handbuch](docs/manual/manual.de.md) erklärt alle Funktionen Schritt für Schritt und nennt, was wann gelöscht wird.

## Funktionen

- **Beliebig viele Konten**, einzeln oder alle zusammen archiviert. Ein Konto mit Fehlern hält die anderen nicht auf.
- **Ansicht des Postfachs** auf dem Server: Ordner und Mails mit ihrer Größe einschließlich Anhängen. Lesen markiert eine Mail nicht als gelesen.
- **Kontoübersicht** mit der Zahl der Ordner und Mails und der Größe jedes Postfachs und ihrer Summe. Die Postfächer werden beim Start nacheinander im Hintergrund gelesen; bis dahin stehen dort die letzten bekannten Werte.
- **Eingesparter Platz**: Die Auswahl zeigt, wie viel Platz die gewählten Mails auf dem Server sparen, und das letzte Ergebnis unter dem Konto nennt, was wirklich eingespart wurde.
- **Archivieren verschiebt Mails.** Auswählen lassen sich alles, Ordner oder einzelne Mails. Mit „Löschen auf Server“, das zu Beginn an ist, wird eine Mail auf dem Server gelöscht, nachdem ihre vollständige Kopie geprüft wurde; ohne den Haken werden Mails nur kopiert. Ein unterbrochener Lauf macht dort weiter, wo er aufgehört hat.
- **Ordner bleiben auf dem Server**, solange das Löschen leerer Ordner nicht eingeschaltet ist. Posteingang und Systemordner bleiben immer.
- **Verschieben auf dem Server**: Ausgewählte Mails und ganze Ordner ziehen in einen anderen Ordner oder ein anderes Konto um. Zwischen Konten wird eine Mail am alten Platz erst gelöscht, wenn ihre Kopie noch einmal geladen und mit dem Original verglichen wurde.
- **Verschieben im Archiv**: Archivierte Mails und Ordner ziehen genauso in andere Ordner und Konten des Archivs um. Die Dateien werden nicht verändert, und auf dem Server geschieht nichts. Der Dialog merkt sich das letzte Ziel.
- **Ordnerstruktur**: Eine geplante Struktur mit Beschreibungen wird mit Konten auf dem Server und im Archiv verglichen, und fehlende Ordner werden auf Wunsch angelegt. Die Struktur lässt sich exportieren und importieren.
- **Regeln** sortieren Mails auf dem Server und im Archiv: verschachtelte Bedingungen, „Dann“ und „Sonst“, bearbeitet als Formular, als verbundene Bausteine oder als Code in der Schreibweise von Python. Ein Probelauf zeigt für jede Mail Ergebnis und Grund; ausgeführt wird nur, was er gezeigt hat. Regeln werden von Hand gestartet.
- **Auswahl per Rechtsklick**: Ein Menü wählt die markierten Mails oder Ordner aus, Ordner auch mit ihren Unterordnern.
- **Endgültiges Löschen** ausgewählter Mails auf dem Server oder im Archiv, nach einer Rückfrage.
- **Offenes Archivformat.** Jede Mail ist eine `.eml`-Datei mit ihrem originalen Inhalt, in Ordnern wie auf dem Server. Auf dem Server gelöschte Mails bleiben im Archiv.
- **Ordnerauswahl** je Konto für das Archivieren eines ganzen Kontos. Ohne eigene Auswahl wird alles außer Spam und Papierkorb archiviert; neue Ordner kommen automatisch dazu.
- **Volltextsuche** im Archiv in Betreff, Absender, Empfängern, Text und Namen der Anhänge. Auf dem Server werden Betreff und Namen sofort gefiltert, und auf Wunsch durchsucht der Server den ganzen Text.
- **Sortieren und Filtern** nach Größe, Datum, Anhängen, ungelesenen und nicht archivierten Mails und nach Ordnernamen. Die Ordnerfilter bleiben gespeichert.
- **Erweiterte Filter** für die Mailliste mit verschachtelten Bedingungen, bearbeitet wie die Regeln. Eine Regel lässt sich als Filter wählen, ohne sie auszuführen. Filter werden für sich gespeichert, exportiert und importiert.
- **Mailansicht** mit HTML-Mails und ihren Bildern. Skripte laufen nie, und Bilder aus dem Internet werden nur auf Wunsch geladen. Dokumente und Bilder lassen sich öffnen, alle Anhänge speichern. Die Ansicht braucht Microsoft Edge WebView2, das zu Windows 11 gehört; ohne WebView2 erscheinen Mails als Text.
- **Prüfung des Archivs**: vergleicht jede Datei mit ihrer SHA-256-Prüfsumme. Fehlende oder veränderte Mails lädt der nächste Lauf neu, wenn der Server sie noch hat.
- **Thunderbird aufräumen** entfernt, was Thunderbird nach dem Archivieren noch zeigt: Es meldet Ordner ab, die es auf dem Server nicht mehr gibt, und lässt Thunderbird ein Konto neu laden.
- **Handbuch** im Programm: F1 öffnet das Thema, das zum Fenster passt, mit Volltextsuche.
- **Server aufräumen** löscht alte archivierte Mails auf dem Server, nur nach Vorschau und Rückfrage.

## Installation

Starte `AnWaImapArchiver-Setup-X.Y.Z.msi` aus der [neuesten Version](https://github.com/anwa/AnWa-IMAP-Archiver/releases/latest) (Windows x64, .NET ist enthalten, Installation für alle Benutzer). Das Setup ist nicht signiert, Windows kann deshalb warnen. Eine neuere Version ersetzt die installierte; Einstellungen, Konten und Archiv bleiben.

Nach dem Archivieren mit „Löschen auf Server“ ist das Archiv oft die einzige Kopie einer Mail. Nimm den Archivordner in deine Datensicherung auf.

## Konten

Ein Konto braucht IMAP-Server, Benutzername und Passwort. Manche Anbieter verlangen ein App-Passwort, oder IMAP muss dort erst eingeschaltet werden. Eine Anmeldung mit OAuth2 gibt es nicht; Konten, die nur OAuth2 erlauben, lassen sich deshalb nicht verwenden.

TLS und die Prüfung des Zertifikats sind eingeschaltet. Je Konto lässt sich das Zertifikat einer eigenen CA angeben. Wer die Prüfung oder die Verschlüsselung abschaltet, sieht eine Warnung.

Ein neues Konto beginnt mit Server, Port und Verschlüsselung aus dem Abschnitt `NewAccount` in `appsettings.json` (`imap.strato.de`, 993, TLS).

Passwörter liegen in der Windows-Anmeldeinformationsverwaltung, nicht in den Einstellungen.

Ein Postfach wird an Benutzername und Server erkannt. Ändert sich eines davon, behandelt das Programm es als neues Postfach mit eigenem Archivordner.

## Archiv

```text
<Archivordner>\
└─ Privat\                       ein Ordner je Konto, _account.json nennt das Postfach
   ├─ INBOX\                     ein Ordner je Mailordner, _folder.json enthält den Originalnamen
   │  └─ 2026-03-14_091200_Rechnung_1000-42_0123456789ab.eml
   └─ Arbeit\Projekte\
```

Der Dateiname besteht aus Datum, Betreff, der Nummer der Mail auf dem Server (UIDVALIDITY und UID) und dem Anfang ihrer SHA-256-Prüfsumme.

Eine im Archiv verschobene Mail hat die Nummer `0-0`, weil ihre Nummer zum alten Ordner gehört. `_moved.json` im alten Ordner enthält diese Nummern mit den Prüfsummen, damit die Mail auf dem Server weiter als archiviert gilt. Der alte Ordner bleibt deshalb auf der Festplatte, auch wenn er leer ist.

Der Archivordner darf auf einem Netzlaufwerk liegen. Der Suchindex ist ein Zwischenspeicher in `%LOCALAPPDATA%\AnWa-IMAP-Archiver\Index`; fehlt er, zum Beispiel auf einem anderen PC, wird er aus dem Archiv neu aufgebaut. Nur ein PC sollte in denselben Ordner archivieren.

## Prüfung vor dem Löschen

Nach dem Archivieren wird eine Mail auf dem Server nur gelöscht, wenn

- ihre Datei im Archiv zur SHA-256-Prüfsumme der geladenen Mail passt; die Datei ist das vollständige Original mit allen Anhängen,
- der Server unter derselben Nummer noch dieselbe Mail hat: Message-ID und Größe sind gleich, oder ein zweites Laden ergibt dieselbe Prüfsumme,
- der Server die IMAP-Erweiterung UIDPLUS unterstützt.

Sonst bleibt die Mail auf dem Server, und das Ergebnis nennt den Ordner.

## Server aufräumen

Das Aufräumen löscht Mails, die vor einem gewählten Alter auf dem Server eingegangen sind. Markierte und ungelesene Mails bleiben, solange die Haken dafür gesetzt sind. Eine Mail wird nur gelöscht, wenn

- sie im Archiv liegt und ihre Datei noch zur Prüfsumme passt,
- der Server unter derselben Nummer noch dieselbe Mail hat, verglichen über die Message-ID; Mails ohne Message-ID bleiben,
- der Server die IMAP-Erweiterung UIDPLUS unterstützt.

Das Löschen auf dem Server ist endgültig. Was es bei einem Anbieter mit Labels wie Gmail bedeutet, hängt von den IMAP-Einstellungen dort ab; probiere es zuerst mit wenigen Mails.

## Thunderbird aufräumen

Thunderbird muss dafür geschlossen sein. Das Programm fragt, bevor es Thunderbird schließt, erzwingt es nie und startet Thunderbird danach wieder.

- „Graue Ordner entfernen“ meldet Ordner ab, die in der Ordnerliste des Servers fehlen. Dafür muss dasselbe Konto (Benutzername und Server) in diesem Programm eingerichtet sein.
- „Gelöschte Mails entfernen“ verschiebt die lokale Kopie des Kontos nach `ImapMail-Sicherung_<Zeit>` im Thunderbird-Profil und behält die Nachrichtenfilter. Thunderbird lädt danach alles neu. Die Sicherung kann gelöscht werden, wenn Thunderbird alles richtig zeigt.

Profile werden in `%APPDATA%\Thunderbird` gesucht. Der Wert `ThunderbirdDirectory` (Umgebungsvariable oder `appsettings.json`) nennt einen anderen Ordner.

## Daten

| Daten | Ort |
|---|---|
| Einstellungen, Konten, Index, Protokolle | `%LOCALAPPDATA%\AnWa-IMAP-Archiver` |
| Geplante Ordnerstruktur | `folder-structure.json` im selben Ordner |
| Passwörter | Windows-Anmeldeinformationsverwaltung, `AnWa-IMAP-Archiver:<Konto-ID>` |
| Mails | der gewählte Archivordner |

Die Umgebungsvariable `ANWA_IMAP_ARCHIVER_DATA` ersetzt den Datenordner, zum Beispiel für Tests.

## Entwicklung

Voraussetzungen: Windows, .NET SDK 11 und das Paket `AnWaSoft.Design.Wpf` in der lokalen Paketquelle, die `nuget.config` nennt.

```text
dotnet build -warnaserror
dotnet test
dotnet run --project src/AnWaImapArchiver.App
pwsh tools/Build-Installer.ps1
```

Die Regeln für die Arbeit an diesem Repository stehen in [AGENTS.md](AGENTS.md), die Meilensteine in [docs/IMPLEMENTATION_PLAN.md](docs/IMPLEMENTATION_PLAN.md) und der Bau der Releases in [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md) (alle englisch).

## Lizenz

[MIT](LICENSE)
