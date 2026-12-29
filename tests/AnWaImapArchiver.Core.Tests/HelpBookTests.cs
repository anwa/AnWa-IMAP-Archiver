using System.Text.RegularExpressions;

using AnWaImapArchiver.Core.Help;

namespace AnWaImapArchiver.Core.Tests;

public partial class HelpBookTests
{
    [Fact]
    public void EveryTopicOfTheApplicationExists()
    {
        string[] used = [.. Directory.EnumerateFiles(Path.Combine(ManualTests.Root(), "src", "AnWaImapArchiver.App"), "*.*", SearchOption.AllDirectories)
            .Where(f => Path.GetExtension(f) is ".cs" or ".xaml" && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(f => UsedTopics().Matches(File.ReadAllText(f))).Select(m => m.Groups[1].Value).Distinct()];

        Assert.Contains("erste-schritte", used);
        Assert.Contains("endgültig-löschen", used);
        Assert.All(used, id => Assert.NotNull(HelpBook.Default.Find(id)));
    }

    /// <summary>What the reader does not know would be shown with its marks.</summary>
    [Fact]
    public void TheReaderKnowsEverythingInTheManual()
    {
        IReadOnlyList<HelpTopic> topics = HelpBook.Default.Topics;
        Assert.Equal(topics.Count, topics.Select(t => t.Id).Distinct().Count());
        Assert.All(topics, t => Assert.NotEmpty(t.Blocks));

        HelpBlock[] blocks = [.. topics.SelectMany(t => t.Blocks)];
        Assert.All(blocks.Where(b => b.Kind == HelpBlockKind.Picture), b =>
        {
            using Stream? file = HelpBook.OpenFile(b.Text);
            Assert.NotNull(file);
        });
        Assert.All(blocks.Where(b => b.Rows is not null), b => Assert.Single(b.Rows!.Select(r => r.Count).Distinct()));

        HelpInline[] inlines = [.. blocks.Where(b => b.Kind is not (HelpBlockKind.Code or HelpBlockKind.Picture))
            .SelectMany(b => b.Rows is null ? [b.Text] : b.Rows.SelectMany(r => r)).SelectMany(HelpBook.Inlines)];
        Assert.All(inlines.Where(i => i.Style != HelpStyle.Code), i => Assert.DoesNotMatch(@"\*\*|`|\]\(|^#|^\||^>|^- |!\[", i.Text));
        Assert.All(inlines.Where(i => i.Style == HelpStyle.Link), i =>
            Assert.True(i.Target.StartsWith("https://", StringComparison.Ordinal) || HelpBook.Default.Find(i.Target[1..]) is not null, i.Target));
    }

    [Fact]
    public void ReadsTheElements()
    {
        HelpBook book = HelpBook.Parse("# Titel\r\n\r\nText\r\n\r\n## Inhalt\n\n- [A b](#a-b)\n\n## A b: „C“\n\n1. Eins\n   - Unter **fett**\n\n> Hinweis\n\n| X | Y |\n|---|---|\n| 1 | 2 |\n\n### D\n\n```text\n# kein Titel\n\n- x\n```\n![Bild](images/x.png)\n");

        Assert.Equal(["titel", "a-b-c", "d"], book.Topics.Select(t => t.Id));
        Assert.Equal([1, 1, 2], book.Topics.Select(t => t.Level));
        IReadOnlyList<HelpBlock> blocks = book.Topics[1].Blocks;
        Assert.Equal([HelpBlockKind.Item, HelpBlockKind.Item, HelpBlockKind.Quote, HelpBlockKind.Table], blocks.Select(b => b.Kind));
        Assert.Equal([("1.", 0), ("•", 1)], blocks.Take(2).Select(b => (b.Marker, b.Level)));
        Assert.Equal([["X", "Y"], ["1", "2"]], blocks[3].Rows!);
        Assert.Equal([new HelpBlock(HelpBlockKind.Code, "# kein Titel\n\n- x"), new HelpBlock(HelpBlockKind.Picture, "images/x.png", "Bild")], book.Topics[2].Blocks);
        Assert.Equal([new("a "), new("b", HelpStyle.Bold), new(" "), new("c", HelpStyle.Code), new("d", HelpStyle.Link, "#e")], HelpBook.Inlines("a **b** `c`[d](#e)"));
    }

    [Fact]
    public void SearchFindsAllWordsAndTheTitleFirst()
    {
        Assert.Equal("gmail", HelpBook.Default.Search("GMAIL")[0].Id);
        Assert.Contains(HelpBook.Default.Search("uidplus message-id"), t => t.Id == "die-prüfung-vor-dem-löschen");
        Assert.Empty(HelpBook.Default.Search("gmail gibtesnicht"));
        Assert.Equal(HelpBook.Default.Topics.Count, HelpBook.Default.Search(" ").Count);
        Assert.Equal([("Der ", false), ("Ordner", true), (" (x)", false)], HelpBook.Mark("Der Ordner (x)", ["ordner"]));
        Assert.Equal([("a ", false), ("(x)", true)], HelpBook.Mark("a (x)", ["(X)"]));
        Assert.Equal([("a", false)], HelpBook.Mark("a", []));
    }

    [GeneratedRegex("(?:HelpContext\\.Topic=|SetTopic\\(\\w+, |FirstTopic = )\"([^\"]+)\"")]
    private static partial Regex UsedTopics();
}
