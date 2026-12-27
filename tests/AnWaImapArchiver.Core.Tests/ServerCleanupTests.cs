using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;

namespace AnWaImapArchiver.Core.Tests;

public sealed class ServerCleanupTests : IDisposable
{
    private readonly TestArchive _test = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static CleanupOptions OlderThan100Days => new(DateTimeOffset.UtcNow.AddDays(-100));

    public void Dispose() => _test.Dispose();

    [Fact]
    public async Task Only_old_archived_messages_are_deleted_and_the_preview_changes_nothing()
    {
        _test.Inbox.Add("Alt", ageInDays: 200);
        _test.Inbox.Add("Neu", ageInDays: 10);
        _test.Inbox.Add("Markiert", ageInDays: 200, flags: "\\Seen \\Flagged");
        _test.Inbox.Add("Ungelesen", ageInDays: 200, flags: "");
        _test.Inbox.Add("Ohne ID", ageInDays: 200, withMessageId: false);
        await _test.RunAsync();
        _test.Inbox.Add("Nicht archiviert", ageInDays: 200);

        CleanupPlan plan = await PlanAsync();
        Assert.Equal(6, _test.Inbox.Messages.Count);
        Assert.DoesNotContain(_test.Server.Commands, c => c.StartsWith("SELECT", StringComparison.Ordinal));
        CleanupResult result = await ExecuteAsync(plan);

        Assert.Equal("Alt", Assert.Single(plan.Candidates).Message.Subject);
        Assert.Equal((1, 1, 2), (plan.KeptFlagged, plan.KeptUnread, plan.NotArchived));
        Assert.Equal((1, 0, plan.Candidates[0].Message.Size), (result.Deleted, result.Skipped, result.Bytes));
        Assert.Equal(5, _test.Inbox.Messages.Count);
        Assert.Equal(5, _test.Files.Length);
    }

    [Fact]
    public async Task Damaged_or_missing_archive_file_keeps_the_server_message()
    {
        _test.Inbox.Add("Beschädigt", ageInDays: 200);
        _test.Inbox.Add("Fehlend", ageInDays: 200);
        await _test.RunAsync();
        CleanupPlan plan = await PlanAsync();
        await File.AppendAllTextAsync(_test.Files.Single(f => f.Contains("Beschädigt", StringComparison.Ordinal)), "x", Cancellation);
        File.Delete(_test.Files.Single(f => f.Contains("Fehlend", StringComparison.Ordinal)));

        CleanupResult result = await ExecuteAsync(plan);

        Assert.Equal((0, 2), (result.Deleted, result.Skipped));
        Assert.Equal(2, _test.Inbox.Messages.Count);
    }

    [Fact]
    public async Task Changes_after_the_preview_are_respected()
    {
        FakeMessage message = _test.Inbox.Add("Alt", ageInDays: 200);
        await _test.RunAsync();
        CleanupPlan plan = await PlanAsync();
        message.Flags.Add("\\Flagged");

        Assert.Equal(0, (await ExecuteAsync(plan)).Deleted);

        message.Flags.Remove("\\Flagged");
        _test.Inbox.Renumber(2000);

        Assert.Equal(0, (await ExecuteAsync(plan)).Deleted);
        Assert.Single(_test.Inbox.Messages);
    }

    [Fact]
    public async Task Another_message_with_the_same_number_is_never_deleted()
    {
        _test.Inbox.Add("Alt", ageInDays: 200);
        await _test.RunAsync();
        FakeMessage archived = _test.Inbox.Messages[0];
        var other = new FakeFolder("x");
        FakeMessage replacement = other.Add("Anderer Inhalt", ageInDays: 200);
        Assert.Equal(archived.Uid, replacement.Uid);
        _test.Inbox.Messages[0] = replacement;

        CleanupPlan plan = await PlanAsync();

        Assert.Empty(plan.Candidates);
        Assert.Equal(1, plan.NotArchived);
    }

    [Fact]
    public async Task Messages_marked_as_deleted_by_another_client_are_not_removed()
    {
        _test.Inbox.Add("Alt", ageInDays: 200);
        _test.Inbox.Add("Fremd gelöscht", ageInDays: 1, flags: "\\Seen \\Deleted");
        await _test.RunAsync();

        await ExecuteAsync(await PlanAsync());

        Assert.Contains("\\Deleted", Assert.Single(_test.Inbox.Messages).Flags);
    }

    [Fact]
    public async Task Server_without_uidplus_is_refused()
    {
        using var test = new TestArchive(uidPlus: false);
        test.Inbox.Add("Alt", ageInDays: 200);
        await test.RunAsync();

        MailException error = await Assert.ThrowsAsync<MailException>(() =>
            test.Cleanup.PlanAsync(test.Archive, test.Account, FakeImapServer.Password, OlderThan100Days, null, Cancellation));

        Assert.Contains("UIDPLUS", error.Message, StringComparison.Ordinal);
    }

    private Task<CleanupPlan> PlanAsync() => _test.Cleanup.PlanAsync(_test.Archive, _test.Account, FakeImapServer.Password, OlderThan100Days, null, Cancellation);

    private Task<CleanupResult> ExecuteAsync(CleanupPlan plan) => _test.Cleanup.ExecuteAsync(_test.Archive, _test.Account, FakeImapServer.Password, plan, null, Cancellation);
}
