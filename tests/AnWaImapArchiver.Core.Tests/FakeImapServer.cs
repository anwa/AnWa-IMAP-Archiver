using System.Globalization;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;

using MimeKit;
using MimeKit.Utils;

namespace AnWaImapArchiver.Core.Tests;

/// <summary>A message of the <see cref="FakeImapServer"/>.</summary>
public sealed class FakeMessage(uint uid, byte[] content, DateTimeOffset received, string flags)
{
    public uint Uid { get; } = uid;

    public byte[] Content { get; } = content;

    public DateTimeOffset Received { get; } = received;

    public HashSet<string> Flags { get; } = [.. flags.Split(' ', StringSplitOptions.RemoveEmptyEntries)];
}

/// <summary>A folder of the <see cref="FakeImapServer"/>; the name is written as on the wire (modified UTF-7).</summary>
public sealed class FakeFolder(string name, string attributes = "")
{
    private uint _nextUid = 1;

    public string Name { get; } = name;

    public string Attributes { get; } = attributes;

    public uint UidValidity { get; set; } = 1000;

    public List<FakeMessage> Messages { get; } = [];

    public FakeMessage Add(string subject, string body = "Hallo", int ageInDays = 0, string flags = "\\Seen", string? attachment = null, bool withMessageId = true, string? html = null, string sender = "Erika Beispiel <erika@example.org>", string? header = null)
    {
        DateTimeOffset date = DateTimeOffset.UtcNow.AddDays(-ageInDays);
        var message = new MimeMessage { Subject = subject, Date = date };
        message.From.Add(MailboxAddress.Parse(sender));
        message.To.Add(new MailboxAddress("Max Muster", "max@example.org"));
        var builder = new BodyBuilder { TextBody = body, HtmlBody = html };
        if (attachment is not null)
        {
            builder.Attachments.Add(attachment, "Inhalt des Anhangs"u8.ToArray());
        }

        message.Body = builder.ToMessageBody();
        if (header is not null)
        {
            message.Headers.Add(header, "<https://example.org/>");
        }

        if (withMessageId)
        {
            message.MessageId = MimeUtils.GenerateMessageId("example.org");
        }
        else
        {
            message.Headers.Remove(HeaderId.MessageId);
        }

        using var stream = new MemoryStream();
        FormatOptions format = FormatOptions.Default.Clone();
        format.NewLineFormat = NewLineFormat.Dos;
        message.WriteTo(format, stream);
        return AddRaw(stream.ToArray(), date, flags);
    }

    public FakeMessage AddRaw(byte[] content, DateTimeOffset received, string flags = "\\Seen")
    {
        var message = new FakeMessage(_nextUid++, content, received, flags);
        Messages.Add(message);
        return message;
    }

    /// <summary>Gives all messages new numbers, as after a move of the mailbox.</summary>
    public void Renumber(uint uidValidity)
    {
        UidValidity = uidValidity;
        _nextUid = 501;
        FakeMessage[] old = [.. Messages];
        Messages.Clear();
        foreach (FakeMessage message in old)
        {
            AddRaw(message.Content, message.Received, string.Join(' ', message.Flags));
        }
    }
}

/// <summary>
/// A small IMAP server on the loopback interface with the commands the archiver uses. The tests run the real IMAP
/// client against it and never contact another host.
/// </summary>
public sealed class FakeImapServer : IDisposable
{
    public const string UserName = "max@example.org";
    public const string Password = "test-only \"ä\\";

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly X509Certificate2? _certificate;

    public FakeImapServer(X509Certificate2? certificate = null, int port = 0)
    {
        _certificate = certificate;
        if (port != 0)
        {
            _listener = new TcpListener(IPAddress.Loopback, port);
        }

        _listener.Start();
        _ = AcceptAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// <summary>User that can log in; two servers with different users are two mailboxes.</summary>
    public string User { get; init; } = UserName;

    public bool SupportsUidPlus { get; init; } = true;

    public bool SupportsMove { get; init; } = true;

    public List<FakeFolder> Folders { get; } = [];

    /// <summary>Subscribed folder names, which may no longer exist.</summary>
    public List<string> Subscriptions { get; } = [];

    /// <summary>All received command lines without the login.</summary>
    public List<string> Commands { get; } = [];

    /// <summary>UIDs whose download the server refuses.</summary>
    public HashSet<uint> BrokenUids { get; } = [];

    /// <summary>Closes the connection after this number of downloads.</summary>
    public int? DropAfterDownloads { get; set; }

    /// <summary>Added to the reported sizes, for servers that report wrong ones.</summary>
    public int SizeError { get; set; }

    /// <summary>Answers CREATE for this folder with NO.</summary>
    public string? RefusedFolder { get; set; }

    /// <summary>Answers UNSUBSCRIBE with NO.</summary>
    public bool RefuseUnsubscribe { get; set; }

    /// <summary>Refuses APPEND after this number of messages, like a full mailbox.</summary>
    public int? FullAfterAppends { get; set; }

    /// <summary>Changes every appended message, as some servers do.</summary>
    public bool ChangesAppended { get; set; }

    /// <summary>Closes the connection before this command is answered, once.</summary>
    public string? DropOnceBefore { get; set; }

    /// <summary>Delay per download, for watching the progress.</summary>
    public TimeSpan Delay { get; init; }

    public FakeFolder Add(string name, string attributes = "")
    {
        var folder = new FakeFolder(name, attributes);
        Folders.Add(folder);
        return folder;
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        _stop.Dispose();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                _ = ServeAsync(await _listener.AcceptTcpClientAsync(_stop.Token));
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // The test is over.
        }
    }

    private async Task ServeAsync(TcpClient tcp)
    {
        using (tcp)
        {
            try
            {
                Stream stream = tcp.GetStream();
                if (_certificate is not null)
                {
                    var ssl = new SslStream(stream);
                    await ssl.AuthenticateAsServerAsync(_certificate);
                    stream = ssl;
                }

                await TalkAsync(stream);
            }
            catch (Exception ex) when (ex is IOException or SocketException or System.Security.Authentication.AuthenticationException)
            {
                // The client has closed the connection.
            }
        }
    }

    private async Task TalkAsync(Stream stream)
    {
        FakeFolder? selected = null;
        int downloads = 0;
        int appended = 0;
        await SendAsync("* OK ready\r\n");
        while (await ReadLineAsync(stream) is { } line)
        {
            // The content of a message is binary.
            if (Regex.Match(line, @"^(\S+) APPEND ""?(.+?)""? \((.*?)\) ""(.+?)"" \{(\d+)(\+?)\}$") is { Success: true } append)
            {
                await SendAsync(append.Groups[6].Length == 0 ? "+ go\r\n" : string.Empty);
                byte[] content = new byte[int.Parse(append.Groups[5].Value, CultureInfo.InvariantCulture)];
                await stream.ReadExactlyAsync(content);
                await ReadLineAsync(stream);
                lock (Commands)
                {
                    Commands.Add($"APPEND {append.Groups[2].Value} ({append.Groups[3].Value})");
                }

                if (appended++ >= FullAfterAppends)
                {
                    await SendAsync($"{append.Groups[1].Value} NO [OVERQUOTA] mailbox is full\r\n");
                    continue;
                }

                FakeFolder target = Folders.First(f => f.Name == append.Groups[2].Value);
                FakeMessage stored = target.AddRaw(ChangesAppended ? [.. "X-Changed: yes\r\n"u8, .. content] : content,
                    DateTimeOffset.ParseExact(append.Groups[4].Value.Trim(), "d-MMM-yyyy HH:mm:ss zzz", CultureInfo.InvariantCulture), append.Groups[3].Value);
                await SendAsync((selected == target ? $"* {target.Messages.Count} EXISTS\r\n" : string.Empty) + $"{append.Groups[1].Value} OK [APPENDUID {target.UidValidity} {stored.Uid}] done\r\n");
                continue;
            }

            // Literals of the client, for example for a password that is not ASCII.
            while (Regex.Match(line, @"\{(\d+)(\+?)\}$") is { Success: true } literal)
            {
                if (literal.Groups[2].Length == 0)
                {
                    await SendAsync("+ go\r\n");
                }

                byte[] data = new byte[int.Parse(literal.Groups[1].Value, CultureInfo.InvariantCulture)];
                await stream.ReadExactlyAsync(data);
                string text = Encoding.UTF8.GetString(data).Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
                line = line[..literal.Index] + "\"" + text + "\"" + await ReadLineAsync(stream);
            }

            string[] parts = line.Split(' ', 3);
            string tag = parts[0];
            string command = parts[1].ToUpperInvariant();
            string arguments = parts.Length > 2 ? parts[2] : string.Empty;
            if (command == "UID")
            {
                string[] uid = arguments.Split(' ', 2);
                command = "UID " + uid[0].ToUpperInvariant();
                arguments = uid[1];
            }

            if (command != "LOGIN")
            {
                lock (Commands)
                {
                    Commands.Add($"{command} {arguments}");
                }
            }

            if (DropOnceBefore == command)
            {
                DropOnceBefore = null;
                return;
            }

            switch (command)
            {
                case "CAPABILITY":
                    await SendAsync($"* CAPABILITY IMAP4rev1 SPECIAL-USE{(SupportsUidPlus ? " UIDPLUS" : string.Empty)}{(SupportsMove ? " MOVE" : string.Empty)}\r\n{tag} OK done\r\n");
                    break;
                case "LOGIN":
                    string expected = $"{User}|{Password}";
                    string given = string.Join('|', Regex.Matches(arguments, "\"((?:[^\"\\\\]|\\\\.)*)\"|(\\S+)")
                        .Select(m => m.Groups[2].Success ? m.Value : Regex.Replace(m.Groups[1].Value, @"\\(.)", "$1")));
                    await SendAsync(given == expected ? $"{tag} OK done\r\n" : $"{tag} NO [AUTHENTICATIONFAILED] wrong\r\n");
                    break;
                case "LSUB":
                    await SendAsync(string.Concat(Subscriptions.Select(s => $"* LSUB () \"/\" \"{s}\"\r\n")) + $"{tag} OK done\r\n");
                    break;
                case "LIST":
                    await SendAsync(List(arguments) + $"{tag} OK done\r\n");
                    break;
                case "SELECT" or "EXAMINE":
                    selected = Folders.FirstOrDefault(f => f.Name == arguments.Trim('"') && !f.Attributes.Contains("Noselect", StringComparison.Ordinal));
                    await SendAsync(selected is null ? $"{tag} NO unknown\r\n"
                        : $"* FLAGS (\\Seen \\Deleted \\Flagged)\r\n* {selected.Messages.Count} EXISTS\r\n* 0 RECENT\r\n* OK [PERMANENTFLAGS (\\Seen \\Deleted \\Flagged)] ok\r\n* OK [UIDVALIDITY {selected.UidValidity}] ok\r\n{tag} OK [{(command == "SELECT" ? "READ-WRITE" : "READ-ONLY")}] done\r\n");
                    break;
                case "UID SEARCH":
                    string text = Regex.Match(arguments, "TEXT \"?(.+?)\"?$").Groups[1].Value;
                    await SendAsync($"* SEARCH{string.Concat(selected!.Messages.Where(m => ContainsText(m, text)).Select(m => " " + m.Uid))}\r\n{tag} OK done\r\n");
                    break;
                case "UID FETCH":
                    string[] fetch = arguments.Split(' ', 2);
                    bool download = fetch[1].Contains("BODY.PEEK[]", StringComparison.Ordinal);
                    string[] headers = [.. Regex.Match(fetch[1], @"BODY\.PEEK\[HEADER\.FIELDS \((.*?)\)\]").Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(h => h.Trim('"'))];
                    if (!download && fetch[1].Contains("BODY[", StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException("The client would mark a message as read.");
                    }

                    FakeMessage[] wanted = InSet(selected!, fetch[0]);
                    if (download)
                    {
                        await Task.Delay(Delay);
                        if (downloads++ >= DropAfterDownloads)
                        {
                            return;
                        }

                        if (wanted.Any(m => BrokenUids.Contains(m.Uid)))
                        {
                            await SendAsync($"{tag} NO message is damaged\r\n");
                            break;
                        }
                    }

                    foreach (FakeMessage message in wanted)
                    {
                        int number = selected!.Messages.IndexOf(message) + 1;
                        if (download)
                        {
                            await SendAsync($"* {number} FETCH (UID {message.Uid} BODY[] {{{message.Content.Length}}}\r\n");
                            await stream.WriteAsync(message.Content);
                            await SendAsync(")\r\n");
                        }
                        else if (headers.Length > 0)
                        {
                            string found = string.Concat(MimeMessage.Load(new MemoryStream(message.Content)).Headers.Where(h => headers.Contains(h.Field, StringComparer.OrdinalIgnoreCase)).Select(h => $"{h.Field}: {h.Value}\r\n")) + "\r\n";
                            await SendAsync($"* {number} FETCH (UID {message.Uid} BODY[HEADER.FIELDS ({string.Join(' ', headers)})] {{{Encoding.UTF8.GetByteCount(found)}}}\r\n{found})\r\n");
                        }
                        else
                        {
                            await SendAsync($"* {number} FETCH (UID {message.Uid} FLAGS ({string.Join(' ', message.Flags)}) INTERNALDATE \"{message.Received.ToString("dd-MMM-yyyy HH:mm:ss", CultureInfo.InvariantCulture)} +0000\" RFC822.SIZE {message.Content.Length + SizeError}{(fetch[1].Contains("ENVELOPE", StringComparison.Ordinal) ? $" ENVELOPE {Envelope(message)}" : string.Empty)}{(fetch[1].Contains("BODYSTRUCTURE", StringComparison.Ordinal) ? $" BODYSTRUCTURE {Structure(message)}" : string.Empty)})\r\n");
                        }
                    }

                    await SendAsync($"{tag} OK done\r\n");
                    break;
                case "UID STORE":
                    foreach (FakeMessage message in InSet(selected!, arguments.Split(' ')[0]))
                    {
                        message.Flags.UnionWith(Regex.Match(arguments, @"\+FLAGS\S* \((.*?)\)").Groups[1].Value.Split(' '));
                    }

                    await SendAsync($"{tag} OK done\r\n");
                    break;
                case "UID EXPUNGE":
                    foreach (FakeMessage message in InSet(selected!, arguments).Where(m => m.Flags.Contains("\\Deleted")))
                    {
                        int number = selected!.Messages.IndexOf(message) + 1;
                        selected.Messages.Remove(message);
                        await SendAsync($"* {number} EXPUNGE\r\n");
                    }

                    await SendAsync($"{tag} OK done\r\n");
                    break;
                case "UID COPY" or "UID MOVE":
                    string[] copy = arguments.Split(' ', 2);
                    FakeFolder? to = Folders.FirstOrDefault(f => f.Name == copy[1].Trim('"'));
                    if (to is null)
                    {
                        await SendAsync($"{tag} NO [TRYCREATE] unknown\r\n");
                        break;
                    }

                    FakeMessage[] originals = InSet(selected!, copy[0]);
                    FakeMessage[] copies = [.. originals.Select(m => to.AddRaw(m.Content, m.Received, string.Join(' ', m.Flags)))];
                    string code = $"[COPYUID {to.UidValidity} {string.Join(',', originals.Select(m => m.Uid))} {string.Join(',', copies.Select(m => m.Uid))}]";
                    if (command == "UID MOVE")
                    {
                        await SendAsync($"* OK {code} moved\r\n");
                        foreach (FakeMessage message in originals)
                        {
                            int number = selected!.Messages.IndexOf(message) + 1;
                            selected.Messages.Remove(message);
                            await SendAsync($"* {number} EXPUNGE\r\n");
                        }
                    }

                    await SendAsync($"{tag} OK {(command == "UID COPY" ? code : string.Empty)} done\r\n");
                    break;
                case "CREATE" when arguments.Trim('"') == RefusedFolder:
                    await SendAsync($"{tag} NO not allowed\r\n");
                    break;
                case "CREATE":
                    Add(arguments.Trim('"').TrimEnd('/'));
                    await SendAsync($"{tag} OK done\r\n");
                    break;
                case "SUBSCRIBE":
                    Subscriptions.Add(arguments.Trim('"'));
                    await SendAsync($"{tag} OK done\r\n");
                    break;
                case "LOGOUT":
                    await SendAsync($"* BYE\r\n{tag} OK done\r\n");
                    return;
                case "DELETE":
                    int removed = Folders.RemoveAll(f => f.Name == arguments.Trim('"') && f.Messages.Count == 0);
                    await SendAsync(removed == 1 ? $"{tag} OK done\r\n" : $"{tag} NO not possible\r\n");
                    break;
                case "UNSUBSCRIBE":
                    await SendAsync(RefuseUnsubscribe ? $"{tag} NO not subscribed\r\n" : $"{tag} OK done\r\n");
                    Subscriptions.Remove(arguments.Trim('"'));
                    break;
                case "NOOP" or "UNSELECT" or "CLOSE":
                    await SendAsync($"{tag} OK done\r\n");
                    break;
                default:
                    await SendAsync($"{tag} BAD unknown\r\n");
                    break;
            }
        }

        async Task SendAsync(string text) => await stream.WriteAsync(Encoding.UTF8.GetBytes(text));
    }

    private string List(string arguments)
    {
        string pattern = Regex.Match(arguments, "(\"[^\"]*\"|\\S+)( RETURN.*)?$").Groups[1].Value.Trim('"');
        if (pattern.Length == 0)
        {
            return "* LIST (\\Noselect) \"/\" \"\"\r\n";
        }

        bool special = arguments.StartsWith("(SPECIAL-USE)", StringComparison.Ordinal);
        string regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*", StringComparison.Ordinal).Replace("%", "[^/]*", StringComparison.Ordinal) + "$";
        return string.Concat(Folders.Where(f => Regex.IsMatch(f.Name, regex) && (!special || f.Attributes.Length > 0))
            .Select(f => $"* LIST ({f.Attributes}) \"/\" \"{f.Name}\"\r\n"));
    }

    private static FakeMessage[] InSet(FakeFolder folder, string set)
    {
        (uint From, uint To)[] ranges = [.. set.Split(',').Select(r => r.Split(':')).Select(r => (uint.Parse(r[0], CultureInfo.InvariantCulture), r[^1] == "*" ? uint.MaxValue : uint.Parse(r[^1], CultureInfo.InvariantCulture)))];
        return [.. folder.Messages.Where(m => ranges.Any(r => m.Uid >= r.From && m.Uid <= r.To))];
    }

    private static string Envelope(FakeMessage message)
    {
        MimeMessage mime;
        try
        {
            mime = MimeMessage.Load(new MemoryStream(message.Content));
        }
        catch (FormatException)
        {
            return "(NIL NIL NIL NIL NIL NIL NIL NIL NIL NIL)";
        }

        string from = mime.From.Mailboxes.FirstOrDefault() is { } sender
            ? $"((\"{sender.Name}\" NIL \"{sender.LocalPart}\" \"{sender.Domain}\"))"
            : "NIL";
        string subject = Encoding.ASCII.GetString(Rfc2047.EncodeText(Encoding.UTF8, mime.Subject ?? string.Empty)).Replace("\"", "\\\"", StringComparison.Ordinal);
        string id = mime.MessageId is null ? "NIL" : $"\"<{mime.MessageId}>\"";
        return $"(NIL \"{subject}\" {from} {from} {from} ((\"Max Muster\" NIL \"max\" \"example.org\")) NIL NIL NIL {id})";
    }

    private static bool ContainsText(FakeMessage message, string text)
    {
        if (text.Length == 0)
        {
            return true;
        }

        MimeMessage mime = MimeMessage.Load(new MemoryStream(message.Content));
        return $"{mime.Subject}\n{mime.From}\n{mime.TextBody}".Contains(text, StringComparison.CurrentCultureIgnoreCase);
    }

    private static string Structure(FakeMessage message)
    {
        const string plain = "(\"TEXT\" \"PLAIN\" NIL NIL NIL \"7BIT\" 10 1 NIL NIL NIL NIL)";
        try
        {
            string attachments = string.Concat(MimeMessage.Load(new MemoryStream(message.Content)).Attachments.OfType<MimePart>()
                .Select(a => $"(\"APPLICATION\" \"OCTET-STREAM\" NIL NIL NIL \"BASE64\" 10 NIL (\"ATTACHMENT\" (\"FILENAME\" \"{a.FileName}\")) NIL NIL)"));
            return attachments.Length == 0 ? plain : $"({plain}{attachments} \"MIXED\" NIL NIL NIL NIL)";
        }
        catch (FormatException)
        {
            return plain;
        }
    }

    private static async Task<string?> ReadLineAsync(Stream stream)
    {
        var line = new List<byte>();
        byte[] one = new byte[1];
        while (await stream.ReadAsync(one) == 1)
        {
            if (one[0] == '\n')
            {
                return Encoding.UTF8.GetString([.. line]).TrimEnd('\r');
            }

            line.Add(one[0]);
        }

        return null;
    }
}
