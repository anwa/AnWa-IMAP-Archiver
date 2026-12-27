using System.Text;

using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;
using AnWaImapArchiver.Core.Services;

using Microsoft.Extensions.Logging.Abstractions;

namespace AnWaImapArchiver.Core.Tests;

public sealed class IndexAndNameTests : IDisposable
{
    private const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private readonly TestArchive _test = new();

    public void Dispose() => _test.Dispose();

    [Fact]
    public async Task Search_covers_subject_sender_body_and_attachments()
    {
        _test.Inbox.Add("Stromrechnung", body: "Ihr Abschlag beträgt 80 Euro", ageInDays: 3);
        _test.Inbox.Add("Urlaub", body: "Bilder anbei", attachment: "Strand-Foto.jpg", ageInDays: 2);
        _test.Inbox.Add("Termin", sender: "Zahnarzt Müller <praxis@example.org>", ageInDays: 1);
        await _test.RunAsync();

        Assert.Equal(["Stromrechnung"], Find("strom abschlag"));
        Assert.Equal(["Urlaub"], Find("strand-foto"));
        Assert.Equal(["Termin"], Find("muller"));
        Assert.Equal(["Termin", "Urlaub", "Stromrechnung"], Find(""));
        Assert.Empty(Find("strom urlaub"));
        Assert.Equal(["Urlaub"], _test.Archive.Index.Search(new SearchRequest(OnlyWithAttachments: true)).Messages.Select(m => m.Subject));
        SearchResult limited = _test.Archive.Index.Search(new SearchRequest(Limit: 1));
        Assert.Equal((1, 3), (limited.Messages.Count, limited.TotalCount));
    }

    [Theory]
    [InlineData("\"")]
    [InlineData("a\" OR b*")]
    [InlineData("NEAR(x y) AND -z:")]
    [InlineData("***")]
    public void Any_input_is_a_valid_search(string text) => Assert.Equal(0, _test.Archive.Index.Search(new SearchRequest(text)).TotalCount);

    [Fact]
    public void File_name_is_valid_and_can_be_read_back()
    {
        string name = ArchiveNames.MessageFile(DateTimeOffset.Now, "AW: a/b\\c <d>\t\"e\" \u202Efdp.exe " + new string('x', 300), 12, 4294967295, Hash);

        Assert.Equal(-1, name.IndexOfAny(Path.GetInvalidFileNameChars()));
        Assert.DoesNotContain('\u202E', name);
        Assert.True(name.Length < 130);
        Assert.Equal(new MessageOrigin(12, 4294967295, Hash[..12]), ArchiveNames.ParseMessageFile(name));
        Assert.Null(ArchiveNames.ParseMessageFile("Eigene Datei.eml"));
    }

    [Theory]
    [InlineData("CON", "_CON")]
    [InlineData("a:b.", "a_b")]
    [InlineData("..", "_")]
    [InlineData("", "_")]
    public void Folder_names_are_valid_for_windows(string name, string expected) => Assert.Equal(expected, ArchiveNames.Folder(name));

    [Fact]
    public void Html_is_reduced_to_its_text() =>
        Assert.Equal("Hallo Welt & mehr\nZeile 2", MessageContent.HtmlToText("<html><head><style>p{}</style><title>T</title></head><body><script>x()</script><p>Hallo  <b>Welt</b> &amp; mehr</p>Zeile&nbsp;2</body></html>"));

    [Fact]
    public async Task Attachment_is_saved_decoded()
    {
        _test.Inbox.Add("Mit Anhang", attachment: "a.bin");
        await _test.RunAsync();
        string file = Assert.Single(_test.Files);
        string target = Path.Combine(_test.Root, "a.bin");

        MessageAttachment attachment = Assert.Single(MessageContent.Read(file).Attachments);
        MessageContent.SaveAttachment(File.ReadAllBytes(file), attachment.Index, target);

        Assert.Equal("a.bin", attachment.FileName);
        Assert.Equal("Inhalt des Anhangs", Encoding.UTF8.GetString(await File.ReadAllBytesAsync(target, TestContext.Current.CancellationToken)));
    }

    [Fact]
    public void Accounts_are_saved_without_limit_and_a_damaged_file_is_set_aside()
    {
        var location = new Location(Path.Combine(_test.Root, "data"));
        var store = new AccountStore(NullLogger<AccountStore>.Instance, location);
        MailAccount[] accounts = [.. Enumerable.Range(0, 200).Select(i => new MailAccount { Name = $"Konto {i}", Host = "imap.example.org", UserName = $"u{i}", ExcludedFolders = i == 0 ? null : ["Spam"] })];

        store.Save(accounts);
        IReadOnlyList<MailAccount> loaded = store.Load(out string? problem);

        Assert.Null(problem);
        Assert.Equal(accounts.Select(a => (a.Id, a.Name, a.UserName)), loaded.Select(a => (a.Id, a.Name, a.UserName)));
        Assert.Null(loaded[0].ExcludedFolders);
        Assert.Equal(["Spam"], loaded[1].ExcludedFolders);

        File.WriteAllText(Path.Combine(location.DirectoryPath, AccountStore.FileName), "{ broken");
        Assert.Empty(store.Load(out problem));
        Assert.NotNull(problem);
        Assert.Single(Directory.GetFiles(location.DirectoryPath, "*.defekt-*"));
    }

    [Fact]
    public void Password_is_stored_in_the_windows_credential_manager()
    {
        var store = new WindowsCredentialStore();
        var id = Guid.NewGuid();
        try
        {
            Assert.Null(store.Read(id));
            store.Write(id, "test", FakeImapServer.Password);
            Assert.Equal(FakeImapServer.Password, store.Read(id));
        }
        finally
        {
            store.Delete(id);
        }

        Assert.Null(store.Read(id));
    }

    private IEnumerable<string> Find(string text) => _test.Archive.Index.Search(new SearchRequest(text)).Messages.Select(m => m.Subject);

    private sealed class Location(string path) : IUserDataLocation
    {
        public string DirectoryPath { get; } = path;
    }
}
