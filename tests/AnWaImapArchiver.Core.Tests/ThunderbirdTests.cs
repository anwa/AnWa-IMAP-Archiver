using AnWaImapArchiver.Core.Thunderbird;

namespace AnWaImapArchiver.Core.Tests;

public sealed class ThunderbirdTests : IDisposable
{
    private static readonly DateTime s_now = new(2026, 12, 27, 15, 0, 0);
    private readonly string _root = Path.Combine(Path.GetTempPath(), "AnWaImapArchiver.Tests", Guid.NewGuid().ToString("N"));
    private readonly string _profile;

    public ThunderbirdTests()
    {
        _profile = Path.Combine(_root, "Profiles", "x.default");
        foreach (string server in new[] { "imap.a.de", "imap.a-1.de", "alt.de" })
        {
            Write($@"ImapMail\{server}\msgFilterRules.dat", "rules " + server);
            Write($@"ImapMail\{server}\INBOX", "mail");
            Write($@"ImapMail\{server}\INBOX.sbd\Alt.msf", "old");
            Write($@"ImapMail\{server}.msf", "root");
        }

        Write(@"Mail\Local Folders\Keep", "local");
        Write("folderCache.json", "{}");
        Write("parent.lock", string.Empty);
        Write("prefs.js", """
            user_pref("mail.server.server1.type", "imap");
            user_pref("mail.server.server1.directory-rel", "[ProfD]ImapMail/imap.a.de");
            user_pref("mail.server.server1.hostname", "imap.a.de");
            user_pref("mail.server.server1.userName", "Eins@a.de");
            user_pref("mail.server.server2.type", "none");
            user_pref("mail.server.server2.directory-rel", "[ProfD]Mail/Local Folders");
            user_pref("mail.server.server3.type", "imap");
            user_pref("mail.server.server3.directory-rel", "[ProfD]ImapMail/imap.a-1.de");
            user_pref("mail.server.server3.hostname", "imap.a.de");
            user_pref("mail.server.server3.userName", "zwei@a.de");
            user_pref("mail.server.server4.type", "imap");
            user_pref("mail.server.server4.directory-rel", "[ProfD]ImapMail/../Mail");
            """);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Only_configured_imap_accounts_with_a_usual_folder_are_found()
    {
        IReadOnlyList<ThunderbirdAccount> accounts = new ThunderbirdCache(_root).GetAccounts();

        Assert.Equal(["eins@a.de@imap.a.de", "zwei@a.de@imap.a.de"], accounts.Select(a => a.Identity));
        Assert.True(ThunderbirdCache.GetSize(accounts[0]) > 0);
        Assert.Empty(new ThunderbirdCache(Path.Combine(_root, "missing")).GetAccounts());
    }

    [Fact]
    public void A_reset_moves_the_copy_aside_and_keeps_filters_and_everything_else()
    {
        var cache = new ThunderbirdCache(_root);

        string backup = Assert.Single(ThunderbirdCache.Reset([cache.GetAccounts()[0]], s_now));

        Assert.Equal(["msgFilterRules.dat"], Files(@"ImapMail\imap.a.de"));
        Assert.Equal("rules imap.a.de", File.ReadAllText(Path.Combine(_profile, @"ImapMail\imap.a.de\msgFilterRules.dat")));
        Assert.Equal(["folderCache.json", "imap.a.de.msf", @"imap.a.de\INBOX", @"imap.a.de\INBOX.sbd\Alt.msf", @"imap.a.de\msgFilterRules.dat"], Files(backup));
        Assert.Equal(3, Files(@"ImapMail\imap.a-1.de").Length);
        Assert.Equal(3, Files(@"ImapMail\alt.de").Length);
        Assert.Equal(["Keep"], Files(@"Mail\Local Folders"));
    }

    [Fact]
    public void Nothing_is_changed_while_thunderbird_is_open()
    {
        var cache = new ThunderbirdCache(_root);
        string[] before = Files(string.Empty);
        Assert.False(cache.IsInUse());
        using (new FileStream(Path.Combine(_profile, "parent.lock"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.True(cache.IsInUse());
            Assert.Throws<IOException>(() => ThunderbirdCache.Reset(cache.GetAccounts(), s_now));
        }

        Assert.Equal(before, Files(string.Empty));
        Assert.Single(Directory.GetDirectories(_profile, "ImapMail*"));
    }

    private void Write(string name, string text)
    {
        string path = Path.Combine(_profile, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private string[] Files(string directory)
    {
        string path = Path.Combine(_profile, directory);
        return [.. Directory.GetFiles(path, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(path, f)).Order(StringComparer.Ordinal)];
    }
}
