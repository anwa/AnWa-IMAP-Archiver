using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace AnWaImapArchiver.Core.Tests;

public partial class ManualTests
{
    /// <summary>Words in bold that are not names in the application.</summary>
    private static readonly string[] s_descriptions =
    [
        "Das Wichtigste zuerst", "Sortieren", "Suche im Archiv", "Suche auf dem Server", "Einfache Filter", "Auf dem Server", "Im Archiv", "ja", "Einfügen", "Verknüpfen", "Größe", "Ansicht",
        "Labels sind Ordner", "Alle Nachrichten", "Verlass dich nicht darauf", "Datensicherung", "Mehrere PCs", "Anmeldung abgelehnt", "Archivordner nicht gefunden",
        "Mail in Thunderbird noch zu sehen", "Weitere Einzelheiten",
        "The most important thing first", "Sorting", "Search in the archive", "Search on the server", "Simple filters", "On the server", "In the archive", "yes", "Connecting", "Inserting", "Combining", "Several blocks", "Size", "View",
        "Signing in", "Labels are folders", "All Mail", "Deleting", "Do not rely on it", "Empty folders", "Backup", "Several PCs", "Sign-in refused", "Archive folder not found",
        "Mails stayed on the server", "Mail still visible in Thunderbird", "More details",
        // Made of a number and a text in the application.
        "… Mails ausführen…",
    ];

    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public void LinksAndPicturesExist(string language)
    {
        string text = Read(language);
        string[] anchors = [.. Headings().Matches(text).Select(m => NotInAnchor().Replace(m.Groups[1].Value.ToLowerInvariant(), string.Empty).Replace(' ', '-'))];
        Assert.All(Anchors().Matches(text), m => Assert.Contains(m.Groups[1].Value, anchors));
        Assert.All(Pictures().Matches(text), m => Assert.True(File.Exists(Path.Combine(Root(), "docs", "manual", m.Groups[1].Value)), m.Value));
    }

    [Fact]
    public void BothLanguagesHaveTheSameParts()
    {
        Assert.Equal(Outline("de"), Outline("en"));

        static string[] Outline(string language) => [.. Parts().Matches(Read(language)).Select(m => m.Value)];
    }

    /// <summary>The manual names controls in bold. They must be called the same in the application.</summary>
    [Theory]
    [InlineData("de")]
    [InlineData("en")]
    public void BoldNamesExistInTheApplication(string language)
    {
        string source = string.Concat(Directory.EnumerateFiles(Path.Combine(Root(), "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => Path.GetExtension(f) is ".cs" or ".xaml" && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(File.ReadAllText));
        IEnumerable<string> names = Bold().Matches(Read(language)).Select(m => m.Groups[1].Value.TrimEnd(':'));
        Assert.All(names.Except(s_descriptions), name => Assert.Contains(name.TrimStart('+', ' '), source, StringComparison.Ordinal));
    }

    private static string Read(string language) => File.ReadAllText(Path.Combine(Root(), "docs", "manual", $"manual.{language}.md")).ReplaceLineEndings("\n");

    internal static string Root([CallerFilePath] string file = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));

    [GeneratedRegex("^#+ (.+)$", RegexOptions.Multiline)]
    private static partial Regex Headings();

    [GeneratedRegex(@"[^\w\- ]")]
    private static partial Regex NotInAnchor();

    [GeneratedRegex(@"\]\(#([^)]+)\)")]
    private static partial Regex Anchors();

    [GeneratedRegex(@"!\[[^\]]*\]\(([^)]+)\)")]
    private static partial Regex Pictures();

    [GeneratedRegex(@"^(#+(?= )|\||> |\d+\. | *- )|images/[\w-]+\.png", RegexOptions.Multiline)]
    private static partial Regex Parts();

    [GeneratedRegex(@"\*\*([^*]+)\*\*")]
    private static partial Regex Bold();
}
