using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;

namespace AnWaImapArchiver.Core.Tests;

public sealed class ServerMoveTests : IDisposable
{
    private readonly TestArchive _test = new();
    private readonly FakeImapServer _other = new() { User = "verein@example.org" };

    public ServerMoveTests() => _other.Add("INBOX");

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private MoveTarget Other => new(TestArchive.AccountFor(_other), FakeImapServer.Password, "INBOX");

    public void Dispose()
    {
        _test.Dispose();
        _other.Dispose();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Mails_move_to_another_folder_of_the_mailbox(bool supportsMove)
    {
        using var server = new FakeImapServer { SupportsMove = supportsMove };
        FakeFolder inbox = server.Add("INBOX");
        FakeFolder target = server.Add("Projekte");
        byte[] content = inbox.Add("Eins", attachment: "a.pdf", flags: "\\Flagged").Content;
        inbox.Add("Zwei");
        inbox.Add("Fremd gelöscht", flags: "\\Deleted");

        MoveResult result = await MoveAsync(TestArchive.AccountFor(server), [Selection(inbox, false, 1)], new MoveTarget(TestArchive.AccountFor(server), FakeImapServer.Password, "Projekte"));

        Assert.True(result.IsComplete, string.Join('\n', result.Problems));
        Assert.Equal((1, content.Length), (result.Moved, result.Bytes));
        Assert.Equal([2u, 3u], inbox.Messages.Select(m => m.Uid));
        FakeMessage moved = Assert.Single(target.Messages);
        Assert.Equal(content, moved.Content);
        Assert.Contains("\\Flagged", moved.Flags);
        Assert.Equal(supportsMove, server.Commands.Any(c => c.StartsWith("UID MOVE", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Mails_move_to_another_account_with_content_date_and_flags()
    {
        // Bare line feeds and no line end at the end; sending corrects only that.
        byte[] odd = "Subject: Alt\n\nZeile 1\nZeile 2"u8.ToArray();
        FakeMessage one = _test.Inbox.Add("Eins", ageInDays: 100, attachment: "a.pdf", flags: "\\Flagged \\Answered $label1");
        _test.Inbox.AddRaw(odd, DateTimeOffset.UtcNow);
        _test.Inbox.Add("Bleibt");

        MoveResult result = await MoveAsync(_test.Account, [Selection(_test.Inbox, false, 1, 2)], Other);

        Assert.True(result.IsComplete, string.Join('\n', result.Problems));
        Assert.Equal((2, one.Content.Length + odd.Length), (result.Moved, result.Bytes));
        Assert.Equal([3u], _test.Inbox.Messages.Select(m => m.Uid));
        List<FakeMessage> moved = _other.Folders[0].Messages;
        Assert.Equal(one.Content, moved[0].Content);
        Assert.StartsWith("Subject: Alt\r\n\r\nZeile 1\r\nZeile 2", System.Text.Encoding.ASCII.GetString(moved[1].Content), StringComparison.Ordinal);
        Assert.Equal(["$label1", "\\Answered", "\\Flagged"], moved[0].Flags.Order(StringComparer.Ordinal));
        Assert.Equal(one.Received.ToUnixTimeSeconds(), moved[0].Received.ToUnixTimeSeconds());
    }

    [Fact]
    public async Task Many_mails_move_in_several_batches()
    {
        for (int i = 0; i < 25; i++)
        {
            _test.Inbox.Add($"Mail {i}");
        }

        MoveResult result = await MoveAsync(_test.Account, [Selection(_test.Inbox, false, [.. _test.Inbox.Messages.Select(m => m.Uid)])], Other);

        Assert.True(result.IsComplete, string.Join('\n', result.Problems));
        Assert.Equal((25, 0, 25), (result.Moved, _test.Inbox.Messages.Count, _other.Folders[0].Messages.Count));
    }

    [Fact]
    public async Task Lost_connection_never_loses_a_mail()
    {
        for (int i = 0; i < 15; i++)
        {
            _test.Inbox.Add($"Mail {i}");
        }

        string[] ids = [.. _test.Inbox.Messages.Select(m => Convert.ToHexString(m.Content))];
        _other.DropAfterDownloads = 12;

        MoveResult result = await MoveAsync(_test.Account, [Selection(_test.Inbox, false, [.. _test.Inbox.Messages.Select(m => m.Uid)])], Other);

        Assert.Equal((10, false), (result.Moved, result.IsComplete));
        Assert.Equal(5, _test.Inbox.Messages.Count);
        Assert.Empty(ids.Except(_test.Inbox.Messages.Concat(_other.Folders[0].Messages).Select(m => Convert.ToHexString(m.Content))));
    }

    [Fact]
    public async Task Changed_copy_is_removed_and_the_original_stays()
    {
        _test.Inbox.Add("Eins");
        FakeMessage before = _other.Folders[0].Add("War schon da");
        _other.ChangesAppended = true;

        MoveResult result = await MoveAsync(_test.Account, [Selection(_test.Inbox, false, 1)], Other);

        Assert.Equal((0, 1, false), (result.Moved, result.Kept, result.IsComplete));
        Assert.Single(_test.Inbox.Messages);
        Assert.Equal([before], _other.Folders[0].Messages);
    }

    [Fact]
    public async Task Full_target_keeps_the_remaining_mails_and_the_folder()
    {
        FakeFolder folder = _test.Server.Add("Arbeit");
        for (int i = 0; i < 25; i++)
        {
            folder.Add($"Mail {i}");
        }

        _other.FullAfterAppends = 4;

        MoveResult result = await MoveAsync(_test.Account, [Selection(folder, true, [.. folder.Messages.Select(m => m.Uid)])], Other, keepFolders: true);

        Assert.Equal((4, 21, 0), (result.Moved, result.Kept, result.FoldersMoved));
        Assert.Equal(21, folder.Messages.Count);
        Assert.Equal(4, _other.Folders.Single(f => f.Name == "INBOX/Arbeit").Messages.Count);
        Assert.Contains(result.Problems, p => p.Contains("mailbox is full", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Whole_folders_move_with_their_subfolders(bool sameAccount)
    {
        FakeFolder work = _test.Server.Add("Alt/Arbeit");
        work.Add("Eins");
        FakeFolder project = _test.Server.Add("Alt/Arbeit/Projekt");
        project.Add("Zwei");
        FakeFolder empty = _test.Server.Add("Leer");
        FakeImapServer server = sameAccount ? _test.Server : _other;
        server.Add("Ziel");
        MoveTarget target = sameAccount ? new MoveTarget(_test.Account, FakeImapServer.Password, "Ziel") : Other with { Folder = "Ziel" };

        MoveResult result = await MoveAsync(_test.Account, [Selection(project, true, 1), Selection(work, true, 1), Selection(empty, true)], target, keepFolders: true);

        Assert.True(result.IsComplete, string.Join('\n', result.Problems));
        Assert.Equal((2, 3), (result.Moved, result.FoldersMoved));
        Assert.Equal(["Ziel", "Ziel/Arbeit", "Ziel/Arbeit/Projekt", "Ziel/Leer"], server.Folders.Select(f => f.Name).Where(n => n != "INBOX").Order(StringComparer.Ordinal));
        Assert.Equal([0, 1, 1, 0], server.Folders.Where(f => f.Name != "INBOX").OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => f.Messages.Count));
        Assert.Contains("Ziel/Arbeit/Projekt", server.Subscriptions);
    }

    [Fact]
    public async Task Folder_with_new_mails_or_other_subfolders_stays()
    {
        FakeFolder work = _test.Server.Add("Arbeit");
        work.Add("Eins");
        MailSelection selection = Selection(work, true, 1);
        FakeMessage later = work.Add("Nach der Auswahl eingetroffen");
        FakeFolder parent = _test.Server.Add("Verein");
        _test.Server.Add("Verein/Kasse").Add("Bleibt");

        MoveResult result = await MoveAsync(_test.Account, [selection, Selection(parent, true)], Other, keepFolders: true);

        Assert.Equal((1, 0), (result.Moved, result.FoldersMoved));
        Assert.Equal([later], work.Messages);
        Assert.Contains(parent, _test.Server.Folders);
        Assert.Single(result.Problems);
    }

    [Fact]
    public async Task Folder_is_never_moved_into_itself_or_lost_at_its_own_place()
    {
        FakeFolder work = _test.Server.Add("Arbeit");
        _test.Server.Add("Arbeit/Projekt");

        MoveResult inside = await MoveAsync(_test.Account, [Selection(work, true)], new MoveTarget(_test.Account, FakeImapServer.Password, "Arbeit/Projekt"), keepFolders: true);
        MoveResult same = await MoveAsync(_test.Account, [Selection(work, true), Selection(_test.Server.Folders[2], true)], new MoveTarget(_test.Account, FakeImapServer.Password, null), keepFolders: true);

        Assert.Contains("in sich selbst", Assert.Single(inside.Problems), StringComparison.Ordinal);
        Assert.Equal((0, true), (same.FoldersMoved, same.IsComplete));
        Assert.Equal(["INBOX", "Arbeit", "Arbeit/Projekt"], _test.Server.Folders.Select(f => f.Name));
    }

    [Fact]
    public async Task Special_folder_hands_over_its_mails_only()
    {
        _test.Inbox.Add("Eins");

        MoveResult result = await MoveAsync(_test.Account, [Selection(_test.Inbox, true, 1)], Other with { Folder = null, NewFolder = "Alt/Privat" }, keepFolders: true);

        Assert.Equal((1, 0, true), (result.Moved, result.FoldersMoved, result.IsComplete));
        Assert.Contains(_test.Inbox, _test.Server.Folders);
        Assert.Single(_other.Folders.Single(f => f.Name == "Alt_Privat").Messages);
    }

    [Fact]
    public async Task Nothing_moves_without_uidplus_a_target_or_with_new_numbers()
    {
        using var old = new FakeImapServer { SupportsUidPlus = false, User = "alt@example.org" };
        old.Add("INBOX");
        _test.Inbox.Add("Eins");
        MailSelection selection = Selection(_test.Inbox, false, 1);

        MoveResult noUidPlus = await MoveAsync(_test.Account, [selection], new MoveTarget(TestArchive.AccountFor(old), FakeImapServer.Password, "INBOX"));
        MoveResult noFolder = await MoveAsync(_test.Account, [selection], Other with { Folder = null });
        _test.Inbox.Renumber(2000);
        MoveResult renumbered = await MoveAsync(_test.Account, [selection], Other);

        Assert.All([noUidPlus, noFolder, renumbered], r => Assert.Equal((0, 1), (r.Moved, r.Problems.Count)));
        Assert.Single(_test.Inbox.Messages);
        Assert.Empty(_other.Folders[0].Messages);
        Assert.Empty(old.Folders[0].Messages);
    }

    [Fact]
    public void Folders_stand_below_their_parent()
    {
        string[] names = ["Gesendet", "Alt-2", "Alt/2020", "INBOX/Büro", "Alt", "INBOX", "Papierkorb"];

        IEnumerable<string> sorted = FolderTree.Sort(names.Select(n => new MailFolder(n, n.Split('/'), FolderRole.None, true))).Select(f => f.FullName);

        Assert.Equal(["INBOX", "INBOX/Büro", "Alt", "Alt/2020", "Alt-2", "Gesendet", "Papierkorb"], sorted);
    }

    private Task<MoveResult> MoveAsync(MailAccount account, IReadOnlyList<MailSelection> selections, MoveTarget target, bool keepFolders = false) =>
        _test.Move.MoveAsync(account, FakeImapServer.Password, selections, target, keepFolders, null, Cancellation);

    private static MailSelection Selection(FakeFolder folder, bool whole, params uint[] uids) =>
        new(new MailFolder(folder.Name, folder.Name.Split('/'), folder.Name == "INBOX" ? FolderRole.Inbox : FolderRole.None, true), folder.UidValidity, uids.ToHashSet(), whole);
}
