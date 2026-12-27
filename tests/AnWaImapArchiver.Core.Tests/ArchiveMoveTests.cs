using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;
using AnWaImapArchiver.Core.Services;

namespace AnWaImapArchiver.Core.Tests;

public sealed class ArchiveMoveTests : IDisposable
{
    private static readonly ArchivedAccount s_other = new("verein@example.org@imap.example.org", "Verein");
    private readonly TestArchive _test = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private ArchivedAccount Own => new(_test.Account.Identity, _test.Account.Name);

    public void Dispose() => _test.Dispose();

    [Fact]
    public async Task Moved_mail_keeps_its_content_and_still_counts_as_archived_after_a_rebuild()
    {
        byte[] content = _test.Inbox.Add("Rechnung Tisch", attachment: "a.pdf").Content;
        _test.Inbox.Add("Bleibt");
        await _test.RunAsync();

        MoveResult result = Move([Selection("INBOX", false, "Rechnung")], new ArchiveTarget(s_other, null, "Belege"));
        ArchiveRunResult again = await _test.RunAsync();
        _test.Open("Neu");
        RebuildResult rebuilt = await _test.Maintenance.RebuildAsync(_test.Archive, null, Cancellation);
        ArchiveRunResult afterRebuild = await _test.RunAsync();
        ArchiveRunResult moved = await _test.RunAsync(request: new ArchiveRequest(DeleteOnServer: true));

        Assert.Equal((1, content.Length, true), (result.Moved, result.Bytes, result.IsComplete));
        Assert.Equal((0, 0), (again.Added, afterRebuild.Added));
        Assert.Equal((2, 0), (rebuilt.Messages, rebuilt.Changed.Count));
        Assert.Equal((2, true), (moved.Deleted, moved.IsComplete));
        IndexedMessage message = Assert.Single(_test.Archive.Index.Search(new SearchRequest("Tisch", s_other.Identity)).Messages);
        Assert.Equal("Belege", message.FolderName);
        Assert.Equal(content, await File.ReadAllBytesAsync(_test.Archive.Layout.FullPath(message.Path), Cancellation));
        Assert.Equal(2, _test.Files.Length);
    }

    [Fact]
    public async Task Number_of_a_moved_mail_is_never_taken_for_one_of_the_new_folder()
    {
        _test.Inbox.Add("Eins");
        FakeFolder work = _test.Server.Add("Arbeit");
        work.Add("Zwei");
        await _test.RunAsync();
        Move([Selection("INBOX", true)], new ArchiveTarget(Own, "Arbeit"));
        work.Add("Drei");
        _test.Open("Neu");
        await _test.Maintenance.RebuildAsync(_test.Archive, null, Cancellation);

        ArchiveRunResult result = await _test.RunAsync();

        Assert.Equal(1, result.Added);
        Assert.Equal(["Drei", "Eins", "Zwei"], Subjects("Arbeit"));
    }

    [Theory]
    [InlineData('/')]
    [InlineData('.')]
    public async Task Whole_folders_move_with_their_subfolders_and_back(char separator)
    {
        // The test server only knows the slash, so the names of another server are written by the layout.
        string Name(string name) => name.Replace('/', separator);
        AddArchived("Alt/Arbeit", separator, "Eins");
        AddArchived("Alt/Arbeit/Projekt", separator, "Zwei");
        AddArchived("Ziel/Unten", separator, "Drei");
        await _test.Maintenance.RebuildAsync(_test.Archive, null, Cancellation);

        MoveResult there = Move([Selection(Name("Alt/Arbeit"), true), Selection(Name("Alt/Arbeit/Projekt"), true)], new ArchiveTarget(Own, "Ziel"), keepFolders: true);

        Assert.Equal((2, 2, true), (there.Moved, there.FoldersMoved, there.IsComplete));
        Assert.Equal([Name("Ziel"), Name("Ziel/Arbeit"), Name("Ziel/Arbeit/Projekt"), Name("Ziel/Unten")], ArchiveMove.GetTargets(_test.Archive, Own.Identity).Select(f => f.FullName));

        MoveResult back = Move([Selection(Name("Ziel/Arbeit"), true), Selection(Name("Ziel/Arbeit/Projekt"), true)], new ArchiveTarget(Own, null, "Alt"), keepFolders: true);

        Assert.Equal((2, true), (back.Moved, back.IsComplete));
        Assert.Equal(["Zwei"], Subjects(Name("Alt/Arbeit/Projekt")));
        Assert.Equal(3, _test.Files.Length);
    }

    [Fact]
    public async Task Same_mail_in_both_folders_is_kept_twice()
    {
        FakeMessage message = _test.Inbox.Add("Eins");
        _test.Server.Add("A").AddRaw(message.Content, message.Received);
        _test.Server.Add("B").AddRaw(message.Content, message.Received);
        await _test.RunAsync();

        MoveResult result = Move([Selection("A", true), Selection("B", true)], new ArchiveTarget(Own, "INBOX"));
        VerifyResult verified = await _test.Maintenance.VerifyAsync(_test.Archive, null, Cancellation);

        Assert.Equal((2, 3), (result.Moved, verified.Intact));
        Assert.Equal(3, _test.Files.Length);
    }

    [Fact]
    public async Task Missing_file_and_impossible_targets_change_nothing()
    {
        _test.Inbox.Add("Eins");
        _test.Server.Add("Arbeit").Add("Zwei");
        _test.Server.Add("Arbeit/Projekt").Add("Drei");
        await _test.RunAsync();
        string[] before = _test.Files;

        Assert.Throws<ArchiveException>(() => Move([Selection("Arbeit", true)], new ArchiveTarget(Own, "Arbeit/Projekt"), keepFolders: true));
        Assert.Throws<ArchiveException>(() => Move([Selection("INBOX", true)], new ArchiveTarget(Own, null), keepFolders: true));
        Assert.Throws<ArchiveException>(() => Move([Selection("INBOX", true)], new ArchiveTarget(Own, "Weg")));
        MoveResult same = Move([Selection("Arbeit", true)], new ArchiveTarget(Own, null), keepFolders: true);
        Assert.Equal(before, _test.Files);
        Assert.Equal((0, 0, true), (same.Moved, same.FoldersMoved, same.IsComplete));

        File.Delete(before.Single(f => f.Contains("Eins", StringComparison.Ordinal)));
        MoveResult missing = Move([Selection("INBOX", true)], new ArchiveTarget(Own, "Arbeit"));
        Assert.Equal((0, 1, 1), (missing.Moved, missing.Kept, missing.Problems.Count));
        Assert.False(_test.Archive.Index.NeedsRebuild);
    }

    [Fact]
    public async Task Cancelled_move_leaves_a_consistent_archive()
    {
        for (int i = 0; i < 5; i++)
        {
            _test.Inbox.Add($"Mail {i}");
        }

        await _test.RunAsync();
        using var cancel = new CancellationTokenSource();

        MoveResult result = _test.ArchiveMove.Move(_test.Archive, [Selection("INBOX", true)], new ArchiveTarget(Own, null, "Neu"), false, new StopAfter(2, cancel), cancel.Token);
        VerifyResult verified = await _test.Maintenance.VerifyAsync(_test.Archive, null, Cancellation);

        Assert.Equal((2, true), (result.Moved, result.Cancelled));
        Assert.Equal(5, verified.Intact);
        Assert.False(_test.Open().Index.NeedsRebuild);
        _test.Archive.Index.MarkIncomplete();
        Assert.True(_test.Open().Index.NeedsRebuild);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("  ", true)]
    [InlineData("projekt", true)]
    [InlineData("2024 arb", true)]
    [InlineData("arbeit/pro", true)]
    [InlineData("arbeit 2025", false)]
    public void Folder_filter_needs_every_word_in_the_full_name(string filter, bool matches) =>
        Assert.Equal(matches, FolderTree.Matches("Arbeit/Projekte/2024", filter));

    [Fact]
    public async Task Search_can_be_limited_to_several_folders()
    {
        _test.Inbox.Add("Eins");
        _test.Server.Add("A").Add("Zwei");
        _test.Server.Add("B").Add("Drei");
        await _test.RunAsync();
        long[] folders = [.. _test.Archive.Index.GetFolders().Where(f => f.FullName != "INBOX").Select(f => f.Id)];

        SearchResult found = _test.Archive.Index.Search(new SearchRequest(FolderIds: folders, Limit: 1));

        Assert.Equal((1, 2), (found.Messages.Count, found.TotalCount));
        Assert.Equal(0, _test.Archive.Index.Search(new SearchRequest("Eins", FolderIds: folders)).TotalCount);
    }

    [Fact]
    public void Last_target_is_the_new_folder_or_the_one_above_it()
    {
        MailFolder[] folders = [.. new[] { "INBOX", "Alt", "Alt/Neu" }.Select(n => new MailFolder(n, n.Split('/'), FolderRole.None, true))];

        Assert.Equal("Alt/Neu", new LastTarget("x", ["Alt"], "Neu").Find(folders)?.FullName);
        Assert.Equal("Alt", new LastTarget("x", ["Alt"], "Weg").Find(folders)?.FullName);
        Assert.Null(new LastTarget("x", ["Weg"], null).Find(folders));
    }

    private void AddArchived(string name, char separator, string subject)
    {
        string directory = ArchiveLayout.GetFolderDirectory(_test.Archive.Layout.GetAccountDirectory(Own), new MailFolder(name.Replace('/', separator), name.Split('/'), FolderRole.None, true));
        byte[] content = System.Text.Encoding.ASCII.GetBytes($"Subject: {subject}\r\n\r\nText");
        string hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(content));
        File.WriteAllBytes(Path.Combine(directory, ArchiveNames.MessageFile(DateTimeOffset.Now, subject, 1000, 1, hash)), content);
    }

    private MoveResult Move(IReadOnlyList<ArchiveSelection> selections, ArchiveTarget target, bool keepFolders = false) =>
        _test.ArchiveMove.Move(_test.Archive, selections, target, keepFolders, null, Cancellation);

    private ArchiveSelection Selection(string folder, bool whole, string text = "")
    {
        IndexedFolder indexed = _test.Archive.Index.GetFolders().Single(f => f.FullName == folder && f.AccountIdentity == Own.Identity);
        return new ArchiveSelection(indexed, [.. _test.Archive.Index.Search(new SearchRequest(text, FolderId: indexed.Id)).Messages.Select(m => m.Id)], whole);
    }

    private IEnumerable<string> Subjects(string folder) =>
        _test.Archive.Index.Search(new SearchRequest()).Messages.Where(m => m.FolderName == folder).Select(m => m.Subject).Order(StringComparer.Ordinal);

    private sealed class StopAfter(int count, CancellationTokenSource cancel) : IProgress<MaintenanceProgress>
    {
        public void Report(MaintenanceProgress value)
        {
            if (value.Done == count)
            {
                cancel.Cancel();
            }
        }
    }
}
