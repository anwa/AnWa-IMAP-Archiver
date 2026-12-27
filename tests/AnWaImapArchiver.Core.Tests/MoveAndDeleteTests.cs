using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;

namespace AnWaImapArchiver.Core.Tests;

public sealed class MoveAndDeleteTests : IDisposable
{
    private static readonly ArchiveRequest s_moveAll = new(DeleteOnServer: true);

    private readonly TestArchive _test = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public void Dispose() => _test.Dispose();

    [Fact]
    public async Task Moved_mails_are_complete_in_the_archive_and_gone_on_the_server_and_folders_stay()
    {
        FakeMessage message = _test.Inbox.Add("Mit Anhang", attachment: "Rechnung.pdf");
        FakeFolder work = _test.Server.Add("Arbeit");
        work.Add("Ungelesen", flags: "");

        ArchiveRunResult result = await _test.RunAsync(request: s_moveAll);

        Assert.Equal((2, 2, 0, true), (result.Added, result.Deleted, result.FoldersDeleted, result.IsComplete));
        Assert.Empty(_test.Inbox.Messages);
        Assert.Empty(work.Messages);
        Assert.Contains(work, _test.Server.Folders);
        string file = _test.Files.Single(f => f.Contains("Mit Anhang", StringComparison.Ordinal));
        Assert.Equal(message.Content, await File.ReadAllBytesAsync(file, Cancellation));
        Assert.Equal("Rechnung.pdf", Assert.Single(MessageContent.Read(file).Attachments).FileName);
    }

    [Fact]
    public async Task Without_the_option_nothing_is_deleted()
    {
        _test.Inbox.Add("Eins");

        ArchiveRunResult result = await _test.RunAsync(request: new ArchiveRequest(DeleteEmptyFolders: true));

        Assert.Equal((1, 0, 0L), (result.Added, result.Deleted, result.DeletedBytes));
        Assert.Single(_test.Inbox.Messages);
        Assert.DoesNotContain(_test.Server.Commands, c => c.StartsWith("SELECT", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Only_the_chosen_mails_are_moved()
    {
        _test.Inbox.Add("Eins");
        long size = _test.Inbox.Add("Zwei", attachment: "a.pdf").Content.Length;
        _test.Inbox.Add("Drei");

        ArchiveRunResult result = await _test.RunAsync(request: new ArchiveRequest([Selection(_test.Inbox, 2)], DeleteOnServer: true));

        Assert.Equal((1, 1, size), (result.Added, result.Deleted, result.DeletedBytes));
        Assert.Equal([1u, 3u], _test.Inbox.Messages.Select(m => m.Uid));
        Assert.Contains("Zwei", Assert.Single(_test.Files), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mails_archived_by_an_earlier_run_are_verified_and_moved()
    {
        long good = _test.Inbox.Add("Gut").Content.Length;
        _test.Inbox.Add("Beschädigt");
        _test.Inbox.Add("Fehlend");
        await _test.RunAsync();
        await File.AppendAllTextAsync(_test.Files.Single(f => f.Contains("Beschädigt", StringComparison.Ordinal)), "x", Cancellation);
        File.Delete(_test.Files.Single(f => f.Contains("Fehlend", StringComparison.Ordinal)));

        ArchiveRunResult result = await _test.RunAsync(request: s_moveAll);

        Assert.Equal((0, 1, good, false), (result.Added, result.Deleted, result.DeletedBytes, result.IsComplete));
        Assert.Equal([2u, 3u], _test.Inbox.Messages.Select(m => m.Uid));
    }

    [Fact]
    public async Task Mail_without_message_id_or_with_a_wrong_server_size_is_compared_by_a_second_download()
    {
        _test.Inbox.Add("Ohne ID", withMessageId: false);
        _test.Inbox.Add("Mit ID");
        _test.Server.SizeError = 7;

        ArchiveRunResult result = await _test.RunAsync(request: s_moveAll);

        Assert.Equal(2, result.Deleted);
        Assert.Equal(4, _test.Server.Commands.Count(c => c.Contains("BODY.PEEK[]", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Another_mail_under_an_archived_number_stays()
    {
        _test.Inbox.Add("Alt");
        await _test.RunAsync();
        _test.Inbox.Messages[0] = new FakeFolder("x").Add("Anderer Inhalt");

        ArchiveRunResult result = await _test.RunAsync(request: s_moveAll);

        Assert.Equal((0, false), (result.Deleted, result.IsComplete));
        Assert.Single(_test.Inbox.Messages);
    }

    [Fact]
    public async Task Server_without_uidplus_keeps_the_mails_after_archiving()
    {
        using var test = new TestArchive(uidPlus: false);
        test.Inbox.Add("Eins");

        ArchiveRunResult result = await test.RunAsync(request: s_moveAll);

        Assert.Equal((1, 0, false), (result.Added, result.Deleted, result.IsComplete));
        Assert.Single(test.Inbox.Messages);
    }

    [Fact]
    public async Task Changed_folder_is_left_alone()
    {
        _test.Inbox.Add("Eins");
        MailSelection selection = Selection(_test.Inbox, 1);
        _test.Inbox.Renumber(2000);

        ArchiveRunResult archived = await _test.RunAsync(request: new ArchiveRequest([selection], DeleteOnServer: true));
        DeletionResult deleted = await DeleteAsync([selection], false);

        Assert.False(archived.IsComplete);
        Assert.Single(deleted.Problems);
        Assert.Single(_test.Inbox.Messages);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Empty_folders_are_deleted_only_on_request_and_never_special_or_partly_chosen_ones(bool refuseUnsubscribe)
    {
        _test.Server.RefuseUnsubscribe = refuseUnsubscribe;
        _test.Inbox.Add("Eins");
        _test.Server.Add("Arbeit").Add("Zwei");
        _test.Server.Add("Arbeit/Projekt").Add("Drei");
        _test.Server.Add("Gesendet").Add("Vier");
        FakeFolder kept = _test.Server.Add("Privat");
        _test.Server.Add("Privat/Bleibt").Add("Fünf");
        _test.Account = _test.Account with { ExcludedFolders = ["Privat/Bleibt"] };

        ArchiveRunResult result = await _test.RunAsync(request: new ArchiveRequest(DeleteOnServer: true, DeleteEmptyFolders: true));

        Assert.Equal(2, result.FoldersDeleted);
        Assert.Equal(["INBOX", "Gesendet", "Privat", "Privat/Bleibt"], _test.Server.Folders.Select(f => f.Name));
        Assert.Contains(kept, _test.Server.Folders);
        Assert.Empty(result.Problems);
        Assert.Equal(["UNSUBSCRIBE Arbeit", "UNSUBSCRIBE Arbeit/Projekt"], _test.Server.Commands.Where(c => c.StartsWith("UNSUBSCRIBE", StringComparison.Ordinal)).Select(c => c.Replace("\"", string.Empty, StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Only_subscriptions_of_missing_folders_are_removed()
    {
        _test.Server.Add("Arbeit").Add("Eins");
        _test.Server.Add("Leer");
        _test.Server.Subscriptions.AddRange(["INBOX", "Arbeit", "Arbeit/Weg", "Alt", "Alt/Weg"]);

        int removed = await _test.Deletion.RemoveStaleSubscriptionsAsync(_test.Account, FakeImapServer.Password, TestContext.Current.CancellationToken);

        Assert.Equal(3, removed);
        Assert.Equal(["INBOX", "Arbeit"], _test.Server.Subscriptions);
        Assert.Equal(["INBOX", "Arbeit", "Leer"], _test.Server.Folders.Select(f => f.Name));
    }

    [Fact]
    public async Task Permanent_deletion_removes_exactly_the_chosen_mails()
    {
        long size = _test.Inbox.Add("Eins").Content.Length;
        _test.Inbox.Add("Fremd gelöscht", flags: "\\Seen \\Deleted");
        FakeFolder folder = _test.Server.Add("Alt");
        size += folder.Add("Zwei").Content.Length;
        MailSelection whole = Selection(folder, 1) with { IsWholeFolder = true };
        FakeMessage later = folder.Add("Nach der Auswahl eingetroffen");

        DeletionResult result = await DeleteAsync([Selection(_test.Inbox, 1), whole], true);

        Assert.Equal((2, 0, size), (result.Deleted, result.FoldersDeleted, result.Bytes));
        Assert.Equal([2u], _test.Inbox.Messages.Select(m => m.Uid));
        Assert.Equal([later], folder.Messages);
        Assert.Empty(_test.Files);
    }

    [Fact]
    public async Task Permanent_deletion_needs_the_seen_mails() =>
        await Assert.ThrowsAsync<ArgumentException>(() => DeleteAsync([new MailSelection(Folder(_test.Inbox), null, null, true)], false));

    [Fact]
    public async Task Archived_mail_is_deleted_from_the_archive_on_request()
    {
        _test.Inbox.Add("Eins");
        _test.Inbox.Add("Zwei");
        await _test.RunAsync();
        IndexedMessage message = _test.Archive.Index.Search(new SearchRequest("Eins")).Messages.Single();

        int deleted = _test.Maintenance.Delete(_test.Archive, [message.Id], null, Cancellation);

        Assert.Equal(1, deleted);
        Assert.Contains("Zwei", Assert.Single(_test.Files), StringComparison.Ordinal);
        Assert.Equal(1, _test.Archive.Index.Search(new SearchRequest()).TotalCount);
    }

    private Task<DeletionResult> DeleteAsync(IReadOnlyList<MailSelection> selections, bool folders) =>
        _test.Deletion.DeletePermanentlyAsync(_test.Account, FakeImapServer.Password, selections, folders, null, Cancellation);

    private static MailFolder Folder(FakeFolder folder) => new(folder.Name, folder.Name.Split('/'), folder.Name == "INBOX" ? FolderRole.Inbox : FolderRole.None, true);

    private static MailSelection Selection(FakeFolder folder, params uint[] uids) => new(Folder(folder), folder.UidValidity, uids.ToHashSet(), false);
}
