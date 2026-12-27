using System.Text;

using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;

namespace AnWaImapArchiver.Core.Tests;

public sealed class ArchiveRunnerTests : IDisposable
{
    private readonly TestArchive _test = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public void Dispose() => _test.Dispose();

    [Fact]
    public async Task Messages_are_archived_unchanged_and_the_server_is_only_read()
    {
        FakeMessage message = _test.Inbox.Add("Grüße: Rechnung 1/2", flags: "");

        ArchiveRunResult result = await _test.RunAsync();

        Assert.Equal(1, result.Added);
        Assert.True(result.IsComplete);
        string file = Assert.Single(_test.Files);
        Assert.Equal(message.Content, await File.ReadAllBytesAsync(file, Cancellation));
        Assert.Contains("_Grüße_ Rechnung 1_2_1000-1_", file, StringComparison.Ordinal);
        Assert.Equal(Path.Combine(_test.Root, "Privat", "INBOX"), Path.GetDirectoryName(file));
        Assert.Empty(message.Flags);
        Assert.DoesNotContain(_test.Server.Commands, c => c.StartsWith("SELECT", StringComparison.Ordinal) || c.StartsWith("UID STORE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Second_run_loads_only_new_messages()
    {
        _test.Inbox.Add("Eins");
        await _test.RunAsync();
        _test.Inbox.Add("Zwei");

        ArchiveRunResult result = await _test.RunAsync();

        Assert.Equal((1, 1), (result.Added, result.AlreadyArchived));
        Assert.Equal(2, _test.Files.Length);
    }

    [Fact]
    public async Task Messages_deleted_on_the_server_stay_in_the_archive()
    {
        _test.Inbox.Add("Eins");
        await _test.RunAsync();
        _test.Inbox.Messages.Clear();

        await _test.RunAsync();

        Assert.Single(_test.Files);
    }

    [Fact]
    public async Task New_message_numbers_do_not_create_duplicates()
    {
        _test.Inbox.Add("Eins");
        _test.Inbox.Add("Zwei");
        await _test.RunAsync();
        _test.Inbox.Renumber(2000);

        ArchiveRunResult result = await _test.RunAsync();

        Assert.Equal((0, 2), (result.Added, result.AlreadyArchived));
        Assert.Equal(2, _test.Files.Length);
    }

    [Fact]
    public async Task Folders_keep_their_structure_and_junk_and_trash_are_left_out_by_default()
    {
        _test.Server.Add("Arbeit", "\\Noselect");
        _test.Server.Add("Arbeit/Entw&APw-rfe").Add("Entwurf");
        _test.Server.Add("Werbung", "\\Junk").Add("Spam");
        _test.Server.Add("Papierkorb").Add("Müll");

        ArchiveRunResult result = await _test.RunAsync();

        Assert.True(result.IsComplete);
        string file = Assert.Single(_test.Files);
        Assert.Equal(Path.Combine(_test.Root, "Privat", "Arbeit", "Entwürfe"), Path.GetDirectoryName(file));
    }

    [Fact]
    public async Task Chosen_folders_replace_the_default()
    {
        _test.Inbox.Add("Eins");
        _test.Server.Add("Papierkorb").Add("Müll");
        _test.Account = _test.Account with { ExcludedFolders = ["INBOX"] };

        await _test.RunAsync();

        Assert.Contains("Papierkorb", Assert.Single(_test.Files), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Folders_that_differ_only_in_case_are_kept_apart()
    {
        _test.Server.Add("Test").Add("Eins");
        _test.Server.Add("test").Add("Zwei");

        await _test.RunAsync();
        await _test.RunAsync();

        Assert.Equal(["Test", "test (2)"], _test.Files.Select(f => Path.GetFileName(Path.GetDirectoryName(f))).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Many_accounts_with_the_same_name_get_their_own_folders()
    {
        const int count = 25;
        for (int i = 0; i < count; i++)
        {
            _test.Archive.Layout.GetAccountDirectory(_test.Account with { Id = Guid.NewGuid(), UserName = $"user{i}@example.org" });
        }

        Assert.Equal(count, _test.Archive.Layout.GetAccounts().Select(a => a.Account.Identity).Distinct().Count());
        Assert.Equal(count, Directory.GetDirectories(_test.Root).Length);
    }

    [Fact]
    public async Task A_refused_message_is_reported_and_loaded_by_a_later_run()
    {
        _test.Inbox.Add("Eins");
        _test.Inbox.Add("Zwei");
        _test.Server.BrokenUids.Add(1);

        ArchiveRunResult first = await _test.RunAsync();
        _test.Server.BrokenUids.Clear();
        ArchiveRunResult second = await _test.RunAsync();

        Assert.Equal((1, 1, false), (first.Added, first.Failed, first.IsComplete));
        Assert.Equal((1, 0, true), (second.Added, second.Failed, second.IsComplete));
    }

    [Fact]
    public async Task An_interrupted_run_is_continued_without_loss_or_leftovers()
    {
        for (int i = 0; i < 5; i++)
        {
            _test.Inbox.Add($"Mail {i}");
        }

        _test.Server.DropAfterDownloads = 2;
        MailException error = await Assert.ThrowsAsync<MailException>(() => _test.RunAsync());
        Assert.True(error.ConnectionLost);
        Assert.Equal(2, _test.Files.Length);
        Assert.Empty(Directory.GetFiles(_test.Root, "*.tmp", SearchOption.AllDirectories));

        _test.Server.DropAfterDownloads = null;
        ArchiveRunResult result = await _test.RunAsync();

        Assert.Equal((3, 2), (result.Added, result.AlreadyArchived));
    }

    [Fact]
    public async Task Invalid_mail_is_archived_all_the_same()
    {
        byte[] content = Encoding.Latin1.GetBytes("\u0001\u0002 keine Mail");
        _test.Inbox.AddRaw(content, DateTimeOffset.UtcNow);

        ArchiveRunResult result = await _test.RunAsync();

        Assert.Equal(1, result.Added);
        Assert.Equal(content, await File.ReadAllBytesAsync(Assert.Single(_test.Files), Cancellation));
    }

    [Fact]
    public async Task Missing_archive_folder_stops_the_run_and_is_not_created()
    {
        Directory.Delete(_test.Root, recursive: true);

        await Assert.ThrowsAsync<ArchiveException>(() => _test.RunAsync());

        Assert.False(Directory.Exists(_test.Root));
        Assert.Empty(_test.Server.Commands);
    }

    [Fact]
    public async Task Rebuild_restores_search_and_server_state()
    {
        _test.Inbox.Add("Eins", body: "Zählerstand");
        _test.Inbox.Add("Zwei");
        await _test.RunAsync();

        MailArchive fresh = _test.Open("Index2");
        Assert.True(fresh.Index.NeedsRebuild);
        RebuildResult rebuilt = await _test.Maintenance.RebuildAsync(fresh, null, Cancellation);
        ArchiveRunResult result = await _test.RunAsync();

        Assert.Equal(2, rebuilt.Messages);
        Assert.Empty(rebuilt.Changed);
        Assert.False(fresh.Index.NeedsRebuild);
        Assert.Equal((0, 2), (result.Added, result.AlreadyArchived));
        Assert.Equal("Eins", Assert.Single(fresh.Index.Search(new SearchRequest("zahlerst")).Messages).Subject);
        Assert.DoesNotContain(_test.Server.Commands.Skip(_test.Server.Commands.FindLastIndex(c => c.StartsWith("EXAMINE", StringComparison.Ordinal))), c => c.Contains("BODY.PEEK[]", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Verify_finds_missing_and_changed_files_and_the_next_run_repairs_them()
    {
        _test.Inbox.Add("Eins");
        _test.Inbox.Add("Zwei");
        _test.Inbox.Add("Drei");
        await _test.RunAsync();
        string missing = _test.Files.Single(f => f.Contains("Eins", StringComparison.Ordinal));
        string changed = _test.Files.Single(f => f.Contains("Zwei", StringComparison.Ordinal));
        File.Delete(missing);
        await File.AppendAllTextAsync(changed, "x", Cancellation);

        VerifyResult result = await _test.Maintenance.VerifyAsync(_test.Archive, null, Cancellation);
        await _test.RunAsync();
        VerifyResult repaired = await _test.Maintenance.VerifyAsync(_test.Archive, null, Cancellation);

        Assert.Equal(1, result.Intact);
        Assert.Single(result.Missing);
        Assert.Single(result.Changed);
        Assert.Equal(3, repaired.Intact);
        Assert.Empty(repaired.Missing);
        Assert.Empty(repaired.Changed);
    }
}
