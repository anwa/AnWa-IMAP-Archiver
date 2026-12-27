using System.Text;

using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;

namespace AnWaImapArchiver.Core.Tests;

public sealed class BrowsingTests : IDisposable
{
    private readonly TestArchive _test = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public void Dispose() => _test.Dispose();

    [Fact]
    public async Task Mailbox_shows_folders_sizes_mails_and_content_without_changing_anything()
    {
        FakeMessage first = _test.Inbox.Add("Rechnung", body: "Büromöbel", attachment: "a.pdf", flags: "");
        FakeMessage second = _test.Inbox.Add("Termin");
        await using var session = new MailboxSession(new ImapConnector(), _test.Account, FakeImapServer.Password);

        MailFolder folder = Assert.Single(await session.GetFoldersAsync(Cancellation));
        ServerFolder contents = await session.GetContentsAsync(folder, Cancellation);
        IReadOnlyList<ServerMessage> messages = await session.GetMessagesAsync(contents, null, Cancellation);
        IReadOnlyList<uint> found = await session.SearchTextAsync(contents, "büromöbel", Cancellation);
        byte[]? raw = await session.DownloadAsync(contents, 1, Cancellation);

        Assert.Equal(first.Content.Length + second.Content.Length, contents.Sizes.Values.Sum());
        ServerMessage message = messages.Single(m => m.Uid == 1);
        Assert.Equal(("Rechnung", true, false), (message.Subject, message.HasAttachments, message.IsSeen));
        Assert.Contains("max@example.org", message.Recipients, StringComparison.Ordinal);
        Assert.False(messages.Single(m => m.Uid == 2).HasAttachments);
        Assert.Equal([1u], found);
        Assert.Equal(first.Content, raw);
        Assert.Null(await session.DownloadAsync(contents, 99, Cancellation));
        Assert.Empty(first.Flags);
        Assert.DoesNotContain(_test.Server.Commands, c => c.StartsWith("SELECT", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Totals_cover_all_folders_and_change_nothing()
    {
        FakeMessage[] messages = [_test.Inbox.Add("Eins", flags: "", attachment: "a.pdf"), _test.Server.Add("Arbeit").Add("Zwei"), _test.Server.Add("Spam").Add("Drei")];
        _test.Server.Add("Behälter", "\\Noselect");
        await using var session = new MailboxSession(new ImapConnector(), _test.Account, FakeImapServer.Password);

        MailboxTotals totals = await session.GetTotalsAsync(Cancellation);

        Assert.Equal((4, 3L, messages.Sum(m => (long)m.Content.Length)), (totals.Folders, totals.Messages, totals.Bytes));
        Assert.Empty(messages[0].Flags);
        Assert.DoesNotContain(_test.Server.Commands, c => c.StartsWith("SELECT", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Closed_connection_is_opened_again()
    {
        _test.Inbox.Add("Eins");
        await using var session = new MailboxSession(new ImapConnector(), _test.Account, FakeImapServer.Password);
        MailFolder folder = Assert.Single(await session.GetFoldersAsync(Cancellation));
        _test.Server.DropOnceBefore = "EXAMINE";

        Assert.Single((await session.GetContentsAsync(folder, Cancellation)).Sizes);
    }

    [Fact]
    public void Selection_covers_everything_a_part_or_nothing()
    {
        var contents = new FolderContents(new Dictionary<long, long> { [1] = 10, [2] = 20, [3] = 30 });
        Assert.False(contents.State);
        contents.SelectAll(true);
        Assert.Equal((true, 60L), (contents.State, contents.SelectedSize));
        contents.Select(2, false);
        Assert.Equal((null, 40L), (contents.State, contents.SelectedSize));
        contents.Select(2, true);
        Assert.True(contents.State);
        contents.Select(99, true);
        Assert.Equal(3, contents.Selected.Count);
        contents.SelectAll(false);
        Assert.False(contents.State);

        var empty = new FolderContents(new Dictionary<long, long>());
        empty.SelectAll(true);
        Assert.True(empty.State);
    }

    [Fact]
    public void Html_mail_finds_its_own_pictures_and_reports_remote_ones()
    {
        const string mail = "Subject: x\r\nMIME-Version: 1.0\r\nContent-Type: multipart/related; boundary=b\r\n\r\n--b\r\nContent-Type: text/html; charset=utf-8\r\n\r\n<p>Hallo</p><img src=\"cid:logo@x\">REMOTE\r\n--b\r\nContent-Type: image/png; name=logo.png\r\nContent-ID: <logo@x>\r\nContent-Transfer-Encoding: base64\r\n\r\nAQID\r\n--b--\r\n";

        MailDocument local = MailDocument.Load(Encoding.UTF8.GetBytes(mail.Replace("REMOTE", "<a href=\"https://example.org\">Link</a>", StringComparison.Ordinal)));
        MailDocument remote = MailDocument.Load(Encoding.UTF8.GetBytes(mail.Replace("REMOTE", "<img src='https://example.org/pixel.gif'>", StringComparison.Ordinal)));

        Assert.Contains("https://mail.invalid/cid/logo%40x", local.Html, StringComparison.Ordinal);
        Assert.Equal([1, 2, 3], local.InlineParts["logo@x"].Data);
        Assert.Equal("Hallo", local.Content.Body.Split('\n')[0]);
        Assert.Empty(local.Content.Attachments);
        Assert.False(local.HasRemoteContent);
        Assert.True(remote.HasRemoteContent);
    }
}
