namespace AnWaImapArchiver.Core;

/// <summary>A paragraph of the guide; <c>Marker</c> is a number, a bullet or empty.</summary>
public sealed record HelpLine(string Marker, string Text);

/// <summary>A topic of the guide.</summary>
public sealed record HelpTopic(string Title, IReadOnlyList<HelpLine> Lines)
{
    public override string ToString() => Title;
}

/// <summary>The guide of the application. Names of buttons are the same as in the windows.</summary>
public static class HelpContent
{
    public static IReadOnlyList<HelpTopic> Topics { get; } =
    [
        new("Erste Schritte",
        [
            Text("Der Archiver holt Mails von deinen IMAP-Konten in ein eigenes Archiv auf der Festplatte oder einem NAS. Dort bleiben sie lesbar und durchsuchbar, auch ohne Internet."),
            Step(1, "Über das Ordnersymbol in der Titelleiste den Archivordner wählen."),
            Step(2, "Über das Plus unter „Konten“ ein Konto hinzufügen: Server, Benutzername und Passwort eingeben, dann „Verbindung testen und Ordner laden“."),
            Step(3, "Das Konto anklicken. Unter „Server“ stehen die Ordner und Mails des Postfachs, unter „Archiv“ die archivierten."),
            Step(4, "Zum Ausprobieren ein paar unwichtige Mails anhaken und „Archivieren…“ wählen."),
            Text("Manche Anbieter verlangen ein App-Passwort, oder IMAP muss dort erst freigeschaltet werden."),
        ]),
        new("Mails ansehen und finden",
        [
            Text("Das Fenster zeigt von links nach rechts Konten, Ordner, Mails und die gewählte Mail. Die Breite der Bereiche lässt sich mit der Maus ziehen."),
            Point("Unter jedem Konto stehen die Zahl der Ordner und Mails und die Größe des Postfachs auf dem Server, bei „Alle Konten“ die Summe. Die Zahlen werden beim Start im Hintergrund gelesen; der Mauszeiger zeigt den Stand."),
            Point("Lesen ändert nichts auf dem Server, auch nicht den Gelesen-Status."),
            Point("Ein Klick auf eine Spaltenüberschrift sortiert, zum Beispiel nach Größe. Die Größen enthalten die Anhänge."),
            Point("Die einfachen Filter begrenzen auf Größe, Datum, „Mit Anhang“, „Ungelesen“ und „Nicht archiviert“."),
            Point("Reicht das nicht, schaltest du über der Liste auf „Erweiterter Filter“ um. Es wirkt immer nur der Filter, der gerade zu sehen ist, dazu das Suchfeld. „Bearbeiten…“ öffnet eigene Filter mit verknüpften Bedingungen. Der Editor ist derselbe wie bei den Regeln, die Aktion heißt hier „Anzeigen“. „Anwenden“ zeigt nur noch passende Mails."),
            Point("Unter „Filter oder Regel“ wählst du einen gespeicherten Filter oder eine Regel. Eine Regel zeigt hier nur die Mails, für die sie etwas vorsieht, und wird nicht ausgeführt. Konto und Ordner der Regel spielen dabei keine Rolle. „Aus Regel…“ im Editor macht daraus einen eigenen Filter."),
            Point("Fragt ein Filter nach dem Text oder einer Kopfzeile, lädt das Programm dafür Mails vom Server; das kann bei großen Ordnern dauern. Mails, über die sich nichts Sicheres sagen lässt, bleiben ausgeblendet. Ihre Zahl steht über der Liste."),
            Point("Filter haben eigene Dateien zum Exportieren und Importieren, getrennt von den Regeln."),
            Point("„Ordner filtern“ zeigt nur Ordner, deren Name alle eingegebenen Wörter enthält. Der Filter bleibt auch nach einem Neustart; das Kreuz im Feld hebt ihn auf. „Gefilterte Ordner“ steht dann nur für die angezeigten Ordner. Was in ausgeblendeten Ordnern ausgewählt ist, bleibt ausgewählt und steht unter der Mailliste."),
            Point("Das Suchfeld filtert sofort. Auf dem Server durchsucht erst „Volltext“ oder die Eingabetaste auch den Text der Mails; im Archiv ist der Text immer dabei."),
            Point("Bilder aus dem Internet werden erst nach „Bilder laden“ geholt, weil Absender sonst sehen, dass die Mail gelesen wurde."),
        ]),
        new("Mails archivieren",
        [
            Text("Archivieren bedeutet verschieben: Die Mail kommt ins Archiv und wird danach auf dem Server gelöscht."),
            Step(1, "Ordner oder einzelne Mails anhaken. Mehrere Zeilen lassen sich mit Strg oder Umschalt markieren und per Rechtsklick auswählen; bei Mails geht auch die Leertaste."),
            Step(2, "„Archivieren…“ wählen. Für alle Mails eines Kontos gibt es links „Konto archivieren“, für alle Konten „Alle archivieren“."),
            Step(3, "Im Dialog die Haken prüfen und starten."),
            Point("„Löschen auf Server“ ist an. Ohne den Haken werden die Mails nur kopiert."),
            Point("Unter der Mailliste steht, wie viel Platz die ausgewählten Mails auf dem Server sparen. Nach dem Lauf steht unter dem Konto, wie viel wirklich eingespart wurde."),
            Point("Eine Mail wird erst gelöscht, wenn ihre Kopie mit allen Anhängen im Archiv liegt und geprüft ist. Sonst bleibt sie auf dem Server."),
            Point("Ordner bleiben stehen, außer „Leere Ordner auf dem Server ebenfalls löschen“ ist angehakt. Posteingang und Systemordner bleiben immer."),
            Point("Ein abgebrochener Lauf macht beim nächsten Mal dort weiter."),
        ]),
        new("Mails und Ordner verschieben",
        [
            Text("„Verschieben…“ bringt ausgewählte Mails und Ordner auf dem Server in einen anderen Ordner oder in ein anderes Konto. In der Ansicht „Archiv“ geht dasselbe mit den archivierten Mails. Server und Archiv sind dabei getrennt: Verschoben wird nur dort, wo du gerade bist."),
            Step(1, "Mails oder Ordner auswählen. Rechtsklick auf einen Ordner und „Mit Unterordnern auswählen“ nimmt alles darunter mit."),
            Step(2, "„Verschieben…“ wählen, dann Zielkonto und Zielordner. Ein neuer Unterordner lässt sich gleich benennen. Beim nächsten Mal sind das letzte Ziel und der Ordnerfilter noch eingestellt."),
            Point("Mit „Ganze Ordner als Unterordner verschieben“ zieht der Ordner selbst um. Ohne den Haken kommen nur seine Mails in den Zielordner."),
            Point("Auf dem Server wird zwischen zwei Konten jede Mail kopiert, zur Prüfung noch einmal geladen und erst dann am alten Platz gelöscht. Das dauert bei vielen Mails."),
            Point("Posteingang und Systemordner bleiben immer stehen, ebenso Ordner mit neuen Mails oder nicht ausgewählten Unterordnern."),
            Point("Wer im Archiv verschiebt, muss nichts neu archivieren: Mails, die noch auf dem Server liegen, gelten dort weiter als archiviert. Der alte Ordner bleibt auf der Festplatte stehen, wird aber ohne Mails nicht mehr angezeigt."),
            Point("Schon archivierte Mails, die auf dem Server verschoben werden, gelten am neuen Platz als nicht archiviert. Beim nächsten Archivieren kommen sie noch einmal ins Archiv, dann unter dem neuen Ordner."),
        ]),
        new("Ordnerstruktur planen",
        [
            Text("Das Baumsymbol in der Titelleiste öffnet die Ordnerstruktur. Dort legst du fest, welche Ordner es geben soll und was hineingehört. Änderungen werden sofort gespeichert."),
            Step(1, "Mit „Neuer Ordner“ und „Unterordner“ die Struktur anlegen, rechts Name und Beschreibung eintragen. „Importieren…“ lädt eine Struktur aus einer Datei, „Exportieren…“ speichert sie."),
            Step(2, "Bei „Abgleichen mit“ ein Konto wählen, auf dem Server oder im Archiv. Jeder Ordner zeigt dann, ob er vorhanden ist oder fehlt."),
            Step(3, "Haken bei Ordnern entfernen, die dieses Konto nicht braucht, und „Fehlende anlegen…“ wählen."),
            Point("Der Abgleich ändert keine vorhandenen Ordner und Mails. Groß- und Kleinschreibung spielt keine Rolle, damit keine doppelten Ordner entstehen."),
            Point("„Entfernen“ und Umbenennen gelten nur für die Struktur, nicht für die Konten."),
            Point("Leere Ordner im Archiv werden nur angezeigt, wenn sie zur Struktur gehören."),
        ]),
        new("Mails mit Regeln sortieren",
        [
            Text("Das Filtersymbol in der Titelleiste öffnet die Regeln. Eine Regel sagt, für welche Mails sie gilt und was mit ihnen geschieht. Regeln laufen nur, wenn du sie startest."),
            Step(1, "„Neue Regel“ wählen und unter „Formular“, „Grafisch“ oder „Code“ ausfüllen. Alle zeigen dieselbe Regel. Änderungen werden sofort gespeichert."),
            Step(2, "Unter „Probelauf“ wählen, um welche Mails es geht, und „Probelauf starten“. Er zeigt für jede Mail Ergebnis und Grund und ändert nichts."),
            Step(3, "„… Mails ausführen“ erledigt genau die Mails der gewählten Kachel, zum Beispiel erst einmal nur die einer Regel."),
            Point("Die Reihenfolge zählt: Die oberste Regel, die eine Mail verschiebt, archiviert, in den Papierkorb legt oder im Ordner lässt, gewinnt. Markieren und Kopieren beenden die Suche nicht."),
            Point("Suchtexte mit Komma trennen; einer davon genügt. Groß- und Kleinschreibung spielt keine Rolle. Ein Text mit Komma gehört in Anführungszeichen."),
            Point("In der Grafik verbindest du Bausteine, indem du vom Punkt am rechten Rand auf den nächsten Baustein ziehst. Entf löscht den ausgewählten Baustein, die Pfeiltasten verschieben ihn."),
            Point("Wo ein neuer Baustein hinkommt, bestimmst du vorher: Klicke auf eine Linie, dann kommt er dazwischen, oder auf einen Ein- oder Ausgang, dann wird er dort angeschlossen. Die Zeile über der Grafik nennt die Stelle. Entf löscht eine ausgewählte Verbindung."),
            Point("Mehrere Bausteine wählst du mit einem Rahmen bei gedrückter Maustaste oder mit Strg und Klick aus. Sie lassen sich gemeinsam verschieben und löschen."),
            Point("Grün steht für „ja“, Rot für „nein“. Ein Klick auf das Wort an einer Bedingung schaltet sie um, so probierst du die Regel ohne Mails aus."),
            Point("Das Mausrad zoomt, die rechte Maustaste verschiebt den Ausschnitt."),
            Point("„+ Bedingung“ zeigt alles, was sich prüfen lässt: Betreff, Absender, Empfänger, Text, Datum, Alter, Größe, Anhang, ungelesen, markiert, archiviert, Kontakt und Kopfzeile. Größe und Alter gehen auch „zwischen“ zwei Werten. Beim Datum genügt „Von“ oder „Bis“; beide Tage zählen mit."),
            Point("Jede Bedingung ist in der Grafik ein eigener Baustein. Ihr Ergebnis geht direkt oder über „UND“, „ODER“ und „NICHT“ von unten in das „Wenn“. Es darf auch an mehrere Bausteine gehen. Durchgezogene Linien sind der Weg der Mail, gestrichelte die Ergebnisse."),
            Point("Die Größe eines Bausteins änderst du an seiner Ecke unten rechts oder mit Umschalt und den Pfeiltasten. Ein Doppelklick auf die Ecke passt ihn dem Text an."),
            Point("„Code“ zeigt die Regel in der Schreibweise von Python. Text ohne Fehler gilt sofort; bei einem Fehler steht oben die Zeile, und die Regel bleibt, wie sie war. Kommentare mit „#“ werden nicht gespeichert."),
            Point("„Exportieren…“ und „Importieren…“ kennen zwei Dateitypen: *.json ist das eigene Format mit den Plätzen der Bausteine, *.py ist Code, den du auch in einem anderen Editor bearbeiten kannst."),
            Point("Fehlt ein Zielordner oder ist etwas nicht bekannt, bleibt die Mail unberührt. Fehlende Ordner legst du in der Ordnerstruktur an."),
            Point("Ein Kontakt ist jemand, dem du schon geschrieben hast. Das Programm liest dafür die gesendeten Mails; die Liste bleibt auf deinem PC."),
            Point("„Archivieren“ löscht eine Mail erst vom Server, wenn ihre vollständige Kopie geprüft ist. Endgültig löschen kann eine Regel nicht."),
            Point("Die Ordnerstruktur zeigt, wie viele Regeln einen Ordner verwenden. Ein Klick darauf listet sie auf und öffnet sie. Wird ein Ordner dort umbenannt, passen sich die Regeln an."),
        ]),
        new("Löschen und Server aufräumen",
        [
            Point("„Endgültig löschen…“ löscht die angehakten Mails ohne Papierkorb, je nach Ansicht auf dem Server oder im Archiv. Das lässt sich nicht rückgängig machen."),
            Point("Auf dem Server nennt die Rückfrage, wie viele der Mails nicht im Archiv und danach verloren sind."),
            Point("„Server aufräumen…“ löscht alte Mails, die schon im Archiv liegen. Zuerst zeigt eine Vorschau, welche das sind."),
        ]),
        new("Archiv sichern und prüfen",
        [
            Text("Jede Mail ist eine eigene EML-Datei im Archivordner, sortiert wie auf dem Server. Andere Mailprogramme können diese Dateien öffnen."),
            Point("Nach dem Archivieren ist das Archiv oft die einzige Kopie. Der Archivordner gehört deshalb in deine Datensicherung."),
            Point("Das Schildsymbol in der Titelleiste prüft, ob alle Dateien noch unverändert sind."),
            Point("Nur ein PC sollte in denselben Archivordner archivieren. Lesen kann ihn auch ein anderer PC."),
        ]),
        new("Thunderbird aufräumen",
        [
            Text("Thunderbird merkt sich Mails und Ordner auf dem PC. Nach dem Archivieren zeigt es deshalb manchmal gelöschte Mails oder graue Ordner."),
            Step(1, "In der Titelleiste „Thunderbird aufräumen“ wählen (Symbol mit Brief und Pfeilen)."),
            Step(2, "Konto und Umfang wählen. „Graue Ordner entfernen“ geht schnell; „Gelöschte Mails entfernen“ lässt Thunderbird das Konto neu laden."),
            Step(3, "Ist Thunderbird offen, fragt das Programm, ob es geschlossen werden darf. Danach startet es Thunderbird wieder."),
            Point("Die bisherige Kopie bleibt im Thunderbird-Profil im Ordner „ImapMail-Sicherung_…“. Wenn in Thunderbird alles stimmt, kann dieser Ordner gelöscht werden."),
            Point("Leitet ein Filter in Thunderbird Mails in einen gelöschten Ordner, muss er dort angepasst werden."),
        ]),
        new("Wenn etwas nicht klappt",
        [
            Point("Anmeldung abgelehnt: Benutzername und Passwort prüfen und beim Anbieter nach App-Passwort und IMAP-Freischaltung sehen."),
            Point("Archivordner nicht gefunden: Netzlaufwerk oder NAS verbinden und den Ordner über das Ordnersymbol erneut wählen."),
            Point("Mail blieb auf dem Server: Die Meldung oben nennt den Ordner und den Grund. Ein neuer Lauf versucht es noch einmal."),
            Point("Einzelheiten stehen im Protokoll. Das Info-Symbol in der Titelleiste zeigt, wo es liegt."),
        ]),
    ];

    private static HelpLine Text(string text) => new(string.Empty, text);

    private static HelpLine Point(string text) => new("•", text);

    private static HelpLine Step(int number, string text) => new($"{number}.", text);
}
