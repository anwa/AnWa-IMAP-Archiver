using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;
using AnWaImapArchiver.Core.Rules;
using AnWaImapArchiver.Core.Services;

using Microsoft.Extensions.Logging.Abstractions;

using static AnWaImapArchiver.Core.Tests.RuleTests;

namespace AnWaImapArchiver.Core.Tests;

public sealed class RuleRunTests : IDisposable
{
    private readonly TestArchive _test = new();
    private readonly FakeImapServer _other = new() { User = "verein@example.org" };
    private readonly FakeFolder _target;
    private readonly FakeFolder _trash;

    public RuleRunTests()
    {
        _target = _test.Server.Add("Finanzen/Rechnungen");
        _test.Server.Add("Finanzen");
        _trash = _test.Server.Add("Papierkorb", "\\Trash");
        _other.Add("INBOX");
    }

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private MailAccount Other => TestArchive.AccountFor(_other) with { Name = "Verein" };

    private RuleAccounts Context => new([_test.Account, Other], _ => FakeImapServer.Password) { Structure = [new PlannedFolder("Ablage")] };

    private ArchivedAccount Archived => new(_test.Account.Identity, _test.Account.Name);

    public void Dispose()
    {
        _test.Dispose();
        _other.Dispose();
    }

    [Fact]
    public async Task The_dry_run_only_reads_and_sorts_every_mail()
    {
        _test.Inbox.Add("Rechnung 1", flags: "");
        _test.Inbox.Add("Rechnung 2", attachment: "a.pdf");
        _test.Inbox.Add("Sonstiges");
        Rule bills = Rule("Rechnungen", When(Check(RuleProperty.Subject, RuleTest.Contains, "Rechnung"), Do(RuleActionKind.Move, "Finanzen/Rechnungen")));
        Rule attachments = Rule("Anhänge", When(Check(RuleProperty.Attachment, RuleTest.Yes), Do(RuleActionKind.Keep)));

        RulePlan plan = await PlanAsync(bills, attachments);

        Assert.Empty(plan.Problems);
        Assert.Equal([(1u, PlannedState.Change, 0), (2u, PlannedState.Change, 1), (3u, PlannedState.NoRule, 0)], plan.Mails.OrderBy(m => m.Uid).Select(m => (m.Uid, m.State, m.Decision.Others.Count)));
        Assert.Equal("Finanzen/Rechnungen", plan.Mails.First(m => m.Uid == 1).Actions[0].Target!.FullName);
        Assert.DoesNotContain(_test.Server.Commands, c => c.StartsWith("SELECT", StringComparison.Ordinal) || c.StartsWith("UID STORE", StringComparison.Ordinal) || c.StartsWith("UID MOVE", StringComparison.Ordinal));
        Assert.DoesNotContain(_test.Server.Commands, c => c.Contains("BODY.PEEK[]", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Archived_mails_and_dates_are_known_on_the_server()
    {
        _test.Inbox.Add("Archiviert", ageInDays: 1);
        await _test.RunAsync(request: new ArchiveRequest { DeleteOnServer = false });
        _test.Inbox.Add("Neu", ageInDays: 1);
        _test.Inbox.Add("Alt", ageInDays: 400);
        var recent = new RuleCheck { Property = RuleProperty.Date, Test = RuleTest.Between, From = DateOnly.FromDateTime(DateTime.Today.AddDays(-30)) };

        RulePlan plan = await PlanAsync(Rule("Gesichert", When(Check(RuleProperty.Archived, RuleTest.Yes), Do(RuleActionKind.Keep))), Rule("Neu", When(recent, Do(RuleActionKind.Flag))));

        Assert.Equal(["Gesichert", "Neu", null], plan.Mails.OrderBy(m => m.Uid).Select(m => m.Decision.Rule?.Name));
    }

    [Fact]
    public async Task Headers_text_and_contacts_are_loaded_when_a_rule_needs_them()
    {
        FakeFolder sent = _test.Server.Add("Gesendet", "\\Sent");
        sent.Add("An mich");
        _test.Inbox.Add("Rundbrief", header: "List-Unsubscribe");
        _test.Inbox.Add("Text", body: "Hier steht das Zauberwort.");
        _test.Inbox.Add("Kontakt", sender: "Max <MAX@example.org>");
        _test.Inbox.Add("Fremd");

        RulePlan plan = await PlanAsync(
            Rule("Liste", When(new RuleCheck { Property = RuleProperty.Header, Test = RuleTest.Present, Header = "List-Unsubscribe" }, Do(RuleActionKind.Trash))),
            Rule("Kontakte", When(Check(RuleProperty.Contact, RuleTest.Yes), Do(RuleActionKind.Flag), Do(RuleActionKind.Keep))),
            Rule("Text", When(Check(RuleProperty.Text, RuleTest.Contains, "zauberwort"), Do(RuleActionKind.Move, "Finanzen"))));

        Assert.Equal(["Liste", "Text", "Kontakte", null], plan.Mails.OrderBy(m => m.Uid).Select(m => m.Decision.Rule?.Name));

        PlannedMail text = plan.Mails.Single(m => m.Decision.Rule?.Name == "Text");
        Assert.Equal([true, null], text.Decision.Visits.Select(v => v.Result));
        Assert.Null(text.Facts.Text);

        // The first and the third mail are decided without their text.
        Assert.Equal(2, _test.Server.Commands.Count(c => c.Contains("BODY.PEEK[]", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Without_sent_mails_the_contacts_are_unknown_and_nothing_happens()
    {
        _test.Inbox.Add("Fremd");

        RulePlan plan = await PlanAsync(Rule("Fremde weg", When(Check(RuleProperty.Contact, RuleTest.No), Do(RuleActionKind.Trash))));

        Assert.Equal(PlannedState.Unclear, Assert.Single(plan.Mails).State);
        Assert.Single(plan.Problems);
        await RunAsync(plan);
        Assert.Single(_test.Inbox.Messages);
    }

    [Fact]
    public async Task A_missing_target_blocks_the_mail_and_no_folder_is_created()
    {
        _test.Inbox.Add("Eins");

        RulePlan plan = await PlanAsync(Rule("Fehlt", Do(RuleActionKind.Flag), Do(RuleActionKind.Move, "Gibt es nicht")), Rule("Danach", Do(RuleActionKind.Trash)));

        PlannedMail mail = Assert.Single(plan.Mails);
        Assert.Equal(PlannedState.Blocked, mail.State);
        Assert.Contains("Gibt es nicht", mail.Hint, StringComparison.Ordinal);
        await RunAsync(plan);
        Assert.Equal(["\\Seen"], Assert.Single(_test.Inbox.Messages).Flags);
        Assert.DoesNotContain(_test.Server.Commands, c => c.StartsWith("CREATE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Mails_are_flagged_copied_moved_and_put_into_the_trash()
    {
        _test.Inbox.Add("Rechnung", flags: "");
        _test.Inbox.Add("Werbung");
        FakeFolder copies = _test.Server.Add("Kopien");
        Rule[] rules =
        [
            Rule("Rechnungen", When(Check(RuleProperty.Subject, RuleTest.Contains, "Rechnung"), Do(RuleActionKind.Flag), Do(RuleActionKind.MarkRead), Do(RuleActionKind.Copy, "Kopien"), Do(RuleActionKind.Move, "Finanzen/Rechnungen"))),
            Rule("Werbung", When(Check(RuleProperty.Subject, RuleTest.Contains, "Werbung"), Do(RuleActionKind.Trash))),
        ];

        RuleRunResult result = await RunAsync(await PlanAsync(rules));

        RuleAccountResult account = Assert.Single(result.Accounts);
        Assert.True(result.IsComplete, string.Join('\n', account.Problems));
        Assert.Equal((1, 1, 1, 1, 0), (account.Moved, account.Trashed, account.Copied, account.Flagged, account.Skipped));
        Assert.Empty(_test.Inbox.Messages);
        Assert.Equal(["\\Flagged", "\\Seen"], Assert.Single(_target.Messages).Flags.Order(StringComparer.Ordinal));
        Assert.Single(copies.Messages);
        Assert.Single(_trash.Messages);
    }

    [Fact]
    public async Task A_second_run_has_nothing_left_to_do()
    {
        _test.Inbox.Add("Eins", flags: "");
        FakeFolder copies = _test.Server.Add("Kopien");
        Rule rule = Rule("Kopie", Do(RuleActionKind.Flag), Do(RuleActionKind.Copy, "Kopien"));
        await RunAsync(await PlanAsync(rule));

        RulePlan second = await PlanAsync(rule);

        Assert.Equal(PlannedState.Done, Assert.Single(second.Mails).State);
        Assert.Single(copies.Messages);
    }

    [Fact]
    public async Task A_mail_that_changed_since_the_dry_run_stays()
    {
        FakeMessage changed = _test.Inbox.Add("Eins");
        _test.Inbox.Add("Zwei");
        RulePlan plan = await PlanAsync(Rule("Weg", Do(RuleActionKind.Trash)));
        changed.Flags.Add("\\Flagged");
        _test.Inbox.Add("Danach gekommen");

        RuleAccountResult account = Assert.Single((await RunAsync(plan)).Accounts);

        Assert.Equal((1, 1), (account.Trashed, account.Skipped));
        Assert.Equal([1u, 3u], _test.Inbox.Messages.Select(m => m.Uid));
    }

    [Fact]
    public async Task A_renumbered_folder_is_left_alone()
    {
        _test.Inbox.Add("Eins");
        RulePlan plan = await PlanAsync(Rule("Weg", Do(RuleActionKind.Trash)));
        _test.Inbox.UidValidity++;

        Assert.Equal(1, Assert.Single((await RunAsync(plan)).Accounts).Skipped);
        Assert.Single(_test.Inbox.Messages);
    }

    [Fact]
    public async Task Archived_mails_are_verified_and_sorted_into_the_folder_of_the_rule()
    {
        byte[] content = _test.Inbox.Add("Alt", ageInDays: 400, attachment: "a.pdf").Content;
        _test.Inbox.Add("Neu");
        _test.ArchiveMove.CreateFolders(_test.Archive, Archived, [new PlannedFolder("Ablage")], Cancellation);
        Rule rule = Rule("Alte", When(new RuleCheck { Property = RuleProperty.Age, Test = RuleTest.Greater, Number = 365 }, Do(RuleActionKind.Archive, "Ablage")));

        RuleRunResult result = await RunAsync(await PlanAsync(rule));

        RuleAccountResult account = Assert.Single(result.Accounts);
        Assert.True(result.IsComplete, string.Join('\n', account.Problems));
        Assert.Equal((1, content.Length), (account.Archived, account.SavedBytes));
        Assert.Equal([2u], _test.Inbox.Messages.Select(m => m.Uid));
        string file = Assert.Single(_test.Files);
        Assert.Contains("Ablage", file, StringComparison.Ordinal);
        Assert.Equal(content, File.ReadAllBytes(file));
    }

    [Fact]
    public async Task A_mail_that_cannot_be_archived_stays_on_the_server()
    {
        _test.Inbox.Add("Eins");
        _test.Server.BrokenUids.Add(1);

        RuleAccountResult account = Assert.Single((await RunAsync(await PlanAsync(Rule("Archiv", Do(RuleActionKind.Archive))))).Accounts);

        Assert.Equal((0, 1), (account.Archived, account.Skipped));
        Assert.NotEmpty(account.Problems);
        Assert.Single(_test.Inbox.Messages);
    }

    [Fact]
    public async Task Mails_move_to_another_account()
    {
        _test.Inbox.Add("Eins");
        RuleAction move = Do(RuleActionKind.Move, "INBOX");
        move.Account = Other.Identity;

        RuleRunResult result = await RunAsync(await PlanAsync(Rule("Verein", move)));

        Assert.True(result.IsComplete);
        Assert.Empty(_test.Inbox.Messages);
        Assert.Single(_other.Folders[0].Messages);
    }

    [Fact]
    public async Task An_account_that_fails_does_not_stop_the_others()
    {
        _test.Inbox.Add("Eins");
        MailAccount broken = _test.Account with { Id = Guid.NewGuid(), Name = "Kaputt", UserName = "falsch@example.org" };

        RulePlan plan = await Planner.PlanServerAsync(_test.Archive, [Rule("Weg", Do(RuleActionKind.Trash))], [broken, _test.Account], Context, null, Cancellation);

        Assert.StartsWith("Kaputt:", Assert.Single(plan.Problems), StringComparison.Ordinal);
        Assert.Single(plan.Mails);
    }

    [Fact]
    public async Task The_scope_chooses_accounts_and_folders()
    {
        _test.Inbox.Add("Eins");
        _target.Add("Zwei");
        _trash.Add("Drei");
        Rule all = Rule("Alle", Do(RuleActionKind.Flag));
        all.Scope.Folders = RuleFolders.All;
        Assert.Equal(["Eins", "Zwei"], (await PlanAsync(all)).Mails.Select(m => m.Facts.Subject).Order());

        Rule chosen = Rule("Gewählt", Do(RuleActionKind.Flag));
        chosen.Scope.Folders = RuleFolders.Chosen;
        chosen.Scope.ChosenFolders = ["finanzen"];
        Assert.Empty((await PlanAsync(chosen)).Mails);
        chosen.Scope.WithSubfolders = true;
        Assert.Equal("Zwei", Assert.Single((await PlanAsync(chosen)).Mails).Facts.Subject);
        chosen.Scope.Accounts = [Other.Identity];
        Assert.Empty((await PlanAsync(chosen)).Mails);
    }

    [Fact]
    public async Task An_unfinished_rule_stops_the_dry_run()
    {
        RuleException error = await Assert.ThrowsAsync<RuleException>(() => PlanAsync(Rule("Offen", Do(RuleActionKind.Move))));
        Assert.Contains("Offen", error.Message, StringComparison.Ordinal);

        Rule off = Rule("Aus", Do(RuleActionKind.Move));
        off.IsEnabled = false;
        Assert.Empty((await PlanAsync(off)).Rules);
    }

    [Fact]
    public async Task Archived_mails_are_sorted_in_the_archive()
    {
        byte[] content = _test.Inbox.Add("Rundbrief", body: "Text im Brief", header: "List-Unsubscribe").Content;
        _test.Inbox.Add("Anderes");
        await _test.RunAsync();
        _test.ArchiveMove.CreateFolders(_test.Archive, Archived, [new PlannedFolder("Ablage")], Cancellation);
        Rule rule = Rule("Listen", When(All(new RuleCheck { Property = RuleProperty.Header, Test = RuleTest.Present, Header = "List-Unsubscribe" }, Check(RuleProperty.Text, RuleTest.Contains, "im brief")), Do(RuleActionKind.Move, "Ablage")));
        rule.Scope.Place = RulePlace.Archive;

        RulePlan plan = Planner.PlanArchive(_test.Archive, [rule], [Archived], Context, null, Cancellation);
        Assert.Equal([PlannedState.Change, PlannedState.NoRule], plan.Mails.OrderBy(m => m.State != PlannedState.Change).Select(m => m.State));
        RuleRunResult result = Runner.RunArchive(_test.Archive, plan.Mails, [Archived], null, Cancellation);

        Assert.Equal((1, 0), (Assert.Single(result.Accounts).Moved, result.Accounts[0].Skipped));
        Assert.Equal(content, File.ReadAllBytes(Assert.Single(_test.Files, f => f.Contains("Ablage", StringComparison.Ordinal))));
        Assert.Equal(2, _test.Inbox.Messages.Count);

        // It is in its folder now.
        rule.Scope.Folders = RuleFolders.All;
        Assert.Equal(PlannedState.Done, Planner.PlanArchive(_test.Archive, [rule], [Archived], Context, null, Cancellation).Mails.Single(m => m.Facts.Subject == "Rundbrief").State);
    }

    private static RulePlanner Planner { get; } = new(new ImapConnector(), NullLogger<RulePlanner>.Instance);

    private RuleRunner Runner => new(new ImapConnector(), _test.Move, new ServerFlags(new ImapConnector(), NullLogger<ServerFlags>.Instance),
        new ArchiveRunner(new ImapConnector(), _test.Deletion, NullLogger<ArchiveRunner>.Instance), _test.ArchiveMove, NullLogger<RuleRunner>.Instance);

    private Task<RulePlan> PlanAsync(params Rule[] rules) => Planner.PlanServerAsync(_test.Archive, rules, [_test.Account], Context, null, Cancellation);

    private Task<RuleRunResult> RunAsync(RulePlan plan) => Runner.RunServerAsync(_test.Archive, plan.Mails, Context, null, Cancellation);
}
