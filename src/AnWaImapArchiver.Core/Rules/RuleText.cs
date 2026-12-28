using System.Globalization;
using System.Text;

namespace AnWaImapArchiver.Core.Rules;

/// <summary>German names and descriptions of rules, and the texts of a condition as one line.</summary>
public static class RuleText
{
    private static readonly CultureInfo s_german = CultureInfo.GetCultureInfo("de-DE");

    public static string Name(RuleProperty property) => property switch
    {
        RuleProperty.Sender => "Absender",
        RuleProperty.Recipient => "Empfänger",
        RuleProperty.Subject => "Betreff",
        RuleProperty.Text => "Text",
        RuleProperty.Header => "Kopfzeile",
        RuleProperty.Attachment => "Anhang",
        RuleProperty.Unread => "Ungelesen",
        RuleProperty.Flagged => "Markiert",
        RuleProperty.Contact => "Absender ist ein Kontakt",
        RuleProperty.Size => "Größe (MB)",
        RuleProperty.Date => "Datum (Zeitraum)",
        RuleProperty.Archived => "Archiviert",
        _ => "Alter (Tage)",
    };

    public static string Name(RuleTest test) => test switch
    {
        RuleTest.Contains => "enthält eins von",
        RuleTest.Is => "ist genau",
        RuleTest.StartsWith => "beginnt mit",
        RuleTest.Yes => "ja",
        RuleTest.No => "nein",
        RuleTest.Present => "vorhanden",
        RuleTest.Missing => "fehlt",
        RuleTest.Greater => "größer als",
        RuleTest.Between => "zwischen",
        _ => "kleiner als",
    };

    public static string Name(RuleGroupMode mode) => mode switch
    {
        RuleGroupMode.All => "Alle davon (UND)",
        RuleGroupMode.Any => "Mindestens eine davon (ODER)",
        _ => "Keine davon (NICHT)",
    };

    /// <summary>The word between two conditions of a group. "None" means: not (this or that).</summary>
    public static string WordOf(RuleGroupMode mode) => mode == RuleGroupMode.All ? "UND" : "ODER";

    /// <summary>The name of a group as a block of the graph.</summary>
    public static string BlockName(RuleGroupMode mode) => mode == RuleGroupMode.None ? "NICHT" : WordOf(mode);

    public static string Name(RuleActionKind kind) => kind switch
    {
        RuleActionKind.Move => "Verschieben",
        RuleActionKind.Copy => "Kopieren",
        RuleActionKind.Archive => "Archivieren",
        RuleActionKind.Trash => "In den Papierkorb",
        RuleActionKind.Flag => "Markieren",
        RuleActionKind.MarkRead => "Als gelesen markieren",
        RuleActionKind.Show => "Anzeigen",
        _ => "Im Ordner lassen",
    };

    /// <summary><paramref name="accountName"/> gives the name for the identity of another mailbox.</summary>
    public static string Describe(RuleAction action, Func<string, string> accountName)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(accountName);
        string folder = string.IsNullOrWhiteSpace(action.Folder) ? string.Empty : $"„{action.Folder}“";
        return Name(action.Kind) + (action.HasFolder && folder.Length > 0 ? (action.Kind == RuleActionKind.Archive ? " in " : " nach ") + folder : string.Empty)
            + (action.Kind == RuleActionKind.Move && action.Account is { } account ? $" in „{accountName(account)}“" : string.Empty);
    }

    public static string Describe(RuleCondition condition) => condition switch
    {
        RuleGroup { Items.Count: 0 } => "noch keine Bedingung",
        RuleGroup group => (group.Mode == RuleGroupMode.None ? "nicht (" : string.Empty)
            + string.Join(group.Mode == RuleGroupMode.All ? " und " : " oder ", group.Items.Select(i => group.Items.Count > 1 && i is RuleGroup { Mode: not RuleGroupMode.None, Items.Count: > 1 } ? $"({Describe(i)})" : Describe(i)))
            + (group.Mode == RuleGroupMode.None ? ")" : string.Empty),
        RuleCheck check => Describe(check),
        _ => string.Empty,
    };

    private static string Describe(RuleCheck check)
    {
        string number = check.Number?.ToString("0.######", s_german) ?? "?";
        string relation = check.Test == RuleTest.Greater ? "über" : "unter";
        string values = Join(check.Values);
        string range = $"{number} bis {check.NumberTo?.ToString("0.######", s_german) ?? "?"}";
        return check.Property switch
        {
            RuleProperty.Size when check.Test == RuleTest.Between => $"Größe {range} MB",
            RuleProperty.Age when check.Test == RuleTest.Between => $"{range} Tage alt",
            RuleProperty.Date => "Datum " + (check switch
            {
                { From: { } from, To: { } to } => from == to ? Day(from) : $"{Day(from)} bis {Day(to)}",
                { From: { } from } => $"ab {Day(from)}",
                { To: { } to } => $"bis {Day(to)}",
                _ => "?",
            }),
            RuleProperty.Archived => check.Test == RuleTest.Yes ? "archiviert" : "nicht archiviert",
            RuleProperty.Size => $"Größe {relation} {number} MB",
            RuleProperty.Age => check.Test == RuleTest.Greater ? $"älter als {number} Tage" : $"jünger als {number} Tage",
            RuleProperty.Attachment => check.Test == RuleTest.Yes ? "mit Anhang" : "ohne Anhang",
            RuleProperty.Unread => check.Test == RuleTest.Yes ? "ungelesen" : "gelesen",
            RuleProperty.Flagged => check.Test == RuleTest.Yes ? "markiert" : "nicht markiert",
            RuleProperty.Contact => check.Test == RuleTest.Yes ? "Absender ist ein Kontakt" : "Absender ist kein Kontakt",
            RuleProperty.Header => $"Kopfzeile {check.Header ?? "?"} " + (check.HasValues ? $"enthält {values}" : Name(check.Test)),
            _ => $"{Name(check.Property)} {(check.Test == RuleTest.Contains ? "enthält" : Name(check.Test))} {(values.Length == 0 ? "?" : values)}",
        };
    }

    private static string Day(DateOnly day) => day.ToString("dd.MM.yyyy", s_german);

    /// <summary>Texts separated by commas; a text with a comma is put in quotation marks.</summary>
    public static string Join(IEnumerable<string> values) => string.Join(", ", values.Select(v => v.Contains(',', StringComparison.Ordinal) || v.StartsWith('"') ? $"\"{v}\"" : v));

    public static List<string> Split(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var values = new List<string>();
        var current = new StringBuilder();
        bool quoted = false;
        foreach (char c in text)
        {
            if (c == '"' && (quoted || string.IsNullOrWhiteSpace(current.ToString())))
            {
                quoted = !quoted;
            }
            else if (c == ',' && !quoted)
            {
                Add();
            }
            else
            {
                current.Append(c);
            }
        }

        Add();
        return values;

        void Add()
        {
            string value = current.ToString().Trim();
            current.Clear();
            if (value.Length > 0 && !values.Contains(value, StringComparer.OrdinalIgnoreCase))
            {
                values.Add(value);
            }
        }
    }
}
