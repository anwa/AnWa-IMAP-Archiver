using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;
using AnWaImapArchiver.Core.Rules;
using AnWaImapArchiver.Core.Services;

using Microsoft.Extensions.Logging.Abstractions;

using static AnWaImapArchiver.Core.Tests.RuleTests;

namespace AnWaImapArchiver.Core.Tests;

public sealed class MailFilterTests : IDisposable
{
    private readonly TestArchive _test = new();
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "anwa-filter-" + Guid.NewGuid().ToString("N"));

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _test.Dispose();
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, true);
        }
    }

    private static Rule Filter(string name, RuleCondition condition)
    {
        Rule filter = Rule(name, When(condition, Do(RuleActionKind.Show)));
        filter.Scope = new RuleScope { Place = RulePlace.View };
        return filter;
    }

    private static RuleGroup Any(params RuleCondition[] items) => new() { Mode = RuleGroupMode.Any, Items = [.. items] };

    private static RuleCheck Header(string name) => new() { Property = RuleProperty.Header, Test = RuleTest.Present, Header = name };

    /// <summary>The subjects that a filter shows of the inbox on the server; those without a clear answer have a question mark.</summary>
    private async Task<string[]> ShowServerAsync(Rule filter, int times = 1)
    {
        await using var session = new MailboxSession(new ImapConnector(), _test.Account, FakeImapServer.Password);
        var folders = new List<ServerFolder>();
        foreach (MailFolder folder in await session.GetFoldersAsync(Cancellation))
        {
            folders.Add(await session.GetContentsAsync(folder, Cancellation));
        }

        ServerFolder inbox = folders.Single(f => f.Folder.Role == FolderRole.Inbox);
        FilterMail[] mails = [.. (await session.GetMessagesAsync(inbox, null, Cancellation)).Select(m => new FilterMail
        {
            Identity = _test.Account.Identity,
            Folder = inbox,
            Uid = m.Uid,
            Facts = new MailFacts { Subject = m.Subject, Sender = m.Sender, Recipients = m.Recipients, Size = m.Size, Date = m.ReceivedAt, HasAttachments = m.HasAttachments, IsUnread = !m.IsSeen, IsFlagged = m.IsFlagged },
        })];
        var tested = new MailFilter(filter, NullLogger.Instance);
        for (int i = 0; i < times; i++)
        {
            await tested.ApplyAsync(mails, new FilterSources(null, session, [.. folders.Where(f => f.Folder.Role == FolderRole.Sent)]), null, Cancellation);
        }

        return Shown(tested, mails);
    }

    private static string[] Shown(MailFilter filter, IEnumerable<FilterMail> mails) =>
        [.. mails.Select(m => filter.TryGet(m, out bool? isShown) ? isShown switch { true => m.Facts.Subject, null => m.Facts.Subject + "?", _ => string.Empty } : "offen").Where(s => s.Length > 0).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task What_the_list_knows_needs_no_request()
    {
        _test.Inbox.Add("Rechnung", attachment: "a.pdf");
        _test.Inbox.Add("Rechnung ohne");
        _test.Inbox.Add("Ungelesen", flags: "");

        Assert.Equal(["Rechnung", "Ungelesen"], await ShowServerAsync(Filter("F", Any(All(Check(RuleProperty.Subject, RuleTest.Contains, "rechnung"), Check(RuleProperty.Attachment, RuleTest.Yes)), Check(RuleProperty.Unread, RuleTest.Yes)))));
        Assert.DoesNotContain(_test.Server.Commands, c => c.Contains("BODY.PEEK[", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Headers_texts_and_contacts_are_read_once_and_only_when_they_decide()
    {
        _test.Server.Add("Gesendet", "\\Sent").Add("An mich");
        _test.Inbox.Add("Liste", header: "List-Unsubscribe");
        FakeMessage text = _test.Inbox.Add("Text", body: "Hier steht das Zauberwort.", flags: "");
        _test.Inbox.Add("Kontakt", sender: "Max <MAX@example.org>");
        _test.Inbox.Add("Fremd");

        Assert.Equal(["Kontakt", "Liste", "Text"], await ShowServerAsync(Filter("F", Any(Header("List-Unsubscribe"), Check(RuleProperty.Contact, RuleTest.Yes), Check(RuleProperty.Text, RuleTest.Contains, "zauberwort"))), times: 2));

        // Only two mails are not decided without their text, and reading changes nothing.
        Assert.Equal(2, _test.Server.Commands.Count(c => c.Contains("BODY.PEEK[]", StringComparison.Ordinal)));
        Assert.Empty(text.Flags);
        Assert.DoesNotContain(_test.Server.Commands, c => c.StartsWith("SELECT", StringComparison.Ordinal) || c.StartsWith("UID STORE", StringComparison.Ordinal));
    }

    [Fact]
    public async Task What_is_unknown_is_not_shown_as_a_match()
    {
        _test.Inbox.Add("Eins");

        Assert.Equal(["Eins?"], await ShowServerAsync(Filter("Fremde", Check(RuleProperty.Contact, RuleTest.No))));
    }

    [Fact]
    public async Task Archived_mails_are_read_from_their_files()
    {
        _test.Inbox.Add("Liste", header: "List-Unsubscribe");
        _test.Inbox.Add("Text", body: "Zauberwort");
        _test.Inbox.Add("Rest");
        await _test.RunAsync();
        int commands = _test.Server.Commands.Count;
        FilterMail[] mails = [.. _test.Archive.Index.Search(new SearchRequest()).Messages.Select(m => new FilterMail { Identity = _test.Account.Identity, ArchivePath = m.Path, Facts = new MailFacts { Subject = m.Subject, Sender = m.Sender } })];
        var filter = new MailFilter(Filter("F", Any(Header("List-Unsubscribe"), Check(RuleProperty.Text, RuleTest.Contains, "zauberwort"))), NullLogger.Instance);

        Assert.Equal(["offen", "offen", "offen"], Shown(filter, mails));
        await filter.ApplyAsync(mails, new FilterSources(_test.Archive, null, []), null, Cancellation);

        Assert.Equal(["Liste", "Text"], Shown(filter, mails));
        Assert.Equal(commands, _test.Server.Commands.Count);
    }

    [Fact]
    public void A_rule_becomes_a_filter_that_shows_the_mails_it_acts_on()
    {
        RuleBranch inner = When(Check(RuleProperty.Unread, RuleTest.Yes), Do(RuleActionKind.Trash));
        RuleBranch branch = When(Check(RuleProperty.Subject, RuleTest.Contains, "a"), Do(RuleActionKind.Flag), Do(RuleActionKind.Move, "Ziel"));
        branch.Else.Add(inner);
        Rule rule = Rule("Regel", branch);
        rule.Scope = new RuleScope { Place = RulePlace.Archive, Accounts = ["x@y"], Folders = RuleFolders.Chosen };
        rule.LooseConditions.Add(Check(RuleProperty.Flagged, RuleTest.Yes));
        string before = RuleCode.Write(rule);

        Rule filter = MailFilter.FromRule(rule);

        Assert.True(MailFilter.IsUsable(filter));
        Assert.NotEqual(rule.Id, filter.Id);
        Assert.Equal(before, RuleCode.Write(rule));
        Assert.Equal("""
            @filter("Regel")
            def filter_regel(mail):
                if mail.betreff.enthält("a"):
                    anzeigen()
                elif mail.ungelesen:
                    anzeigen()

            """.ReplaceLineEndings("\n"), RuleCode.Write(filter));
        foreach ((string subject, bool unread) in new[] { ("a", false), ("b", true), ("b", false) })
        {
            var mail = new MailFacts { Subject = subject, IsUnread = unread };
            Assert.Equal(RuleEvaluator.Walk(rule, mail, DateTimeOffset.Now).Actions.Count > 0, RuleEvaluator.Walk(filter, mail, DateTimeOffset.Now).Actions.Count > 0);
        }
    }

    [Fact]
    public void Filters_and_rules_have_their_own_actions_and_filters_never_run()
    {
        Rule filter = Filter("F", Check(RuleProperty.Flagged, RuleTest.Yes));
        filter.IsEnabled = true;
        Rule wrong = Filter("F", Check(RuleProperty.Flagged, RuleTest.Yes));
        ((RuleBranch)wrong.Steps[0]).Then[0] = Do(RuleActionKind.Trash);

        Assert.Empty(RuleValidation.Check(filter));
        Assert.False(MailFilter.IsUsable(wrong));
        Assert.Contains("in einem Filter nicht", Assert.Single(RuleValidation.Check(wrong)).Text, StringComparison.Ordinal);
        Assert.Contains("nur in einem Filter", Assert.Single(RuleValidation.Check(Rule("R", Do(RuleActionKind.Show)))).Text, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => new MailFilter(wrong, NullLogger.Instance));
        Assert.Empty(RulePlanner.GetActive([filter], RulePlace.Server));
        Assert.Empty(RulePlanner.GetActive([filter], RulePlace.Archive));
    }

    [Theory]
    [InlineData("filter.json")]
    [InlineData("filter.py")]
    public void Filters_are_saved_and_exported_apart_from_rules(string name)
    {
        var location = new Location(_folder);
        var filters = new FilterStore(NullLogger<FilterStore>.Instance, location);
        var rules = new RuleStore(NullLogger<RuleStore>.Instance, location);
        Rule filter = Filter("Große", new RuleCheck { Property = RuleProperty.Size, Test = RuleTest.Greater, Number = 5 });
        Rule rule = Rule("Regel", Do(RuleActionKind.Keep));

        filters.Save([filter]);
        rules.Save([rule]);

        Assert.Equal("Große", Assert.Single(filters.Load(out string? problem)).Name);
        Assert.Null(problem);
        Assert.Equal("Regel", Assert.Single(rules.LoadOrEmpty()).Name);

        string path = Path.Combine(_folder, name);
        RuleStore.Export(path, [filter], filters: true);
        Rule read = Assert.Single(RuleStore.Import(path, filters: true));
        Assert.True(read.IsFilter);
        Assert.NotEqual(filter.Id, read.Id);
        Assert.Equal(RuleCode.Write(filter), RuleCode.Write(read));

        // The wrong kind is refused with a reason and never becomes a rule that runs.
        Assert.Contains("keine Regel", Assert.Throws<RuleException>(() => RuleStore.Import(path)).Message, StringComparison.Ordinal);
        RuleStore.Export(path, [rule]);
        Assert.Contains("kein", Assert.Throws<RuleException>(() => RuleStore.Import(path, filters: true)).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("@filter(\"F\", ort=\"Server\")\ndef f(mail):\n    anzeigen()", 1, "nur einen Namen")]
    [InlineData("@filter(\"F\")\ndef f(mail):\n    papierkorb()", 3, "nur anzeigen()")]
    [InlineData("@regel(\"F\")\ndef f(mail):\n    anzeigen()", 1, "kein Filter")]
    public void Code_that_is_no_filter_is_refused(string code, int line, string text)
    {
        RuleCodeException error = Assert.Throws<RuleCodeException>(() => RuleCode.Read(code, filters: true));
        Assert.Equal(line, error.Line);
        Assert.Contains(text, error.Message, StringComparison.Ordinal);
        Assert.Throws<RuleCodeException>(() => RuleCode.Read(code));
    }

    private sealed record Location(string DirectoryPath) : IUserDataLocation;
}
