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
    public void Ranges_include_both_ends()
    {
        static RuleCheck Size(double? from, double? to) => new() { Property = RuleProperty.Size, Test = RuleTest.Between, Number = from, NumberTo = to };
        static RuleCheck Period(DateOnly? from, DateOnly? to) => new() { Property = RuleProperty.Date, Test = RuleTest.Between, From = from, To = to };
        static bool? Test(RuleCheck check, MailFacts mail) => RuleEvaluator.Test(check, mail, s_now);
        MailFacts big = s_mail with { Size = 5 * 1024 * 1024 };
        MailFacts late = s_mail with { Date = new DateTimeOffset(new DateTime(2026, 3, 31, 23, 59, 0, DateTimeKind.Local)) };
        DateOnly january = new(2026, 1, 1), march = new(2026, 3, 31);

        Assert.Equal([true, true, false, false, null], new[] { Size(5, 5), Size(1, 10), Size(6, 10), Size(1, 4.9), Size(1, null) }.Select(c => Test(c, big)));
        Assert.Equal([true, true, true, true, false, false, null], new[] { Period(january, march), Period(march, march), Period(january, null), Period(null, march), Period(march.AddDays(1), null), Period(null, march.AddDays(-1)), Period(null, null) }.Select(c => Test(c, late)));
        Assert.Null(Test(Period(january, march), s_mail with { Date = null }));
        Assert.Equal([true, false, null], new bool?[] { true, false, null }.Select(a => Test(Check(RuleProperty.Archived, RuleTest.Yes), s_mail with { IsArchived = a })));

        Assert.Equal("Größe 1 bis 4,9 MB und Datum 01.01.2026 bis 31.03.2026 und Datum ab 01.01.2026 und Datum bis 31.03.2026 und nicht archiviert",
            RuleText.Describe(All(Size(1, 4.9), Period(january, march), Period(january, null), Period(null, march), Check(RuleProperty.Archived, RuleTest.No))));

        static int Problems(RuleCheck check) => RuleValidation.Check(Rule("R", When(check, Do(RuleActionKind.Keep)))).Count;
        Assert.Equal([0, 1, 1, 1, 0, 0, 1, 1], new[] { Size(1, 2), Size(null, 2), Size(1, null), Size(2, 1), Period(january, null), Period(null, march), Period(null, null), Period(march, january) }.Select(Problems));
        Rule archive = Rule("R", When(Check(RuleProperty.Archived, RuleTest.Yes), Do(RuleActionKind.Keep)));
        archive.Scope.Place = RulePlace.Archive;
        Assert.Single(RuleValidation.Check(archive));
    }

    [Fact]
    public void Every_property_is_offered_and_starts_with_a_fitting_test()
    {
        Assert.Equal(Enum.GetValues<RuleProperty>(), RuleCheck.Properties.Order());
        Assert.All(RuleCheck.Properties, p => Assert.Contains(RuleCheck.For(p).Test, RuleCheck.TestsFor(p)));

        RuleCheck check = Check(RuleProperty.Subject, RuleTest.Is, "a");
        check.ChangeTo(RuleProperty.Sender);
        Assert.Equal((RuleTest.Is, 1), (check.Test, check.Values.Count));
        check.ChangeTo(RuleProperty.Date);
        Assert.Equal((RuleTest.Between, 0), (check.Test, check.Values.Count));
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

        (double, double)[] places = [.. RuleGraph.AllNodes(rule).Select(s => (s.X!.Value, s.Y!.Value))];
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

        BlockSize SizeOf(RuleNode? node) => node == outer ? new(500, 400) : node == inner ? new(220, 300) : RuleGraph.SizeFor(node);
        RuleGraph.Arrange(rule, all: false, SizeOf);

        Assert.Equal(place, (outer.X, outer.Y));
        (double X, double Y, BlockSize Size)[] blocks = [(rule.X!.Value, rule.Y!.Value, SizeOf(null)), .. RuleGraph.AllNodes(rule).Select(s => (s.X!.Value, s.Y!.Value, SizeOf(s)))];
        Assert.DoesNotContain(blocks, a => blocks.Any(b => a != b && a.X < b.X + b.Size.Width && b.X < a.X + a.Size.Width && a.Y < b.Y + b.Size.Height && b.Y < a.Y + a.Size.Height));
    }

    [Fact]
    public void A_condition_becomes_blocks_with_the_same_meaning()
    {
        RuleCheck header = new() { Property = RuleProperty.Header, Test = RuleTest.Present, Header = "List-Unsubscribe" };
        RuleGroup none = new() { Mode = RuleGroupMode.None, Items = [Check(RuleProperty.Flagged, RuleTest.Yes), Check(RuleProperty.Contact, RuleTest.Yes)] };
        RuleBranch branch = When(All(header, none), Do(RuleActionKind.Keep));
        Rule rule = Rule("Newsletter", branch);
        string text = RuleText.Describe(branch.Condition);

        RuleGraph.Normalize(rule);
        RuleGraph.Normalize(rule);

        RuleGroup and = Assert.IsType<RuleGroup>(Assert.Single(branch.Condition.Items));
        RuleGroup or = Assert.IsType<RuleGroup>(Assert.Single(none.Items));
        Assert.Equal((RuleGroupMode.All, RuleGroupMode.Any), (and.Mode, or.Mode));
        Assert.Equal([new(and, branch), new(header, and), new(none, and), new(or, none), new(or.Items[0], or), new(or.Items[1], or)], RuleGraph.GetConditionLinks(rule));
        Assert.Equal(6, RuleGraph.AllConditions(rule).Count);
        Assert.Equal("Kopfzeile List-Unsubscribe vorhanden und nicht (markiert oder Absender ist ein Kontakt)", text);
        Assert.Equal(text, RuleText.Describe(branch.Condition));

        RuleWalk walk = RuleEvaluator.Walk(rule, s_mail, s_now);
        Assert.Equal(RuleActionKind.Keep, walk.Placement?.Kind);
        Assert.Equal((true, true, true, false, false), (walk.Results[and.Id], walk.Results[header.Id], walk.Results[none.Id], walk.Results[or.Id], walk.Results[or.Items[0].Id]));
    }

    [Fact]
    public void Results_are_connected_and_can_be_used_several_times()
    {
        RuleBranch first = new(), second = new();
        first.Else.Add(second);
        Rule rule = Rule("Logik", first);
        RuleCheck a = Check(RuleProperty.Attachment, RuleTest.Yes), b = Check(RuleProperty.Flagged, RuleTest.Yes);
        RuleGroup or = new() { Mode = RuleGroupMode.Any }, not = new() { Mode = RuleGroupMode.None };
        foreach (RuleCondition condition in new RuleCondition[] { a, b, or, not })
        {
            RuleGraph.Add(rule, condition);
        }

        RuleGraph.Connect(rule, a, or);
        RuleGraph.Connect(rule, b, or);
        RuleGraph.Connect(rule, or, not);
        RuleGraph.Connect(rule, not, first);
        RuleGraph.Connect(rule, b, second);

        Assert.Empty(rule.LooseConditions);
        Assert.Equal([second, or], RuleGraph.TargetsOf(rule, b));
        Assert.NotNull(RuleGraph.WhyNot(rule, b, a));
        Assert.NotNull(RuleGraph.WhyNot(rule, a, or));
        Assert.NotNull(RuleGraph.WhyNot(rule, not, or));
        Assert.NotNull(RuleGraph.WhyNot(rule, or, or));
        Assert.NotNull(RuleGraph.WhyNot(rule, a, Do(RuleActionKind.Keep)));

        // "Wenn" and "NICHT" have one input: the new condition takes it, the old one stays as a loose block.
        RuleGraph.Connect(rule, a, first);
        Assert.Equal([a], first.Condition.Items);
        Assert.Equal([not], rule.LooseConditions);
        RuleGraph.Disconnect(rule, a, first);
        Assert.Equal([not], rule.LooseConditions);
        RuleGraph.Remove(rule, or);
        Assert.Empty(not.Items);
        Assert.Equal([not, a], rule.LooseConditions);
        Assert.Equal([second], RuleGraph.TargetsOf(rule, b));
    }

    [Fact]
    public void A_new_condition_goes_where_it_fits()
    {
        RuleBranch branch = new();
        Rule rule = Rule("Einfügen", branch);
        RuleCheck a = Insert(branch, Check(RuleProperty.Attachment, RuleTest.Yes));
        Assert.Equal([a], branch.Condition.Items);
        RuleGroup and = Insert(a, new RuleGroup());
        Assert.Equal([and], branch.Condition.Items);
        RuleCheck b = Insert(and, Check(RuleProperty.Flagged, RuleTest.Yes));
        RuleCheck c = Insert(b, Check(RuleProperty.Unread, RuleTest.Yes));
        Assert.Equal([a, b, c], and.Items);
        RuleGroup not = Insert(b, new RuleGroup { Mode = RuleGroupMode.None });
        Assert.Equal([a, not, c], and.Items);
        Assert.Equal([b], not.Items);
        RuleGroup or = Insert(branch, new RuleGroup { Mode = RuleGroupMode.Any });
        Assert.Equal([or], branch.Condition.Items);
        Assert.Equal([and], or.Items);
        Assert.Empty(rule.LooseConditions);

        // There is no free input.
        RuleCheck loose = Insert(branch, Check(RuleProperty.Contact, RuleTest.Yes));
        Assert.Equal([loose], rule.LooseConditions);

        T Insert<T>(RuleNode beside, T condition) where T : RuleCondition
        {
            RuleGraph.Add(rule, condition);
            RuleGraph.Insert(rule, beside, condition);
            return condition;
        }
    }

    [Fact]
    public void A_new_block_goes_through_the_selected_connection()
    {
        RuleAction flag = Do(RuleActionKind.Flag), keep = Do(RuleActionKind.Keep);
        RuleCheck a = Check(RuleProperty.Attachment, RuleTest.Yes), b = Check(RuleProperty.Flagged, RuleTest.Yes);
        RuleBranch branch = When(a, keep);
        Rule rule = Rule("Linie", flag, branch);

        // On the way of the mail.
        RuleAction read = Insert(new LinkAnchor(new(flag, RulePort.Next, branch)), Do(RuleActionKind.MarkRead), "zwischen „Markieren“ und „Wenn“");
        Assert.Equal([flag, read, branch], rule.Steps);
        RuleAction copy = Insert(new InputAnchor(keep, false), Do(RuleActionKind.Copy, "A"), "zwischen „Wenn“ bei „ja“ und „Im Ordner lassen“");
        Assert.Equal([copy, keep], branch.Then);
        RuleAction trash = Insert(new OutputAnchor(branch, RulePort.No), Do(RuleActionKind.Trash), "hinter „Wenn“ bei „nein“");
        Assert.Equal([trash], branch.Else);

        // On the way of a result.
        RuleGroup and = Insert(new ResultAnchor(new(a, branch)), new RuleGroup(), "zwischen „mit Anhang“ und „Wenn“");
        Assert.Equal([and], branch.Condition.Items);
        Assert.Equal([a], and.Items);
        Insert(new ResultAnchor(new(a, and)), b, "am Eingang von „UND“");
        Assert.Equal([a, b], and.Items);
        RuleGroup or = Insert(new OutputAnchor(b, RulePort.Result), new RuleGroup { Mode = RuleGroupMode.Any }, "hinter „markiert“");
        Assert.Equal([and, or], RuleGraph.TargetsOf(rule, b));
        RuleGroup not = Insert(new InputAnchor(branch, true), new RuleGroup { Mode = RuleGroupMode.None }, "zwischen „UND“ und „Wenn“");
        Assert.Equal([not], branch.Condition.Items);
        Assert.Equal([or], rule.LooseConditions);

        // What does not fit is not connected.
        Assert.Null(RuleGraph.PlanInsertion(rule, new LinkAnchor(new(flag, RulePort.Next, read)), Do(RuleActionKind.Trash)));
        Assert.Null(RuleGraph.PlanInsertion(rule, new LinkAnchor(new(flag, RulePort.Next, read)), new RuleGroup()));
        Assert.Null(RuleGraph.PlanInsertion(rule, new ResultAnchor(new(a, and)), new RuleBranch()));
        Assert.Null(RuleGraph.PlanInsertion(rule, new InputAnchor(branch, true), Check(RuleProperty.Unread, RuleTest.Yes)));
        Assert.Null(RuleGraph.PlanInsertion(rule, null, new RuleGroup()));

        T Insert<T>(RuleAnchor anchor, T node, string where) where T : RuleNode
        {
            if (node is RuleCondition condition)
            {
                RuleGraph.Add(rule, condition);
            }
            else
            {
                RuleGraph.Add(rule, (RuleStep)(RuleNode)node);
            }

            RuleInsertion plan = Assert.IsType<RuleInsertion>(RuleGraph.PlanInsertion(rule, anchor, node));
            Assert.Equal(where, plan.Where);
            plan.Connect();
            return node;
        }
    }

    [Fact]
    public void Several_blocks_are_deleted_and_the_rest_stays()
    {
        RuleCheck a = Check(RuleProperty.Attachment, RuleTest.Yes), b = Check(RuleProperty.Flagged, RuleTest.Yes);
        RuleGroup and = All(a, b);
        RuleBranch branch = When(All(and, a), Do(RuleActionKind.Keep));
        Rule rule = Rule("Löschen", branch);
        RuleGraph.Normalize(rule);

        RuleGraph.RemoveAll(rule, [branch, .. RuleGraph.TargetsOf(rule, and), and]);

        Assert.Equal([a, b], rule.LooseConditions.OrderBy(c => c == b));
        Assert.Equal(RuleActionKind.Keep, Assert.IsType<RuleAction>(Assert.Single(rule.Steps)).Kind);
    }

    [Fact]
    public void The_only_input_of_a_deleted_logic_block_takes_its_place()
    {
        RuleCheck a = Check(RuleProperty.Attachment, RuleTest.Yes), b = Check(RuleProperty.Flagged, RuleTest.Yes);
        RuleGroup or = new() { Mode = RuleGroupMode.Any, Items = [a] };
        RuleGroup and = All(or, b);
        RuleBranch branch = When(and, Do(RuleActionKind.Keep));
        Rule rule = Rule("Schließen", branch);
        RuleGraph.Normalize(rule);

        RuleGraph.RemoveAll(rule, [or]);
        Assert.Equal([a, b], and.Items.OrderBy(c => c == b));

        RuleGraph.RemoveAll(rule, [and, a]);
        Assert.Equal([b], branch.Condition.Items);
        Assert.Empty(rule.LooseConditions);
    }

    [Fact]
    public void A_rule_is_tried_with_made_up_results()
    {
        RuleCheck a = Check(RuleProperty.Subject, RuleTest.Contains), b = Check(RuleProperty.Flagged, RuleTest.Yes);
        RuleBranch inner = When(b, Do(RuleActionKind.Trash));
        RuleBranch outer = When(new RuleGroup { Mode = RuleGroupMode.None, Items = [a] }, inner);
        outer.Else.Add(Do(RuleActionKind.Keep));
        Rule rule = Rule("Probe", outer);
        RuleGraph.Normalize(rule);

        RuleWalk walk = RuleEvaluator.Try(rule, c => c == a);

        Assert.Equal(RuleActionKind.Keep, walk.Placement?.Kind);
        Assert.Equal((true, false, false), (walk.Results[a.Id], walk.Results[outer.Condition.Items[0].Id], walk.Results[b.Id]));
        Assert.Equal(RuleActionKind.Trash, RuleEvaluator.Try(rule, c => c == b).Placement?.Kind);
    }

    [Fact]
    public void Conditions_get_places_beside_their_branch()
    {
        RuleBranch inner = When(new RuleGroup { Mode = RuleGroupMode.Any, Items = [Check(RuleProperty.Attachment, RuleTest.Yes), Check(RuleProperty.Unread, RuleTest.Yes)] }, Do(RuleActionKind.Trash));
        inner.Else.Add(Do(RuleActionKind.Keep));
        RuleBranch outer = When(All(Check(RuleProperty.Flagged, RuleTest.Yes), new RuleGroup { Mode = RuleGroupMode.None, Items = [Check(RuleProperty.Contact, RuleTest.Yes), Check(RuleProperty.Subject, RuleTest.Is, "a")] }), inner);
        outer.Else.Add(Do(RuleActionKind.Flag));
        Rule rule = Rule("Plätze", outer);
        RuleGraph.Add(rule, Check(RuleProperty.Subject, RuleTest.Is, "b"));

        RuleGraph.Arrange(rule, all: true);

        (double X, double Y, BlockSize Size)[] blocks = [(rule.X!.Value, rule.Y!.Value, RuleGraph.SizeFor(null)), .. RuleGraph.AllNodes(rule).Select(n => (n.X!.Value, n.Y!.Value, RuleGraph.SizeFor(n)))];
        Assert.DoesNotContain(blocks, a => blocks.Any(b => a != b && a.X < b.X + b.Size.Width && b.X < a.X + a.Size.Width && a.Y < b.Y + b.Size.Height && b.Y < a.Y + a.Size.Height));
        Assert.All(blocks, b => Assert.True(b.X >= 0 && b.Y >= 0));
        Assert.All(RuleGraph.GetConditionLinks(rule), l => Assert.True(l.From.X < l.To.X));

        // A tree that grows to the left moves everything, so that nothing lies outside.
        rule.X = outer.X = 0;
        RuleGraph.Arrange(rule, all: false);
        Assert.All(RuleGraph.AllNodes(rule), n => Assert.True(n.X >= 0));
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
    public void A_condition_in_two_places_stays_one_after_loading()
    {
        RuleCheck shared = RuleTests.Check(RuleProperty.Flagged, RuleTest.Yes);
        RuleBranch second = RuleTests.When(shared, RuleTests.Do(RuleActionKind.Keep));
        RuleBranch first = RuleTests.When(RuleTests.All(shared, RuleTests.Check(RuleProperty.Attachment, RuleTest.Yes)), second);
        Rule rule = RuleTests.Rule("Zweimal", first);
        RuleGraph.Normalize(rule);
        RuleGraph.Add(rule, RuleTests.Check(RuleProperty.Unread, RuleTest.Yes));
        Store.Save([rule]);

        Rule loaded = Assert.Single(Store.Load(out _));

        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(rule, JsonFile.Options), System.Text.Json.JsonSerializer.Serialize(loaded, JsonFile.Options));
        RuleCondition one = Assert.Single(((RuleBranch)((RuleBranch)loaded.Steps[0]).Then[0]).Condition.Items);
        Assert.Equal(2, RuleGraph.TargetsOf(loaded, one).Count);
        Rule copy = RuleStore.Duplicate(loaded);
        Assert.Equal(4, RuleGraph.AllConditions(copy).Count);
        Assert.Empty(RuleGraph.AllNodes(copy).Select(n => n.Id).Intersect(RuleGraph.AllNodes(loaded).Select(n => n.Id)));

        // The same ID with another content is another condition.
        string path = Path.Combine(_folder, RuleStore.FileName);
        string text = File.ReadAllText(path);
        int last = text.LastIndexOf("\"Test\": \"Yes\"", text.IndexOf("\"Kind\"", StringComparison.Ordinal), StringComparison.Ordinal);
        File.WriteAllText(path, text.Remove(last, 13).Insert(last, "\"Test\": \"No\""));
        Assert.Equal(5, RuleGraph.AllConditions(Assert.Single(Store.Load(out _))).Count);
    }

    [Fact]
    public void Rules_of_the_first_format_are_read_and_arranged_again()
    {
        File.WriteAllText(Path.Combine(_folder, RuleStore.FileName), """
            { "Format": "AnWa-IMAP-Archiver rules", "Version": 1, "Rules": [{ "Id": "a", "Name": "Alt", "IsEnabled": true, "X": 24, "Y": 24, "Steps": [
              { "Type": "Branch", "Id": "b", "X": 274, "Y": 24, "Condition": { "Mode": "Any", "Items": [
                { "Type": "Check", "Property": "Flagged", "Test": "Yes" }, { "Type": "Check", "Property": "Unread", "Test": "Yes" }] },
                "Then": [{ "Type": "Action", "Id": "c", "Kind": "Keep", "X": 524, "Y": 24 }] }] }] }
            """);

        Rule rule = Assert.Single(Store.Load(out string? problem));

        Assert.Null(problem);
        Assert.True(rule.IsEnabled);
        Assert.Empty(RuleValidation.Check(rule));
        Assert.Equal("markiert oder ungelesen", RuleText.Describe(((RuleBranch)rule.Steps[0]).Condition.Items[0]));
        Assert.All(RuleGraph.AllNodes(rule), n => Assert.Null(n.X));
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
        File.WriteAllText(file, """{ "Format": "AnWa-IMAP-Archiver rules", "Version": 4, "Rules": [] }""");
        Assert.Contains("neueren Version", Assert.Throws<RuleException>(() => RuleStore.Import(file)).Message, StringComparison.Ordinal);
    }
}
