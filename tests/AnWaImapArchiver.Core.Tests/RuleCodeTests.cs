using System.Text.Json;

using AnWaImapArchiver.Core.Rules;
using AnWaImapArchiver.Core.Services;

using static AnWaImapArchiver.Core.Tests.RuleTests;

namespace AnWaImapArchiver.Core.Tests;

public sealed class RuleCodeTests
{
    private const string Head = "@regel(\"R\")\ndef r(mail):\n";

    private static Rule Read(string body) => Assert.Single(RuleCode.Read(Head + string.Concat(body.Split('\n').Select(l => $"    {l}\n"))));

    /// <summary>Everything that has a meaning, without the numbers of the blocks.</summary>
    private static string Meaning(Rule rule)
    {
        Rule copy = RuleStore.Copy([rule])[0];
        RuleGraph.Normalize(copy);
        copy.Id = "rule";
        int number = 0;
        foreach (RuleNode node in RuleGraph.AllNodes(copy))
        {
            (node.Id, node.X, node.Y, node.Width, node.Height) = ($"{number++}", null, null, null, null);
        }

        foreach (RuleBranch branch in RuleGraph.AllSteps(copy).OfType<RuleBranch>())
        {
            branch.Condition.Id = "root";
        }

        return JsonSerializer.Serialize(copy, JsonFile.Options);
    }

    [Fact]
    public void A_rule_is_written_as_readable_code()
    {
        RuleGroup not = new() { Mode = RuleGroupMode.None, Items = [Check(RuleProperty.Flagged, RuleTest.Yes), Check(RuleProperty.Subject, RuleTest.Contains, "Rechnung", "Paket")] };
        RuleBranch branch = When(All(new RuleCheck { Property = RuleProperty.Header, Test = RuleTest.Present, Header = "List-Unsubscribe" }, not), Do(RuleActionKind.Move, "Newsletter"));
        RuleBranch second = When(new RuleCheck { Property = RuleProperty.Size, Test = RuleTest.Greater, Number = 2.5 }, Do(RuleActionKind.Flag), Do(RuleActionKind.Archive));
        second.Else.Add(Do(RuleActionKind.Keep));
        branch.Else.Add(second);

        Assert.Equal("""
            @regel("Newsletter & Co.", aktiv=True, ort="Server", ordner="Posteingang")
            def newsletter_co(mail):
                if (
                    mail.kopfzeile("List-Unsubscribe").vorhanden
                    and not (mail.markiert or mail.betreff.enthält("Rechnung", "Paket"))
                ):
                    verschieben("Newsletter")
                elif mail.größe_mb > 2.5:
                    markieren()
                    archivieren()
                else:
                    behalten()

            """.ReplaceLineEndings("\n"), RuleCode.Write(Rule("Newsletter & Co.", branch)));
    }

    [Fact]
    public void Every_rule_comes_back_from_its_code()
    {
        RuleCheck shared = Check(RuleProperty.Contact, RuleTest.No);
        RuleGroup both = new() { Mode = RuleGroupMode.Any, Items = [shared, Check(RuleProperty.Sender, RuleTest.Is, "a \"b\" \\ c", "Zeile\n\t2\u0001", "ä, ö")] };
        RuleBranch inner = When(All(both, shared, new RuleGroup()), new RuleAction { Kind = RuleActionKind.Move, Folder = "Ä/B", Account = "a@b" });
        RuleBranch outer = When(new RuleGroup { Mode = RuleGroupMode.None, Items = [new RuleGroup { Mode = RuleGroupMode.None, Items = [both] }] }, Do(RuleActionKind.MarkRead), Do(RuleActionKind.Copy, "X"), inner);
        outer.Else.Add(new RuleBranch { Else = [Do(RuleActionKind.Trash)] });
        Rule rule = Rule("7 „Alles“", outer);
        rule.IsEnabled = false;
        rule.Scope = new RuleScope { Place = RulePlace.Archive, Accounts = ["a@b", "c@d"], Folders = RuleFolders.Chosen, ChosenFolders = ["A/B", "C"], WithSubfolders = true };
        rule.Loose.Add(new RuleChain { Steps = [Do(RuleActionKind.Archive, "Alt"), When(shared, Do(RuleActionKind.Move))] });
        rule.LooseConditions.AddRange(
        [
            new RuleGroup { Mode = RuleGroupMode.Any, Items = [new RuleCheck { Property = RuleProperty.Age, Test = RuleTest.Less }] },
            new RuleGroup { Mode = RuleGroupMode.None },
            Check(RuleProperty.Text, RuleTest.StartsWith, [.. Enumerable.Range(0, 40).Select(i => $"Wort {i}")]),
        ]);

        string code = RuleCode.Write([rule, Rule("Zweite", Do(RuleActionKind.Keep)), Rule("Leer")]);
        List<Rule> read = RuleCode.Read(code);

        Assert.Equal(3, read.Count);
        Assert.Equal(Meaning(rule), Meaning(read[0]));
        Assert.Equal(code, RuleCode.Write(read));
        Assert.All(code.Split('\n'), l => Assert.True(l.Length <= 120, l));
    }

    [Fact]
    public void Ranges_and_dates_come_back_from_their_code()
    {
        const string condition = "mail.größe_mb.zwischen(1, 2.5) and mail.alter_tage.zwischen(7, None) and mail.datum.zwischen(\"2026-01-01\", \"2026-03-31\") and mail.datum.ab(\"2026-01-01\") and mail.datum.bis(\"2026-03-31\") and mail.datum.zwischen(None, None) and mail.archiviert and mail.nicht_archiviert";

        Rule rule = Read($"if {condition}:\n    behalten()");

        string code = RuleCode.Write(rule);
        Assert.All(condition.Split(" and "), c => Assert.Contains(c, code, StringComparison.Ordinal));
        Assert.Equal(code, RuleCode.Write(Assert.Single(RuleCode.Read(code))));
        Assert.Equal(code, RuleCode.Write(RuleStore.Copy([rule])[0]));
        Assert.Contains("mail.datum.ab(\"2026-01-31\")", RuleCode.Write(Read("if mail.datum.ab(\"31.1.2026\"):\n    behalten()")), StringComparison.Ordinal);
    }

    [Fact]
    public void And_binds_more_tightly_than_or()
    {
        Rule rule = Read("if mail.anhang or not mail.kontakt and mail.markiert: papierkorb()");

        Assert.Equal("mit Anhang oder (nicht (Absender ist ein Kontakt) und markiert)", RuleText.Describe(Assert.IsType<RuleBranch>(Assert.Single(rule.Steps)).Condition.Items[0]));
    }

    [Fact]
    public void What_stands_below_an_if_follows_on_its_open_ways()
    {
        Rule rule = Read("""
            wichtig = mail.kontakt
            if wichtig:
                markieren()
            elif mail.anhang:
                behalten()
            if mail.alter_tage > 30:
                archivieren()
            """.ReplaceLineEndings("\n"));

        var first = Assert.IsType<RuleBranch>(Assert.Single(rule.Steps));
        var second = Assert.IsType<RuleBranch>(Assert.Single(first.Else));
        Assert.Equal(2, first.Then.Count);
        Assert.Single(second.Then);
        Assert.IsType<RuleBranch>(Assert.Single(second.Else));
        Assert.Empty(RuleValidation.Check(rule));
        Assert.Equal(rule.Steps.Count, RuleStore.Copy([rule])[0].Steps.Count);
    }

    [Theory]
    [InlineData("verschieben()", 3, "braucht einen Ordner")]
    [InlineData("pass\nlöschen()", 4, "keine Aktion")]
    [InlineData("if mail.betreff == \"x\":\n    pass", 3, "Vergleich")]
    [InlineData("if mail.betref.ist(\"x\"):\n    pass", 3, "mail.betref")]
    [InlineData("if mail.größe_mb > 1,5:\n    pass", 3, "„:“")]
    [InlineData("if mail.größe_mb.ab(1):\n    pass", 3, "zwischen(…)")]
    [InlineData("if mail.größe_mb.zwischen(1):\n    pass", 3, "„,“")]
    [InlineData("if mail.datum > 5:\n    pass", 3, "„.“")]
    [InlineData("if mail.datum.ab(\"2026-02-30\"):\n    pass", 3, "Datum")]
    [InlineData("if mail.anhang:\nbehalten()", 3, "eingerückte Zeile")]
    [InlineData("if mail.anhang:\n    behalten()\nelse:\n    behalten()\nmarkieren()", 7, "nie erreicht")]
    [InlineData("else:\n    pass", 3, "fehlt das „if“")]
    [InlineData("if (mail.anhang:\n    pass", 3, "schließende Klammer")]
    [InlineData("if fremd:\n    pass", 3, "nicht bekannt")]
    [InlineData("verschieben(„A“)", 3, "geraden Anführungszeichen")]
    [InlineData("verschieben(\"A)", 3, "schließende Anführungszeichen")]
    [InlineData("a = mail.anhang\na = mail.kontakt", 4, "schon vergeben")]
    [InlineData("__import__(\"os\")", 3, "keine Aktion")]
    public void A_mistake_names_its_line(string body, int line, string text)
    {
        RuleCodeException error = Assert.Throws<RuleCodeException>(() => Read(body));
        Assert.Equal(line, error.Line);
        Assert.Contains(text, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Code_that_could_not_be_saved_is_refused()
    {
        string[] codes =
        [
            Head + "    if " + new string('(', 5000) + "mail.anhang" + new string(')', 5000) + ":\n        pass\n",
            Head + "    if " + string.Concat(Enumerable.Repeat("not ", 5000)) + "mail.anhang:\n        pass\n",
            Head + "    if mail.anhang:\n        pass\n" + string.Concat(Enumerable.Repeat("    elif mail.kontakt:\n        pass\n", 5000)),
            Head + string.Concat(Enumerable.Range(1, 35).Select(i => new string(' ', 4 * i) + "if mail.anhang:\n")) + new string(' ', 144) + "pass\n",
            Head + string.Concat(Enumerable.Repeat("    if mail.anhang:\n        markieren()\n", 40)),
        ];
        Assert.All(codes, c => Assert.Throws<RuleCodeException>(() => RuleCode.Read(c)));
    }

    [Fact]
    public void Applied_code_keeps_the_places_of_blocks()
    {
        RuleCheck subject = Check(RuleProperty.Subject, RuleTest.Contains, "a"), flagged = Check(RuleProperty.Flagged, RuleTest.Yes);
        RuleBranch branch = When(All(subject, flagged), Do(RuleActionKind.Move, "Alt"));
        Rule rule = Rule("Alt", branch);
        RuleGraph.Normalize(rule);
        (subject.X, flagged.X, branch.X, branch.Width) = (10, 20, 30, 300);
        string id = rule.Id;

        Assert.False(RuleCode.Apply(rule, RuleCode.Write(rule) + "# Notiz\n"));
        Assert.Same(branch, rule.Steps[0]);

        Assert.True(RuleCode.Apply(rule, RuleCode.Write(rule).Replace("\"a\"", "\"b\"", StringComparison.Ordinal).Replace("\"Alt\"", "\"Neu\"", StringComparison.Ordinal)));
        Assert.Equal((id, "Neu"), (rule.Id, rule.Name));
        RuleBranch changed = Assert.IsType<RuleBranch>(rule.Steps[0]);
        Assert.Equal((branch.Id, 30, 300), (changed.Id, changed.X, changed.Width));
        Assert.Equal([10, 20], Assert.IsType<RuleGroup>(changed.Condition.Items[0]).Items.Select(i => i.X));
        Assert.Equal("Neu", Assert.IsType<RuleAction>(changed.Then[0]).Folder);

        Assert.Throws<RuleCodeException>(() => RuleCode.Apply(rule, "# leer"));
        Assert.Throws<RuleCodeException>(() => RuleCode.Apply(rule, RuleCode.Write([rule, rule])));
        Assert.Equal("Neu", rule.Name);
    }

    [Fact]
    public void Rules_are_exported_and_imported_as_code()
    {
        string path = Path.Combine(Path.GetTempPath(), $"anwa-{Guid.NewGuid():N}.py");
        try
        {
            Rule rule = Rule("Ordner", When(Check(RuleProperty.Recipient, RuleTest.Contains, "ä"), Do(RuleActionKind.Move, "Ä")));
            RuleStore.Export(path, [rule]);

            Rule read = Assert.Single(RuleStore.Import(path));
            Assert.False(read.IsEnabled);
            Assert.NotEqual(rule.Id, read.Id);
            read.IsEnabled = true;
            Assert.Equal(Meaning(rule), Meaning(read));

            File.WriteAllText(path, "import os");
            Assert.Contains("Zeile 1", Assert.Throws<RuleException>(() => RuleStore.Import(path)).Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
