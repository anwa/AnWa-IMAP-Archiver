// Serves two mailboxes with invented mails on the loopback interface and writes the data folder that belongs to them.
//   DemoMailbox <work folder> <Light|Dark> <archive folder>
// The file "ready" in the work folder says that the servers run. "add" adds the new mails, "stop" ends the program.
// The test passwords go to the Windows Credential Manager under the account IDs below and are removed at the end.
using System.Globalization;
using System.Text.Json;

using AnWaImapArchiver.Core.Services;
using AnWaImapArchiver.Core.Tests;

using MimeKit;

string work = Path.GetFullPath(args[0]);
Guid[] ids = [new("00000015-0000-4000-8000-000000000001"), new("00000015-0000-4000-8000-000000000002")];
var passwords = new WindowsCredentialStore();

const string Max = "Max Mustermann <max@example.org>";
const string Erika = "Erika Beispiel <erika@example.org>";
const string Lena = "Lena Beispiel <lena@example.org>";
const string Tim = "Tim Muster <tim@example.org>";
const string Club = "Sportverein <verein@example.org>";
const string Shop = "Gartenmarkt <news@garten.example>";
const string Bike = "Fahrradladen <werkstatt@rad.example>";
const string Power = "Musterenergie <service@energie.example>";
string[] friends = [Erika, Lena, Tim];
var random = new Random(7);

using var home = new FakeImapServer { Delay = TimeSpan.FromMilliseconds(5) };
using var club = new FakeImapServer { User = "verein@example.org" };
FakeFolder inbox = home.Add("INBOX");
FakeFolder family = home.Add("Familie");
FakeFolder holiday = home.Add("Familie/Urlaub");
FakeFolder bills = home.Add("Rechnungen");
home.Add("Newsletter");
FakeFolder sent = home.Add("Gesendet", "\\Sent");
FakeFolder junk = home.Add("Spam", "\\Junk");
home.Add("Papierkorb", "\\Trash");

const string Bill = """
    <html><body style="font-family:Segoe UI,Arial"><h2 style="color:#3f51b5">Jahresabrechnung Strom</h2>
    <p>Guten Tag Max Mustermann,</p><p>deine Jahresabrechnung ist da. Den ausführlichen Beleg findest du im Anhang.</p>
    <table cellpadding="6"><tr><td>Verbrauch</td><td align="right">2.480 kWh</td></tr><tr><td>Abschläge</td><td align="right">912,00 €</td></tr>
    <tr><td>Rechnungsbetrag</td><td align="right">874,35 €</td></tr><tr><td><b>Gutschrift</b></td><td align="right"><b>37,65 €</b></td></tr></table>
    <p>Die Gutschrift wird mit dem nächsten Abschlag verrechnet.</p></body></html>
    """;

Mail(inbox, "Fotos vom Sommerfest", Erika, 8, "Hallo Max,\n\nhier sind die Fotos vom Sommerfest. Das Bild mit der Torte ist das schönste.\n\nViele Grüße\nErika", file: "Sommerfest.zip", kilobytes: 3100);
Mail(inbox, "Deine Vormerkung liegt bereit", "Stadtbücherei <info@buecherei.example>", 9, "Das vorgemerkte Buch liegt eine Woche für dich bereit.");
Mail(inbox, "Jahresabrechnung Strom", Power, 10, "Deine Jahresabrechnung ist da.", file: "Jahresabrechnung.pdf", kilobytes: 240, html: Bill);
Mail(inbox, "Wanderung am Samstag", Tim, 11, "Hallo Max,\n\nwir treffen uns um neun am Parkplatz. Denk an die Brotzeit.\n\nTim", "\\Seen \\Flagged");
Mail(inbox, "Dein Rad ist fertig", Bike, 12, "Du kannst dein Rad ab morgen abholen.");
Mail(inbox, "Rechnung Fahrradinspektion", Bike, 12, "Die Rechnung für die Inspektion findest du im Anhang.", file: "Rechnung.pdf", kilobytes: 88);
Mail(inbox, "Rezept für den Apfelkuchen", Lena, 15, "Hallo Max,\n\ndas Rezept hängt an. Mit Zimt schmeckt er noch besser.\n\nLena", file: "Apfelkuchen.pdf", kilobytes: 126);
Mail(inbox, "Kursprogramm Frühjahr", "Volkshochschule <kurse@vhs.example>", 17, "Das neue Kursprogramm ist da.", file: "Kursprogramm.pdf", kilobytes: 4000, isList: true);
Mail(inbox, "Termin für die Heizungswartung", "Hausverwaltung <buero@haus.example>", 19, "Die Wartung findet am Vormittag statt.");
Mail(inbox, "Angebote der Woche", Shop, 20, "Alles für den Garten.", isList: true);
Mail(inbox, "Neue Bücher für den Winter", "Buchladen <news@buch.example>", 21, "Unsere Empfehlungen für lange Abende.", isList: true);
Mail(inbox, "Geburtstag von Oma", Erika, 23, "Hallo Max,\n\nwollen wir zusammen ein Geschenk besorgen?\n\nErika");

string[] topics = ["Treffen im Garten", "Schulfest", "Umzug von Lena", "Alte Fotos", "Besuch am Wochenende", "Familienfoto", "Stammbaum", "Kuchen für das Fest", "Oma hat angerufen"];
for (int n = 0; n < 27; n++)
{
    Mail(family, topics[n % 9], friends[n % 3], 40 + (n * 61), "Hallo Max,\n\nmelde dich, wenn du Zeit hast.\n\nViele Grüße", n == 2 ? "\\Seen \\Flagged" : "\\Seen", n % 9 == 3 ? "Fotos.zip" : null, 1800);
}

for (int n = 0; n < 12; n++)
{
    bool isBooking = n % 2 == 0;
    Mail(holiday, isBooking ? "Buchung Ferienhaus am See" : "Bilder vom See", isBooking ? "Ferienhaus <info@ferien.example>" : friends[n % 3], 150 + (n * 140), isBooking ? "Guten Tag,\n\ndas Ferienhaus ist für dich gebucht. Den Schlüssel bekommst du bei der Anreise." : "Hallo Max,\n\nhier sind die Bilder vom See.", file: isBooking ? "Buchung.pdf" : "Bilder.zip", kilobytes: isBooking ? 180 : 2600);
}

for (int n = 0; n < 40; n++)
{
    int days = 25 + (30 * n);
    string month = DateTime.Now.AddDays(-days).ToString("MM/yyyy", CultureInfo.InvariantCulture);
    bool isPhone = n % 2 == 0;
    Mail(bills, $"Rechnung {(isPhone ? "Telefon" : "Strom")} {month}", isPhone ? "Mustertelefon <rechnung@telefon.example>" : Power, days, "Die Rechnung findest du im Anhang.", file: "Rechnung.pdf", kilobytes: 150 + (n * 3));
}

for (int n = 0; n < 14; n++)
{
    Mail(sent, "Re: " + topics[n % 9], Max, 30 + (n * 50), "Danke, ich melde mich.", to: friends[n % 3]);
}

Mail(junk, "Sie haben gewonnen", "Gewinnspiel <x@gewinn.example>", 3, "Klicken Sie hier.", "");

FakeFolder clubInbox = club.Add("INBOX");
FakeFolder members = club.Add("Mitglieder");
club.Add("Protokolle");
for (int n = 0; n < 9; n++)
{
    Mail(clubInbox, $"Anfrage zum Training {n + 1}", friends[n % 3], 5 + (n * 9), "Wann ist das nächste Training?", to: Club);
    Mail(members, $"Beitrittserklärung {n + 1}", friends[n % 3], 100 + (n * 40), "Die Erklärung hängt an.", file: "Antrag.pdf", kilobytes: 90, to: Club);
}

// Thunderbird offers to clean up folders that are subscribed but no longer exist.
home.Subscriptions.AddRange(["INBOX", "Gesendet", "Rechnungen", "Alt", "Alt/2019"]);

string data = Directory.CreateDirectory(Path.Combine(work, "data")).FullName;
foreach (string file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "data")))
{
    File.Copy(file, Path.Combine(data, Path.GetFileName(file)), overwrite: true);
}

var json = new JsonSerializerOptions { WriteIndented = true };
File.WriteAllText(Path.Combine(data, "accounts.json"), JsonSerializer.Serialize(new[] { Account(0, "Privat", home), Account(1, "Verein", club) }, json));
File.WriteAllText(Path.Combine(data, "settings.json"), JsonSerializer.Serialize(new { Theme = args[1], ArchiveDirectory = args[2] }, json));

string profile = Path.Combine(work, "thunderbird", "Profiles", "demo.default");
foreach (string folder in new[] { "imap.example.org", "imap.example.net" })
{
    File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(profile, "ImapMail", folder)).FullName, "INBOX"), new string('x', 40_000));
}

File.WriteAllText(Path.Combine(profile, "prefs.js"), $"""
    user_pref("mail.server.server1.type", "imap");
    user_pref("mail.server.server1.directory-rel", "[ProfD]ImapMail/imap.example.org");
    user_pref("mail.server.server1.hostname", "127.0.0.1");
    user_pref("mail.server.server1.userName", "{home.User}");
    user_pref("mail.server.server2.type", "imap");
    user_pref("mail.server.server2.directory-rel", "[ProfD]ImapMail/imap.example.net");
    user_pref("mail.server.server2.hostname", "imap.example.net");
    user_pref("mail.server.server2.userName", "werkstatt@example.net");
    """);

try
{
    passwords.Write(ids[0], home.User, FakeImapServer.Password);
    passwords.Write(ids[1], club.User, FakeImapServer.Password);
    File.WriteAllText(Path.Combine(work, "ready"), "");
    bool isAdded = false;
    while (!File.Exists(Path.Combine(work, "stop")))
    {
        await Task.Delay(200);
        if (isAdded || !File.Exists(Path.Combine(work, "add")))
        {
            continue;
        }

        isAdded = true;
        Mail(inbox, "Treffen am Freitag?", Tim, 1, "Hallo Max,\n\nhast du am Freitag Zeit?\n\nTim", "");
        Mail(inbox, "Rechnung Gartenmöbel", "Gartenmarkt <kasse@garten.example>", 2, "Danke für deinen Einkauf. Die Rechnung hängt an.", "", "Rechnung.pdf", 210);
        Mail(inbox, "Winterangebote", Shop, 3, "Alles für den Winter.", "", isList: true);
    }
}
finally
{
    passwords.Delete(ids[0]);
    passwords.Delete(ids[1]);
}

object Account(int number, string name, FakeImapServer server) => new { Id = ids[number], Name = name, Host = "127.0.0.1", server.Port, Security = "None", UserName = server.User, VerifyCertificate = true };

void Mail(FakeFolder folder, string subject, string from, int days, string text, string flags = "\\Seen", string? file = null, int kilobytes = 0, string? html = null, bool isList = false, string to = Max)
{
    DateTimeOffset date = new DateTimeOffset(DateTime.Today).AddDays(-days).AddHours(8 + random.Next(11)).AddMinutes(random.Next(60));
    var message = new MimeMessage { Subject = subject, Date = date, MessageId = $"{Guid.NewGuid():N}@example.org" };
    message.From.Add(MailboxAddress.Parse(from));
    message.To.Add(MailboxAddress.Parse(to));
    if (isList)
    {
        message.Headers.Add("List-Unsubscribe", "<https://example.org/>");
    }

    var body = new BodyBuilder { TextBody = text, HtmlBody = html };
    if (file is not null)
    {
        byte[] content = new byte[kilobytes * 760];
        random.NextBytes(content);
        body.Attachments.Add(file, content);
    }

    message.Body = body.ToMessageBody();
    using var stream = new MemoryStream();
    FormatOptions format = FormatOptions.Default.Clone();
    format.NewLineFormat = NewLineFormat.Dos;
    message.WriteTo(format, stream);
    folder.AddRaw(stream.ToArray(), date, flags);
}
