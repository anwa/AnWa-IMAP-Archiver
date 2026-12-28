using AnWaImapArchiver.Core.Rules;
using AnWaImapArchiver.Core.Services;

namespace AnWaImapArchiver.Core.Tests;

public sealed class RuleTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

    private static readonly MailFacts s_mail = new()
    {
        Subject = "Ihre Rechnung  Nr. 7",
        Sender = "\"Shop, Service\" <info@shop.example>",
        Recipients = "Max <max@example.org>, eva@example.org",
        Size = 3 * 1024 * 1024,
        Date = s_now.AddDays(-10),
        HasAttachments = true,
        IsUnread = false,
        IsFlagged = false,
        IsContact = false,
        Headers = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["List-Unsubscribe"] = "<https://shop.example/>", ["X-Leer"] = null },
    };

    internal static RuleCheck Check(RuleProperty property, RuleTest test, params string[] values) => new() { Property = property, Test = test, Values = [.. values] };

    internal static RuleGroup All(params RuleCondition[] items) => new() { Items = [.. items] };

    internal static RuleAction Do(RuleActionKind kind, string? folder = null) => new() { Kind = kind, Folder = folder };

    internal static RuleBranch When(RuleCondition condition, params RuleStep[] then) => new() { Condition = condition as RuleGroup ?? All(condition), Then = [.. then] };

    internal static Rule Rule(string name, params RuleStep[] steps) => new() { Name = name, IsEnabled = true, Steps = [.. steps] };

    [Theory]
    [InlineData(RuleProperty.Sender, RuleTest.Contains, "nichts|SHOP.example", true)]
    [InlineData(RuleProperty.Sender, RuleTest.Is, "info@shop.example", true)]
    [InlineData(RuleProperty.Sender, RuleTest.Is, "shop, service", true)]
    [InlineData(RuleProperty.Sender, RuleTest.Is, "shop.example", false)]
    [InlineData(RuleProperty.Sender, RuleTest.StartsWith, "info@", true)]
    [InlineData(RuleProperty.Recipient, RuleTest.StartsWith, "eva@", true)]
    [InlineData(RuleProperty.Subject, RuleTest.Contains, "rechnung nr", true)]
    [InlineData(RuleProperty.Subject, RuleTest.StartsWith, "Rechnung", false)]
    [InlineData(RuleProperty.Subject, RuleTest.Contains, " ", null)]
    [InlineData(RuleProperty.Text, RuleTest.Contains, "egal", null)]
    [InlineData(RuleProperty.Attachment, RuleTest.Yes, "", true)]
    [InlineData(RuleProperty.Contact, RuleTest.No, "", true)]
    [InlineData(RuleProperty.Unread, RuleTest.Yes, "", false)]
    public void A_check_compares_texts_and_states(RuleProperty property, RuleTest test, string values, bool? expected) =>
        Assert.Equal(expected, RuleEvaluator.Test(Check(property, test, values.Split('|')), s_mail, s_now));

    [Fact]
    public void Numbers_and_headers_are_compared()
    {
        Assert.True(RuleEvaluator.Test(new RuleCheck { Property = RuleProperty.Age, Test = RuleTest.Greater, Number = 9 }, s_mail, s_now));
        Assert.False(RuleEvaluator.Test(new RuleCheck { Property = RuleProperty.Size, Test = RuleTest.Greater, Number = 3 }, s_mail, s_now));
        Assert.Null(RuleEvaluator.Test(new RuleCheck { Property = RuleProperty.Age, Test = RuleTest.Greater, Number = 9 }, s_mail with { Date = null }, s_now));
        Assert.True(RuleEvaluator.Test(new RuleCheck { Property = RuleProperty.Header, Test = RuleTest.Present, Header = "list-unsubscribe" }, s_mail, s_now));
        Assert.True(RuleEvaluator.Test(new RuleCheck { Property = RuleProperty.Header, Test = RuleTest.Missing, Header = "X-Leer" }, s_mail, s_now));
        Assert.Null(RuleEvaluator.Test(new RuleCheck { Property = RuleProperty.Header, Test = RuleTest.Missing, Header = "X-Nicht-Geladen" }, s_mail, s_now));
    }

    [Fact]
    public void Something_unknown_decides_only_when_nothing_else_does()
    {
        RuleCheck yes = Check(RuleProperty.Attachment, RuleTest.Yes), no = Check(RuleProperty.Attachment, RuleTest.No), unknown = Check(RuleProperty.Text, RuleTest.Contains, "a");

        Assert.False(Test(RuleGroupMode.All, unknown, no));
        Assert.Null(Test(RuleGroupMode.All, unknown, yes));
        Assert.True(Test(RuleGroupMode.Any, unknown, yes));
        Assert.Null(Test(RuleGroupMode.Any, unknown, no));
        Assert.False(Test(RuleGroupMode.None, unknown, yes));
        Assert.Null(Test(RuleGroupMode.None, unknown, no));
        Assert.True(Test(RuleGroupMode.None, no));

        // An unfinished group must not match, also not as "none of these".
        Assert.Null(Test(RuleGroupMode.None));

        static bool? Test(RuleGroupMode mode, params RuleCondition[] items) => RuleEvaluator.Test(new RuleGroup { Mode = mode, Items = [.. items] }, s_mail, s_now);
    }

    [Fact]
    public void The_first_rule_with_a_place_wins_and_later_ones_are_overlaps()
    {
        Rule flag = Rule("Markieren", When(Check(RuleProperty.Subject, RuleTest.Contains, "Rechnung"), Do(RuleActionKind.Flag)));
        Rule first = Rule("Eins", When(Check(RuleProperty.Sender, RuleTest.Contains, "shop"), Do(RuleActionKind.Move, "A")));
        Rule second = Rule("Zwei", Do(RuleActionKind.Move, "B"));
        Rule none = Rule("Drei", When(Check(RuleProperty.Sender, RuleTest.Contains, "bank"), Do(RuleActionKind.Trash)));

        RuleDecision decision = RuleEvaluator.Decide([flag, none, first, second], s_mail, s_now);

        Assert.Same(first, decision.Rule);
        Assert.Equal([RuleActionKind.Flag, RuleActionKind.Move], decision.Actions.Select(a => a.Kind));
        Assert.Equal([second], decision.Others);
    }

    [Fact]
    public void An_unclear_rule_stops_the_later_ones_and_changes_nothing()
    {
        Rule flag = Rule("Markieren", Do(RuleActionKind.Flag));
        Rule unclear = Rule("Text", When(Check(RuleProperty.Text, RuleTest.Contains, "x"), Do(RuleActionKind.Keep)));

        RuleDecision decision = RuleEvaluator.Decide([flag, unclear, Rule("Weg", Do(RuleActionKind.Trash))], s_mail, s_now);

        Assert.True(decision.IsUnclear);
        Assert.Same(unclear, decision.Rule);
        Assert.Empty(decision.Actions);
    }

    [Fact]
    public void Branches_lead_to_one_side()
    {
        RuleBranch inner = When(new RuleCheck { Property = RuleProperty.Age, Test = RuleTest.Greater, Number = 90 }, Do(RuleActionKind.Trash));
        RuleAction newer = Do(RuleActionKind.Move, "Newsletter");
        inner.Else.Add(newer);
        RuleBranch outer = When(new RuleCheck { Property = RuleProperty.Header, Test = RuleTest.Present, Header = "List-Unsubscribe" }, inner);

        RuleWalk walk = RuleEvaluator.Walk(Rule("Newsletter", outer), s_mail, s_now);

        Assert.Equal([newer], walk.Actions);
        Assert.Equal([new(outer.Id, true), new(inner.Id, false), new(newer.Id, null)], walk.Visits);
    }

    [Fact]
    public void Problems_of_a_rule_are_named()
    {
        Rule rule = Rule(" ", Do(RuleActionKind.Move), Do(RuleActionKind.Flag), new RuleBranch(), Do(RuleActionKind.Flag));
        rule.Scope.Folders = RuleFolders.Chosen;
        rule.Loose.Add(new RuleChain { Steps = [Do(RuleActionKind.Keep)] });
        Assert.Equal(8, RuleValidation.Check(rule).Count);

        Rule archive = Rule("Archiv", When(Check(RuleProperty.Unread, RuleTest.Yes), Do(RuleActionKind.Trash)));
        archive.Scope.Place = RulePlace.Archive;
        Assert.Equal(["„Ungelesen“ ist im Archiv nicht bekannt.", "„In den Papierkorb“ gibt es im Archiv nicht."], RuleValidation.Check(archive).Select(p => p.Text));

        Assert.Empty(RuleValidation.Check(Rule("Gut", When(Check(RuleProperty.Subject, RuleTest.Contains, "a"), Do(RuleActionKind.Move, "A")))));
        Assert.Single(RuleValidation.Check(Rule("Kopfzeile", When(new RuleCheck { Property = RuleProperty.Header, Test = RuleTest.Present, Header = "A B" }, Do(RuleActionKind.Keep)))));
        Assert.Single(RuleValidation.Check(Rule("Zahl", When(new RuleCheck { Property = RuleProperty.Size, Test = RuleTest.Less }, Do(RuleActionKind.Keep)))));
        Assert.Single(RuleValidation.Check(Rule("Vergleich", When(Check(RuleProperty.Size, RuleTest.Contains, "a"), Do(RuleActionKind.Keep)))));
    }

    [Fact]
    public void A_condition_is_described_in_one_line()
    {
        RuleGroup condition = All(Check(RuleProperty.Subject, RuleTest.Contains, "Rechnung", "a, b"),
            new RuleGroup { Mode = RuleGroupMode.Any, Items = [Check(RuleProperty.Attachment, RuleTest.Yes), Check(RuleProperty.Flagged, RuleTest.Yes)] },
            new RuleGroup { Mode = RuleGroupMode.None, Items = [Check(RuleProperty.Contact, RuleTest.Yes)] },
            new RuleCheck { Property = RuleProperty.Size, Test = RuleTest.Greater, Number = 1.5 });

        Assert.Equal("Betreff enthält Rechnung, \"a, b\" und (mit Anhang oder markiert) und nicht (Absender ist ein Kontakt) und Größe über 1,5 MB", RuleText.Describe(condition));
    }

    [Fact]
    public void Texts_are_split_at_commas_outside_quotation_marks()
    {
        Assert.Equal(["a", "b, c", "5\" Rohr"], RuleText.Split(" a, \"b, c\" ,, A, 5\" Rohr"));
        Assert.Equal(["a", "b, c"], RuleText.Split(RuleText.Join(["a", "b, c"])));
    }

    [Fact]
    public void Blocks_are_connected_like_the_nested_steps()
    {
        RuleBranch branch = When(Check(RuleProperty.Attachment, RuleTest.Yes));
        RuleAction flag = Do(RuleActionKind.Flag), move = Do(RuleActionKind.Move, "A"), keep = Do(RuleActionKind.Keep);
        Rule rule = Rule("Graph");
        foreach (RuleStep step in new RuleStep[] { branch, flag, move, keep })
        {
            RuleGraph.Add(rule, step);
        }

        RuleGraph.Connect(rule, flag, RulePort.Next, move);
        RuleGraph.Connect(rule, branch, RulePort.Yes, flag);
        RuleGraph.Connect(rule, branch, RulePort.No, keep);
        RuleGraph.Connect(rule, null, RulePort.Next, branch);

        Assert.Empty(rule.Loose);
        Assert.Equal([branch], rule.Steps);
        Assert.Equal([flag, move], branch.Then);
        Assert.Equal([keep], branch.Else);
        Assert.Equal([new(null, RulePort.Next, branch), new(branch, RulePort.Yes, flag), new(flag, RulePort.Next, move), new(branch, RulePort.No, keep)], RuleGraph.GetLinks(rule));

        Assert.NotNull(RuleGraph.WhyNot(rule, keep, RulePort.Next, move));
        Assert.NotNull(RuleGraph.WhyNot(rule, flag, RulePort.Next, branch));
        Assert.NotNull(RuleGraph.WhyNot(rule, flag, RulePort.Next, flag));

        // Another block takes the place; what was there becomes loose and is kept.
        RuleGraph.Connect(rule, branch, RulePort.Yes, keep);
        Assert.Equal([keep], branch.Then);
        Assert.Empty(branch.Else);
        Assert.Equal([flag, move], Assert.Single(rule.Loose).Steps);
        RuleGraph.Connect(rule, null, RulePort.Next, flag);
        Assert.Equal([flag, move], rule.Steps);
        Assert.Equal([branch], Assert.Single(rule.Loose).Steps);
    }

    [Fact]
    public void A_new_block_goes_between_the_others()
    {
        RuleAction move = Do(RuleActionKind.Move, "A"), flag = Do(RuleActionKind.Flag), read = Do(RuleActionKind.MarkRead), trash = Do(RuleActionKind.Trash);
        RuleBranch branch = When(Check(RuleProperty.Attachment, RuleTest.Yes));
        Rule rule = Rule("Einfügen", move);

        Insert(null, flag);
        Assert.Equal([flag, move], rule.Steps);
        Insert(move, read);
        Assert.Equal([flag, read, move], rule.Steps);
        Insert(flag, branch);
        Assert.Equal([flag, branch], rule.Steps);
        Assert.Equal([read, move], branch.Then);

        // A place for the mail ends the way: it takes a free output, but cuts nothing off.
        Insert(branch, trash);
        Assert.Equal([trash], branch.Else);
        Insert(flag, Do(RuleActionKind.Keep));
        Assert.Equal([flag, branch], rule.Steps);
        Assert.Single(rule.Loose);

        void Insert(RuleStep? after, RuleStep step)
        {
            RuleGraph.Add(rule, step);
            RuleGraph.Insert(rule, after, step);
        }
    }

    [Fact]
    public void A_deleted_block_leaves_the_rest_connected()
    {
        RuleAction flag = Do(RuleActionKind.Flag), move = Do(RuleActionKind.Move, "A"), keep = Do(RuleActionKind.Keep);
        RuleBranch branch = When(Check(RuleProperty.Attachment, RuleTest.Yes), move);
        branch.Else.Add(keep);
        Rule rule = Rule("Löschen", flag, branch);

        RuleGraph.Remove(rule, flag);
        Assert.Equal([branch], rule.Steps);
        RuleGraph.Remove(rule, branch);
        Assert.Equal([move], rule.Steps);
        Assert.Equal([keep], Assert.Single(rule.Loose).Steps);
        RuleGraph.Remove(rule, keep);
        Assert.Empty(rule.Loose);

        RuleGraph.Detach(rule, move);
        RuleGraph.Detach(rule, move);
        Assert.Empty(rule.Steps);
        Assert.Single(rule.Loose);
    }

    [Fact]
    public void Blocks_get_places_that_do_not_overlap()
    {
        RuleBranch inner = When(Check(RuleProperty.Attachment, RuleTest.Yes), Do(RuleActionKind.Trash));
        inner.Else.Add(Do(RuleActionKind.Keep));
        RuleBranch outer = When(Check(RuleProperty.Flagged, RuleTest.Yes), inner);
        outer.Else.Add(Do(RuleActionKind.Flag));
        Rule rule = Rule("Plätze", outer);
        RuleGraph.Add(rule, Do(RuleActionKind.Keep));

        RuleGraph.Arrange(rule, all: false);

        (double, double)[] places = [.. RuleGraph.AllSteps(rule).Select(s => (s.X!.Value, s.Y!.Value))];
        Assert.Equal(places.Length, places.Distinct().Count());

        // A block that the user has placed stays there.
        outer.X = 777;
        RuleGraph.Arrange(rule, all: false);
        Assert.Equal(777, outer.X);
        RuleGraph.Arrange(rule, all: true);
        Assert.NotEqual(777, outer.X);
    }

    [Fact]
    public void A_block_that_grows_moves_the_following_ones_away()
    {
        RuleBranch inner = When(Check(RuleProperty.Attachment, RuleTest.Yes), Do(RuleActionKind.Trash));
        inner.Else.Add(Do(RuleActionKind.Keep));
        RuleBranch outer = When(Check(RuleProperty.Flagged, RuleTest.Yes), inner);
        outer.Else.Add(Do(RuleActionKind.Flag));
        Rule rule = Rule("Größe", outer);
        RuleGraph.Add(rule, Do(RuleActionKind.Keep));
        RuleGraph.Arrange(rule, all: false);
        (double? X, double? Y) place = (outer.X, outer.Y);

        BlockSize SizeOf(RuleStep? step) => step == outer ? new(500, 400) : step == inner ? new(220, 300) : RuleGraph.DefaultSize;
        RuleGraph.Arrange(rule, all: false, SizeOf);

        Assert.Equal(place, (outer.X, outer.Y));
        (double X, double Y, BlockSize Size)[] blocks = [(rule.X!.Value, rule.Y!.Value, SizeOf(null)), .. RuleGraph.AllSteps(rule).Select(s => (s.X!.Value, s.Y!.Value, SizeOf(s)))];
        Assert.DoesNotContain(blocks, a => blocks.Any(b => a != b && a.X < b.X + b.Size.Width && b.X < a.X + a.Size.Width && a.Y < b.Y + b.Size.Height && b.Y < a.Y + a.Size.Height));
    }

    [Fact]
    public void Rules_follow_a_renamed_folder()
    {
        Rule rule = Rule("Bezug", When(Check(RuleProperty.Attachment, RuleTest.Yes), Do(RuleActionKind.Move, "finanzen/Bank/Alt")));
        rule.Scope.Folders = RuleFolders.Chosen;
        rule.Scope.ChosenFolders = ["Finanzen", "Finanzen alt"];

        Assert.True(RuleReferences.Uses(rule, "Finanzen"));
        Assert.False(RuleReferences.Uses(rule, "Finanzen/Bank"));
        Assert.True(RuleReferences.UsesInside(rule, "Finanzen/Bank"));
        Assert.Equal(1, RuleReferences.Replace([rule, Rule("Andere")], "Finanzen", "Geld"));
        Assert.Equal(["Geld", "Finanzen alt"], rule.Scope.ChosenFolders);
        Assert.True(RuleReferences.Uses(rule, "Geld/Bank/Alt"));

        // A removed folder takes its subfolders with it.
        Assert.Equal(1, RuleReferences.Replace([rule], "Geld", "Rest", withSubfolders: false));
        Assert.Equal("Rest", ((RuleAction)((RuleBranch)rule.Steps[0]).Then[0]).Folder);
    }
}

public sealed class RuleStoreTests : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "AnWaImapArchiver.Tests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private RuleStore Store => new(Microsoft.Extensions.Logging.Abstractions.NullLogger<RuleStore>.Instance, new FixedLocation(_folder));

    private sealed record FixedLocation(string DirectoryPath) : IUserDataLocation;

    [Fact]
    public void Rules_are_saved_and_loaded_unchanged()
    {
        Assert.Empty(Store.Load(out _));
        Rule rule = RuleTests.Rule("Ä", RuleTests.When(RuleTests.Check(RuleProperty.Subject, RuleTest.Contains, "ü"), new RuleAction { Kind = RuleActionKind.Move, Folder = "A/B", Account = "max@imap.example", X = 5, Y = 6, Width = 300, Height = 120 }));
        rule.Width = 250;
        RuleGraph.Add(rule, RuleTests.Do(RuleActionKind.Keep));
        Store.Save([rule]);

        Rule loaded = Assert.Single(Store.Load(out string? problem));

        Assert.Null(problem);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(rule, JsonFile.Options), System.Text.Json.JsonSerializer.Serialize(loaded, JsonFile.Options));
    }

    [Fact]
    public void Imported_rules_are_switched_off_and_new()
    {
        string file = Path.Combine(_folder, "export.json");
        Rule rule = RuleTests.Rule("Eins", RuleTests.Do(RuleActionKind.Keep));
        RuleStore.Export(file, [rule]);

        Rule imported = Assert.Single(RuleStore.Import(file));

        Assert.False(imported.IsEnabled);
        Assert.NotEqual(rule.Id, imported.Id);
        Assert.NotEqual(rule.Steps[0].Id, imported.Steps[0].Id);
        Rule copy = RuleStore.Duplicate(rule);
        Assert.Equal(("Eins (Kopie)", false), (copy.Name, copy.IsEnabled));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("kein JSON")]
    [InlineData("""{ "Format": "AnWa-IMAP-Archiver rules", "Version": 1, "Rules": [null] }""")]
    [InlineData("""{ "Format": "AnWa-IMAP-Archiver rules", "Version": 1, "Rules": [{ "Name": "a", "Steps": [{ "Type": "Unknown" }] }] }""")]
    [InlineData("""{ "Format": "AnWa-IMAP-Archiver rules", "Version": 1, "Rules": [{ "Name": "a", "Steps": [{ "Type": "Branch", "Condition": { "Items": [null] } }] }] }""")]
    [InlineData("""{ "Format": "AnWa-IMAP-Archiver rules", "Version": 1, "Rules": [{ "Name": "a", "Steps": [{ "Kind": "Trash" }] }] }""")]
    public void A_damaged_file_is_set_aside(string content)
    {
        File.WriteAllText(Path.Combine(_folder, RuleStore.FileName), content);

        Assert.Empty(Store.Load(out string? problem));

        Assert.NotNull(problem);
        Assert.Equal(content, File.ReadAllText(Assert.Single(Directory.GetFiles(_folder))));
    }

    [Fact]
    public void A_file_of_a_newer_version_is_refused()
    {
        string file = Path.Combine(_folder, "neu.json");
        File.WriteAllText(file, """{ "Format": "AnWa-IMAP-Archiver rules", "Version": 2, "Rules": [] }""");
        Assert.Contains("neueren Version", Assert.Throws<RuleException>(() => RuleStore.Import(file)).Message, StringComparison.Ordinal);
    }
}
