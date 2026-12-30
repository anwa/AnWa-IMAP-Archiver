## Volles Postfach? Ab ins eigene Archiv

Dein Postfach läuft voll, aber du willst nichts wegwerfen? AnWa-IMAP-Archiver zeigt die Postfächer deiner IMAP-Konten und verschiebt Mails in einen Ordner auf deinem PC oder Netzlaufwerk. Auf dem Server gelöscht wird eine Mail beim Archivieren erst, wenn ihre vollständige Kopie geprüft ist. Im Archiv kannst du sie weiter lesen und durchsuchen, auch ohne Internet.

## Was das Programm kann

**Postfächer und Mails ansehen**

- **Beliebig viele Konten:** Unter jedem Konto stehen die Zahl der Ordner und Mails und die Größe des Postfachs. Klappt es bei einem Konto nicht, laufen die anderen trotzdem weiter.
- **Mails lesen:** Das Ansehen ändert nichts auf dem Server, auch nicht den Gelesen-Status. Skripte in Mails laufen nie, und Bilder aus dem Internet werden erst geladen, wenn du es willst.
- **Anhänge:** Dokumente und Bilder öffnest du direkt, alle Anhänge kannst du speichern. Archivierte Mails öffnen sich auch in deinem Mailprogramm.
- **Volltextsuche:** Durchsucht im Archiv Betreff, Absender, Empfänger, Text und die Namen der Anhänge. Auf dem Server wird nach Betreff und Namen sofort gefiltert, der Text auf Wunsch durchsucht.
- **Sortieren und filtern:** Nach Größe, Zeitraum und Anhang, auf dem Server auch nach ungelesen und noch nicht archiviert.
- **Erweiterter Filter:** Eigene Filter mit verknüpften Bedingungen, die du speichern, exportieren und importieren kannst.

**Archivieren und Platz schaffen**

- **Archivieren:** Einzelne Mails, ganze Ordner, ein Konto oder alle Konten. Mit **Löschen auf Server** wird verschoben, ohne den Haken nur kopiert. Danach siehst du, wie viel Platz gespart wurde.
- **Prüfung vor dem Löschen:** Die Datei im Archiv muss zur Prüfsumme der geladenen Mail passen, und auf dem Server muss noch dieselbe Mail liegen. Sonst bleibt sie dort.
- **Server aufräumen:** Löscht alte Mails, die schon im Archiv liegen, ab einem Alter, das du wählst. Vorher siehst du eine Vorschau. Markierte und ungelesene Mails bleiben, solange du nichts anderes einstellst.
- **Endgültig löschen:** Entfernt ausgewählte Mails nach einer Rückfrage vom Server oder aus dem Archiv, auch wenn es keine andere Kopie gibt.
- **Thunderbird aufräumen:** Entfernt gelöschte Mails und graue Ordner, die Thunderbird nach dem Archivieren noch anzeigt.

**Ordnung halten**

- **Verschieben:** Bringt Mails und Ordner in andere Ordner und Konten, auf dem Server und im Archiv.
- **Ordnerstruktur:** Du planst deine Ordner einmal, vergleichst sie mit jedem Konto und legst fehlende an.
- **Regeln:** Sortieren Mails auf dem Server und im Archiv: verschieben, kopieren, archivieren, markieren oder in den Papierkorb legen. Im Archiv verschieben sie nur. Du bearbeitest sie als Formular, als Grafik oder als Code.
- **Probelauf:** Zeigt für jede Mail, was eine Regel tun würde und warum. Ausgeführt wird nur, was du dort gesehen hast, und nur wenn du es startest.

**Das Archiv**

- **Offenes Format:** Jede Mail ist eine `.eml`-Datei mit ihrem originalen Inhalt, in Ordnern wie auf dem Server. Viele Mailprogramme können sie öffnen.
- **Archiv prüfen:** Vergleicht jede Datei mit ihrer Prüfsumme und meldet fehlende oder veränderte Mails.

**Außerdem**

- **Helles und dunkles Design**, auf Wunsch wie in Windows eingestellt.
- **Handbuch im Programm:** F1 öffnet das passende Thema, mit Volltextsuche.

## Erste Schritte

1. Lade das Setup herunter und starte es. Du brauchst Windows (x64); .NET ist enthalten. Das Setup ist nicht signiert, deshalb kann Windows warnen. Vergleiche die Prüfsumme auf dieser Seite.
2. Wähle einen Ordner für das Archiv. Er darf auf einem Netzlaufwerk liegen.
3. Füge ein Konto mit IMAP-Server, Benutzername und Passwort hinzu. Manche Anbieter verlangen ein App-Passwort, oder IMAP muss dort erst freigeschaltet werden.
4. Probiere es zuerst mit wenigen Mails und ohne **Löschen auf Server** aus. Der Haken ist zu Beginn immer an.

HTML-Mails zeigt das Programm mit Microsoft Edge WebView2, das zu Windows 11 gehört. Fehlt es, erscheinen Mails als Text. Eine neuere Version ersetzt die installierte und behält Einstellungen, Konten, Regeln und Archiv.

## Daten und Netzwerk

- Die Mails liegen in dem Archivordner, den du wählst. Einstellungen, Konten, Regeln, Suchindex und Protokolle liegen in `%LOCALAPPDATA%\AnWa-IMAP-Archiver`. Beides bleibt beim Deinstallieren erhalten.
- Passwörter speichert das Programm nur in der Windows-Anmeldeinformationsverwaltung.
- Es verbindet sich mit den Mailservern deiner Konten, auch beim Start, um die Größe der Postfächer zu lesen. TLS und die Prüfung des Zertifikats sind eingestellt; schaltest du sie aus, erscheint eine Warnung.
- Bilder aus dem Internet lädt es nur auf Wunsch. Links öffnet dein Browser.

## Grenzen

- Die Oberfläche gibt es nur auf Deutsch. Das Handbuch gibt es auch auf Englisch.
- Konten, die nur eine Anmeldung mit OAuth2 erlauben, gehen nicht.
- Mit Gmail wurde das Programm nicht getestet. Lies vorher das Kapitel dazu im Handbuch.
- Vom Server löschen kann es nur, wenn dieser die IMAP-Erweiterung UIDPLUS unterstützt.
- Nichts läuft nach Zeitplan. Archivieren, Regeln und Aufräumen startest du selbst.
- Es legt keine zweite Kopie des Archivs an. Die Datensicherung machst du selbst.
- Nur ein PC sollte in denselben Archivordner archivieren.
