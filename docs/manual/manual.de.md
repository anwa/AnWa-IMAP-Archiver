# Handbuch AnWa-IMAP-Archiver

AnWa-IMAP-Archiver zeigt die Postfächer beliebig vieler IMAP-Konten und holt Mails von dort in ein eigenes Archiv auf der Festplatte oder einem NAS. Dort bleiben sie lesbar und durchsuchbar, auch ohne Internet.

> **Das Wichtigste zuerst:** Archivieren heißt verschieben. Die Mails werden nach einer Prüfung auf dem Server gelöscht, solange du **Löschen auf Server** nicht abschaltest. Danach ist das Archiv oft die einzige Kopie. Nimm den Archivordner in deine Datensicherung auf.

## Inhalt

- [Installation](#installation)
- [Erste Schritte](#erste-schritte)
- [Konten einrichten](#konten-einrichten)
- [Mails ansehen und finden](#mails-ansehen-und-finden)
- [Mails archivieren](#mails-archivieren)
- [Was wann gelöscht wird](#was-wann-gelöscht-wird)
- [Mails und Ordner verschieben](#mails-und-ordner-verschieben)
- [Ordnerstruktur planen](#ordnerstruktur-planen)
- [Mails mit Regeln sortieren](#mails-mit-regeln-sortieren)
- [Server aufräumen](#server-aufräumen)
- [Gmail](#gmail)
- [Thunderbird aufräumen](#thunderbird-aufräumen)
- [Archiv sichern und prüfen](#archiv-sichern-und-prüfen)
- [Daten des Programms](#daten-des-programms)
- [Wenn etwas nicht klappt](#wenn-etwas-nicht-klappt)

## Installation

Lade `AnWaImapArchiver-Setup-X.Y.Z.msi` von der Seite [Releases](https://github.com/anwa/AnWa-IMAP-Archiver/releases/latest) und starte die Datei. Das Programm läuft unter Windows (x64) und bringt .NET mit. Das Setup ist nicht signiert, Windows kann deshalb warnen.

Eine neuere Version ersetzt die installierte. Einstellungen, Konten, Regeln und Archiv bleiben erhalten, auch beim Deinstallieren.

HTML-Mails zeigt das Programm mit Microsoft Edge WebView2, das zu Windows 11 gehört. Fehlt es, erscheinen Mails als Text.

## Erste Schritte

1. Wähle über das Ordnersymbol in der Titelleiste (**Archivordner wählen**) einen Ordner für das Archiv. Er darf auf einem Netzlaufwerk liegen.
2. Füge über das Plus unter der Kontenliste ein Konto hinzu.
3. Klicke das Konto an. Unter **Server** stehen die Ordner und Mails des Postfachs, unter **Archiv** die archivierten.
4. Hake zum Ausprobieren ein paar unwichtige Mails an und wähle **Archivieren…**.

![Hauptfenster mit Konten, Ordnern, Mails und der gewählten Mail](images/main.png)

Das Fenster zeigt von links nach rechts Konten, Ordner, Mails und die gewählte Mail. Die Breite der Bereiche ziehst du mit der Maus. Die Symbole in der Titelleiste sind von links nach rechts:

| Symbol | Wirkung |
|---|---|
| Archivordner wählen | Legt fest, wo die Mails gespeichert werden |
| Archiv prüfen | Vergleicht alle Dateien mit ihrer Prüfsumme |
| Ordnerstruktur | Plant Ordner und legt fehlende an |
| Regeln | Sortiert Mails auf dem Server und im Archiv |
| Thunderbird aufräumen | Entfernt gelöschte Mails und graue Ordner aus Thunderbird |
| Design | Wechselt zwischen hell, dunkel und der Einstellung von Windows |
| Handbuch | Öffnet dieses Handbuch, auch mit F1 |
| Info | Zeigt Version und Speicherorte |

### Hilfe im Programm

F1 oder das Fragezeichen in der Titelleiste öffnet dieses Handbuch an der Stelle, die zum gerade benutzten Bereich passt. Das geht in jedem Fenster, auch während ein Dialog offen ist.

- **Handbuch durchsuchen** findet Themen, die alle eingegebenen Wörter enthalten, und hebt die Wörter im Text hervor. Strg+F springt in das Suchfeld.
- **Zurück** (Pfeil in der Titelleiste oder Alt+Pfeil links) führt nach einem Link zum vorherigen Thema.

## Konten einrichten

![Fenster zum Hinzufügen eines Kontos](images/account.png)

1. Trage Name, IMAP-Server, Benutzername und Passwort ein. Neue Konten beginnen mit den Werten von Strato (`imap.strato.de`, Port 993, TLS); für andere Anbieter änderst du sie.
2. **Verbindung testen und Ordner laden** prüft die Angaben und zeigt die Ordner des Kontos.
3. Angehakte Ordner werden mit **Konto archivieren** archiviert. Ohne eigene Auswahl sind das alle Ordner außer Spam und Papierkorb. Neue Ordner kommen automatisch dazu.

Manche Anbieter verlangen ein App-Passwort, oder IMAP muss dort erst freigeschaltet werden. Eine Anmeldung mit OAuth2 kennt das Programm nicht. Konten, die nur OAuth2 erlauben, gehen deshalb nicht.

- **Verschlüsselung:** TLS ist eingestellt. Ohne Verschlüsselung oder ohne Prüfung des Zertifikats erscheint eine Warnung.
- **Zertifikat:** Für einen eigenen Server kannst du hier das Zertifikat deiner eigenen CA angeben.
- **Passwort:** Es liegt im Windows-Anmeldetresor, nicht in den Einstellungen.

Ein Postfach erkennt das Programm an Benutzername und Server. Änderst du eines davon, gilt das Konto als neues Postfach mit eigenem Archivordner.

**Konto entfernen** (Papierkorb unter der Kontenliste) löscht das Konto und sein gespeichertes Passwort aus dem Programm. Auf dem Server ändert sich nichts, und die archivierten Mails bleiben.

## Mails ansehen und finden

Lesen ändert nichts auf dem Server, auch nicht den Gelesen-Status. Unter jedem Konto stehen die Zahl der Ordner und Mails und die Größe des Postfachs, bei **Alle Konten** die Summe. Alle Größen enthalten die Anhänge. Das Programm liest die Zahlen beim Start im Hintergrund.

- **Sortieren:** Ein Klick auf eine Spaltenüberschrift sortiert die Mails. **Größte zuerst** sortiert die Ordner nach Größe.
- **Ordner filtern:** Zeigt nur Ordner, deren Name alle eingegebenen Wörter enthält. Der Filter bleibt auch nach einem Neustart; das Kreuz im Feld hebt ihn auf. Was in ausgeblendeten Ordnern ausgewählt ist, bleibt ausgewählt.
- **Suche im Archiv:** Das Suchfeld durchsucht Betreff, Absender, Empfänger, Text und die Namen der Anhänge.
- **Suche auf dem Server:** Das Suchfeld filtert sofort nach Betreff, Absender und Empfänger. Den Text der Mails durchsucht der Server erst mit **Volltext** oder der Eingabetaste.
- **Einfache Filter:** Größe, Zeitraum und **Mit Anhang**, auf dem Server auch **Ungelesen** und **Nicht archiviert**.

### Erweiterter Filter

Der Schalter **Erweiterter Filter** über der Mailliste ersetzt die einfachen Filter. Es wirkt immer nur der Filter, der gerade zu sehen ist, dazu das Suchfeld.

**Bearbeiten…** öffnet eigene Filter mit verknüpften Bedingungen. Der Editor ist derselbe wie bei den [Regeln](#mails-mit-regeln-sortieren), die Aktion heißt hier **Anzeigen**. Unter **Filter oder Regel** wählst du einen gespeicherten Filter oder eine Regel. Eine Regel zeigt hier nur die Mails, für die sie etwas vorsieht; sie wird nicht ausgeführt, und ihr Konto und Ordner spielen keine Rolle. **Aus Regel…** im Editor macht daraus einen eigenen Filter. Filter haben eigene Dateien zum Exportieren und Importieren.

Fragt ein Filter nach dem Text oder einer Kopfzeile, lädt das Programm dafür Mails vom Server. Das kann bei großen Ordnern dauern. Mails, über die sich nichts Sicheres sagen lässt, bleiben ausgeblendet; ihre Zahl steht über der Liste.

### Mails lesen

Skripte in Mails laufen nie. Bilder aus dem Internet lädt das Programm erst nach **Bilder laden**, weil Absender daran erkennen können, dass die Mail gelesen wurde. Dokumente und Bilder im Anhang lassen sich direkt öffnen, alle anderen Anhänge nur speichern.

Eine archivierte Mail öffnet **Im Mailprogramm öffnen** oder ein Doppelklick in deinem Mailprogramm. **Datei zeigen** führt zu ihrer Datei. Eine Mail auf dem Server speicherst du mit **Als Datei speichern…**.

## Mails archivieren

1. Hake Ordner oder einzelne Mails an. Mehrere Zeilen markierst du mit Strg oder Umschalt. Ein Rechtsklick öffnet dann ein Menü mit **Auswählen**, bei Ordnern auch **Mit Unterordnern auswählen**. Bei Mails geht auch die Leertaste.
2. Wähle **Archivieren…**. Alle Mails eines Kontos nimmt links **Konto archivieren**, die aller Konten **Alle archivieren**.
3. Prüfe die Haken und starte.

![Dialog zum Archivieren mit Löschen auf Server](images/archive.png)

- **Löschen auf Server** ist zu Beginn immer an: Die Mails werden ins Archiv verschoben. Ohne den Haken werden sie nur kopiert, und auf dem Server ändert sich nichts.
- **Leere Ordner auf dem Server ebenfalls löschen** ist zu Beginn immer aus. Mit dem Haken löscht das Programm vollständig ausgewählte Ordner, wenn sie danach leer sind und keine Unterordner haben. Posteingang, Spam, Papierkorb, Entwürfe und Gesendet bleiben.

> Mit **Löschen auf Server** verschwinden vom Server auch ungelesene und markierte Mails und solche, die schon früher archiviert wurden. Wer nur alte Mails entfernen will, kopiert zuerst und nutzt dann [Server aufräumen](#server-aufräumen).

Unter der Mailliste steht, wie viel Platz die ausgewählten Mails auf dem Server belegen. Nach dem Lauf steht unter dem Konto, wie viel eingespart wurde. Du kannst einen Lauf jederzeit abbrechen. Was bis dahin archiviert und gelöscht wurde, bleibt so, und der nächste Lauf macht dort weiter.

## Was wann gelöscht wird

Auf dem Server löscht das Programm nur nach einem Schritt, den du selbst bestätigst. Nichts läuft nach Zeitplan.

| Aktion | Auf dem Server | Im Archiv | Endgültig? |
|---|---|---|---|
| Archivieren mit **Löschen auf Server** | wird nach der Prüfung gelöscht | bleibt | auf dem Server ja, die Kopie liegt im Archiv |
| Archivieren ohne den Haken | bleibt | kommt dazu | – |
| Regel mit **Archivieren** | wird nach der Prüfung gelöscht, ohne Haken dafür | bleibt | auf dem Server ja, die Kopie liegt im Archiv |
| Regel mit **In den Papierkorb** | liegt im Papierkorb | bleibt unverändert | nein, bis der Anbieter oder du den Papierkorb leert |
| **Server aufräumen…** | wird nach Vorschau und Prüfung gelöscht | bleibt | auf dem Server ja, die Kopie liegt im Archiv |
| Verschieben in ein anderes Konto | wird am alten Platz nach der Prüfung gelöscht | bleibt unverändert | die Mail liegt im anderen Konto |
| **Endgültig löschen…** unter **Server** | wird gelöscht, auch ohne Kopie im Archiv | bleibt unverändert | **ja** |
| **Endgültig löschen…** unter **Archiv** | bleibt unverändert | Datei wird gelöscht | **ja** |

„Gelöscht“ heißt hier: ohne Umweg über den Papierkorb, weder auf dem Server noch in Windows. Das Programm kann es nicht rückgängig machen. Bei Gmail kann das Ergebnis anders aussehen, siehe [Gmail](#gmail).

### Die Prüfung vor dem Löschen

Beim Archivieren, bei Regeln mit **Archivieren** und bei **Server aufräumen…** löscht das Programm eine Mail nur, wenn alles davon zutrifft:

- Ihre Datei im Archiv ist vorhanden und hat noch die Prüfsumme der geladenen Mail. Die Datei ist das vollständige Original mit allen Anhängen.
- Der Server hat unter derselben Nummer noch dieselbe Mail: Message-ID und Größe stimmen überein. Sonst lädt das Programm die Mail noch einmal, und ihre Prüfsumme muss gleich sein.
- Der Server kann einzelne Mails gezielt löschen (IMAP-Erweiterung UIDPLUS). Ohne sie löscht das Programm dort keine Mails.

Trifft etwas nicht zu, bleibt die Mail auf dem Server, und die Meldung nennt den Ordner.

### Endgültig löschen

![Rückfrage vor dem endgültigen Löschen auf dem Server](images/delete.png)

**Endgültig löschen…** prüft nicht, ob es eine Kopie gibt. Die Rückfrage nennt auf dem Server aber, wie viele der Mails nicht im Archiv und danach verloren sind.

Im Archiv löscht der Befehl die Datei. Liegt die Mail noch auf dem Server, kommt sie beim nächsten Archivieren ihres Ordners wieder ins Archiv. Liegt sie nicht mehr dort, ist sie verloren.

## Mails und Ordner verschieben

**Verschieben…** bringt ausgewählte Mails und Ordner in einen anderen Ordner oder ein anderes Konto. Server und Archiv sind dabei getrennt: Verschoben wird nur dort, wo du gerade bist.

![Dialog zum Verschieben in ein anderes Konto](images/move.png)

1. Wähle Mails oder Ordner aus, dann **Verschieben…**.
2. Wähle Zielkonto und Zielordner. Einen neuen Unterordner kannst du gleich benennen. Beim nächsten Mal ist das letzte Ziel noch eingestellt.
3. Sind ganze Ordner ausgewählt, entscheidet **Ganze Ordner als Unterordner verschieben**, ob der Ordner selbst umzieht oder nur seine Mails.

**Auf dem Server:**

- Innerhalb eines Kontos verschiebt der Server die Mails selbst.
- Zwischen zwei Konten kopiert das Programm jede Mail und lädt die Kopie zur Prüfung noch einmal. Erst wenn ihr Inhalt übereinstimmt, löscht es das Original. Das dauert bei vielen Mails.
- Posteingang und Systemordner bleiben stehen, nur ihre Mails ziehen um. Auch Ordner, die nicht leer sind oder weitere Unterordner haben, bleiben stehen.
- Schon archivierte Mails gelten am neuen Platz als nicht archiviert und kommen beim nächsten Archivieren noch einmal ins Archiv.

**Im Archiv:** Die Dateien ziehen um und werden nicht verändert. Auf dem Server ändert sich nichts, und die Mails gelten dort weiter als archiviert. Der alte Ordner bleibt auf der Festplatte stehen, wird aber ohne Mails nicht mehr angezeigt.

## Ordnerstruktur planen

In der **Ordnerstruktur** legst du fest, welche Ordner es geben soll und was hineingehört.

![Ordnerstruktur im Abgleich mit einem Konto](images/structure.png)

1. Lege mit **Neuer Ordner** und **Unterordner** die Struktur an und trage rechts Name und Beschreibung ein. Änderungen werden sofort gespeichert.
2. Wähle bei **Abgleichen mit** ein Konto auf dem Server oder im Archiv. Jeder Ordner zeigt dann, ob er vorhanden ist oder fehlt.
3. Entferne die Haken bei Ordnern, die dieses Konto nicht braucht, und wähle **Fehlende anlegen…**.

Der Abgleich ändert keine vorhandenen Ordner und Mails. Groß- und Kleinschreibung spielt keine Rolle, damit keine doppelten Ordner entstehen. Leere Ordner im Archiv werden nur angezeigt, wenn sie zur Struktur gehören. Umbenennen und **Entfernen** gelten nur für die Struktur, nicht für die Konten. Mit **Exportieren…** und **Importieren…** sicherst und lädst du eine Struktur; ein Import ersetzt die jetzige nach einer Rückfrage.

Die Zahl neben einem Ordner zeigt, wie viele Regeln ihn verwenden. Ein Klick darauf listet sie auf und öffnet sie. Benennst du den Ordner um, passen sich die Regeln an.

## Mails mit Regeln sortieren

Eine Regel sagt, für welche Mails sie gilt und was mit ihnen geschieht. Regeln laufen nur, wenn du sie startest.

![Regel im grafischen Editor](images/rules.png)

1. Wähle **Neue Regel** und fülle sie unter **Formular**, **Grafisch** oder **Code** aus. Alle drei zeigen dieselbe Regel. Änderungen werden sofort gespeichert.
2. Wähle unter **Probelauf**, um welche Mails es geht, dann **Probelauf starten**. Er zeigt für jede Mail Ergebnis und Grund und ändert nichts.
3. Wähle eine Kachel, zum Beispiel nur eine Regel, und dann unten rechts **… Mails ausführen…**.

![Probelauf mit den Ergebnissen je Mail](images/dry-run.png)

Ausgeführt werden nur Mails, die der Probelauf gezeigt hat. Hat sich eine Mail seitdem geändert, bleibt sie unberührt.

### Aktionen

| Aktion | Wirkung auf dem Server |
|---|---|
| **Verschieben** | In einen anderen Ordner, auch eines anderen Kontos |
| **Kopieren** | In einen anderen Ordner; Mails, die es dort schon gibt, werden ausgelassen |
| **Archivieren** | Ins Archiv; nach der [Prüfung](#die-prüfung-vor-dem-löschen) wird das Original auf dem Server gelöscht |
| **In den Papierkorb** | In den Papierkorb des Kontos |
| **Markieren**, **Als gelesen markieren** | Setzt das Kennzeichen; keine Regel nimmt eines weg |
| **Im Ordner lassen** | Die Mail bleibt, und keine spätere Regel nimmt sie |

Im Archiv gibt es nur **Verschieben** und **Im Ordner lassen**. Endgültig ohne Kopie löschen kann eine Regel nicht.

Die Reihenfolge zählt: Die oberste Regel, die eine Mail verschiebt, archiviert, in den Papierkorb legt oder im Ordner lässt, gewinnt. Markieren und Kopieren beenden die Suche nicht. Fehlt ein Zielordner oder ist etwas nicht bekannt, bleibt die Mail unberührt. Fehlende Ordner legst du in der Ordnerstruktur an.

### Bedingungen

**+ Bedingung** zeigt alles, was sich prüfen lässt: Absender, Empfänger, Betreff, Text, Kopfzeile, Datum, Alter, Größe, Anhang, ungelesen, markiert, archiviert und ob der Absender ein Kontakt ist.

- Suchtexte trennst du mit Komma; einer davon genügt. Groß- und Kleinschreibung spielt keine Rolle. Ein Text mit Komma gehört in Anführungszeichen.
- Größe und Alter gehen auch „zwischen“ zwei Werten. Beim Datum genügt **Von** oder **Bis**; beide Tage zählen mit.
- Ein Kontakt ist jemand, dem du schon geschrieben hast. Das Programm liest dafür die gesendeten Mails; die Liste bleibt auf deinem PC.

### Der grafische Editor

Durchgezogene Linien sind der Weg der Mail, gestrichelte die Ergebnisse der Bedingungen. Grün steht für „ja“, Rot für „nein“. Ein Klick auf das Wort an einer Bedingung schaltet sie um; so probierst du die Regel ohne Mails aus.

- **Verbinden:** Ziehe vom Punkt am rechten Rand eines Bausteins auf den nächsten.
- **Einfügen:** Klicke vorher auf eine Linie, einen Anschluss oder einen Baustein. Dort kommt der neue Baustein hin. Die Zeile über der Grafik nennt die Stelle.
- **Verknüpfen:** Ergebnisse gehen direkt oder über **UND**, **ODER** und **NICHT** in das **Wenn**.
- **Mehrere Bausteine:** Ziehe einen Rahmen oder klicke mit Strg. Entf löscht die Auswahl, die Pfeiltasten verschieben sie.
- **Größe:** Ziehe an der Ecke unten rechts. Ein Doppelklick darauf passt den Baustein dem Text an.
- **Ansicht:** Das Mausrad zoomt, die rechte Maustaste verschiebt den Ausschnitt.

### Code und Dateien

**Code** zeigt die Regel in der Schreibweise von Python. Der Code wird nur gelesen, nie als Programm ausgeführt. Bei einem Fehler steht oben die Zeile, und die Regel bleibt, wie sie war. Kommentare werden nicht gespeichert.

```python
@regel("Rechnungen", aktiv=True, ort="Server", ordner="Posteingang")
def rechnungen(mail):
    if mail.betreff.enthält("Rechnung", "Abrechnung") and mail.anhang:
        markieren()
        verschieben("Rechnungen")
```

**Exportieren…** und **Importieren…** kennen zwei Dateitypen: `*.json` ist das eigene Format mit den Plätzen der Bausteine, `*.py` ist Code. Importierte Regeln sind zuerst ausgeschaltet. Die ganze Schreibweise steht in [RULES.md](https://github.com/anwa/AnWa-IMAP-Archiver/blob/main/docs/RULES.md) (englisch).

## Server aufräumen

**Server aufräumen…** löscht alte Mails des gewählten Kontos vom Server, die schon im Archiv liegen. Das passt, wenn du ohne **Löschen auf Server** archivierst und die neueren Mails auf dem Server behalten willst.

![Vorschau beim Aufräumen des Servers](images/cleanup.png)

1. Wähle das Alter, von 3 Monaten bis 10 Jahren. Es zählt der Eingang auf dem Server, nicht das Datum in der Mail.
2. **Markierte behalten** und **Ungelesene behalten** sind an. Ohne den Haken werden auch solche Mails gelöscht.
3. **Vorschau laden** zeigt die Mails je Ordner und ändert nichts. Entferne die Haken bei Ordnern, die bleiben sollen.
4. **Vom Server löschen…** löscht nach einer Rückfrage endgültig. Jede Mail wird vorher noch einmal [geprüft](#die-prüfung-vor-dem-löschen).

Mails ohne Message-ID und Mails, die nicht im Archiv sind, bleiben immer auf dem Server.

## Gmail

> Mit Gmail wurde das Programm nicht getestet. Archiviere zuerst ohne **Löschen auf Server** und probiere das Löschen dann mit wenigen unwichtigen Mails aus.

- **Anmeldung:** Du brauchst ein App-Passwort. Google vergibt es nur an Konten mit Bestätigung in zwei Schritten ([Google-Hilfe](https://support.google.com/accounts/answer/185833)). Für Workspace-Konten verlangt Google OAuth; das kennt dieses Programm nicht.
- **Labels sind Ordner:** Eine Mail mit mehreren Labels erscheint in mehreren Ordnern. Das Archiv speichert sie dann in jedem davon.
- **Alle Nachrichten:** Dieser Ordner enthält auch die Mails der anderen Ordner. **Konto archivieren** nimmt ihn mit, solange du seinen Haken im Konto nicht entfernst, und legt diese Mails doppelt ab. Ohne ihn fehlen Mails, die kein anderes Label haben.
- **Löschen:** Das Programm löscht eine Mail in dem Ordner, in dem sie ausgewählt ist. Laut [Google-Hilfe](https://support.google.com/mail/answer/78892) bleiben Mails, die aus einem IMAP-Ordner gelöscht werden, unter „Alle Nachrichten“ erhalten. Dann wird bei Google kein Platz frei, auch wenn das Programm „eingespart“ meldet.
- **Verlass dich nicht darauf:** Was Gmail mit gelöschten Mails macht, hängt von den IMAP-Einstellungen dort ab. Legt Gmail sie in den Papierkorb, löscht Google sie nach 30 Tagen. Was beim Löschen in „Alle Nachrichten“ selbst geschieht, beschreibt die Google-Hilfe nicht. Behandle jedes Löschen als endgültig.
- **Leere Ordner:** Lass **Leere Ordner auf dem Server ebenfalls löschen** aus. Das Programm erkennt die Gmail-Ordner „Wichtig“ und „Markiert“ nicht als Systemordner.

Das gilt ähnlich für andere Anbieter, die mit Labels statt Ordnern arbeiten.

## Thunderbird aufräumen

Thunderbird merkt sich Mails und Ordner auf dem PC. Nach dem Archivieren zeigt es deshalb manchmal noch gelöschte Mails oder graue Ordner. Das Aufräumen löscht keine Mails auf dem Server und nichts im Archiv.

![Dialog zum Aufräumen von Thunderbird](images/thunderbird.png)

1. Wähle in der Titelleiste **Thunderbird aufräumen** und hake die Konten an.
2. Entscheide, was aufgeräumt wird:
   - **Graue Ordner entfernen** meldet Ordner auf dem Server ab, die es dort nicht mehr gibt. Vorhandene Ordner und Mails ändert das nicht. Dafür muss dasselbe Konto auch in diesem Programm eingerichtet sein.
   - **Gelöschte Mails entfernen** legt die lokale Kopie des Kontos zur Seite. Thunderbird lädt danach Ordner und Mails neu vom Server, was dauern kann.
3. Starte mit **Aufräumen**. Ist Thunderbird offen, fragt das Programm, ob es geschlossen werden darf, und startet es danach wieder. Beantworte offene Fragen in Thunderbird, zum Beispiel zu einem Entwurf. Schließt Thunderbird nicht, bricht das Programm ab und ändert nichts.

Die bisherige Kopie löscht das Programm nicht. Sie liegt im Thunderbird-Profil im Ordner `ImapMail-Sicherung_…` und belegt weiter Platz. Mails, die nur in dieser Kopie und nicht mehr auf dem Server waren, zeigt Thunderbird danach nicht mehr an; in der Sicherung sind sie noch. Lösche den Ordner selbst, wenn in Thunderbird alles stimmt.

Filter, Passwörter und „Lokale Ordner“ in Thunderbird bleiben erhalten. Spalten und Sortierung einzelner Ordner können zurückgesetzt werden. Leitet ein Thunderbird-Filter Mails in einen gelöschten Ordner, passe ihn dort an.

## Archiv sichern und prüfen

```text
<Archivordner>\
└─ Privat\                  ein Ordner je Konto
   ├─ INBOX\                ein Ordner je Mailordner
   │  └─ 2026-03-14_091200_Rechnung_1000-42_0123456789ab.eml
   └─ Arbeit\Projekte\
```

Jede Mail ist eine eigene `.eml`-Datei mit ihrem originalen Inhalt. Viele Mailprogramme können solche Dateien öffnen. Lass die Dateien `_account.json`, `_folder.json` und `_moved.json` liegen: Mit ihnen baut das Programm seinen Suchindex neu auf.

- **Datensicherung:** Sichere den ganzen Archivordner. Das Programm legt keine zweite Kopie an.
- **Archiv prüfen:** Das Schildsymbol vergleicht jede Datei mit ihrer Prüfsumme. Fehlende und veränderte Mails lädt der nächste Lauf neu, aber nur, wenn sie noch auf dem Server liegen. Sonst brauchst du deine Datensicherung.
- **Mehrere PCs:** Nur ein PC sollte in denselben Archivordner archivieren. Lesen kann ihn auch ein anderer; er baut dafür einen eigenen Suchindex auf.

## Daten des Programms

| Daten | Ort |
|---|---|
| Einstellungen, Konten, Regeln, Filter, Ordnerstruktur, Suchindex, Protokolle | `%LOCALAPPDATA%\AnWa-IMAP-Archiver` |
| Passwörter | Windows-Anmeldetresor (Anmeldeinformationsverwaltung) |
| Mails | der gewählte Archivordner |

Der Suchindex ist nur ein Zwischenspeicher. Fehlt er, etwa auf einem neuen PC, baut das Programm ihn aus dem Archiv neu auf. Passwörter, Betreffzeilen und Mailadressen schreibt das Programm nicht ins Protokoll. Fehlermeldungen des Servers stehen dort aber im Wortlaut; sieh das Protokoll durch, bevor du es weitergibst.

## Wenn etwas nicht klappt

- **Anmeldung abgelehnt:** Prüfe Benutzername und Passwort. Sieh beim Anbieter nach, ob er ein App-Passwort verlangt oder IMAP erst freigeschaltet werden muss.
- **Archivordner nicht gefunden:** Verbinde das Netzlaufwerk oder NAS und wähle den Ordner erneut. Das Programm legt einen fehlenden Archivordner nicht selbst an.
- **Mails blieben auf dem Server:** Die Meldung oben nennt den Ordner und den Grund. Ein neuer Lauf versucht es noch einmal. Fehlt dem Server UIDPLUS, kann das Programm dort nicht löschen.
- **Mail in Thunderbird noch zu sehen:** Siehe [Thunderbird aufräumen](#thunderbird-aufräumen).
- **Weitere Einzelheiten:** Sie stehen im Protokoll. Das Info-Symbol in der Titelleiste zeigt, wo es liegt.
