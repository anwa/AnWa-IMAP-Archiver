using System.Globalization;
using System.Text;

using AnWaImapArchiver.Core.Services;

namespace AnWaImapArchiver.Core.Rules;

/// <summary>The code of a rule cannot be read. The message is a German text for the user.</summary>
public sealed class RuleCodeException(int line, string text) : Exception($"Zeile {line}: {text}")
{
    /// <summary>The line of the mistake, counted from 1.</summary>
    public int Line { get; } = line;
}

/// <summary>
/// Rules as text in the notation of Python with German names. The code is only read, never executed. It holds everything
/// that has a meaning for a rule; the places of the blocks in the graph are not part of it.
/// </summary>
public static class RuleCode
{
    public const string Extension = ".py";
    internal const int MaxDepth = 40;
    private const int Width = 100;

    /// <summary>Names of the texts of a mail.</summary>
    internal static readonly Dictionary<string, RuleProperty> Texts = new(StringComparer.Ordinal)
    {
        ["absender"] = RuleProperty.Sender,
        ["empfänger"] = RuleProperty.Recipient,
        ["betreff"] = RuleProperty.Subject,
        ["text"] = RuleProperty.Text,
    };

    internal static readonly Dictionary<string, RuleTest> TextTests = new(StringComparer.Ordinal)
    {
        ["enthält"] = RuleTest.Contains,
        ["ist"] = RuleTest.Is,
        ["beginnt_mit"] = RuleTest.StartsWith,
    };

    /// <summary>Names of the tests without a value.</summary>
    internal static readonly Dictionary<string, (RuleProperty Property, RuleTest Test)> States = new(StringComparer.Ordinal)
    {
        ["anhang"] = (RuleProperty.Attachment, RuleTest.Yes),
        ["ohne_anhang"] = (RuleProperty.Attachment, RuleTest.No),
        ["ungelesen"] = (RuleProperty.Unread, RuleTest.Yes),
        ["gelesen"] = (RuleProperty.Unread, RuleTest.No),
        ["markiert"] = (RuleProperty.Flagged, RuleTest.Yes),
        ["nicht_markiert"] = (RuleProperty.Flagged, RuleTest.No),
        ["kontakt"] = (RuleProperty.Contact, RuleTest.Yes),
        ["kein_kontakt"] = (RuleProperty.Contact, RuleTest.No),
        ["archiviert"] = (RuleProperty.Archived, RuleTest.Yes),
        ["nicht_archiviert"] = (RuleProperty.Archived, RuleTest.No),
    };

    internal static readonly Dictionary<string, RuleProperty> Numbers = new(StringComparer.Ordinal)
    {
        ["größe_mb"] = RuleProperty.Size,
        ["alter_tage"] = RuleProperty.Age,
    };

    /// <summary>The day of a mail with a period: <c>zwischen("2026-01-01", "2026-03-31")</c>, <c>ab(…)</c> or <c>bis(…)</c>.</summary>
    internal const string DateName = "datum";
    internal const string DateFormat = "yyyy-MM-dd";
    internal const string Between = "zwischen";
    internal const string Since = "ab";
    internal const string Until = "bis";

    internal static readonly Dictionary<string, RuleGroupMode> Groups = new(StringComparer.Ordinal)
    {
        ["alle"] = RuleGroupMode.All,
        ["eine"] = RuleGroupMode.Any,
        ["nicht"] = RuleGroupMode.None,
    };

    internal static readonly Dictionary<string, RuleActionKind> Actions = new(StringComparer.Ordinal)
    {
        ["verschieben"] = RuleActionKind.Move,
        ["kopieren"] = RuleActionKind.Copy,
        ["archivieren"] = RuleActionKind.Archive,
        ["papierkorb"] = RuleActionKind.Trash,
        ["markieren"] = RuleActionKind.Flag,
        ["als_gelesen_markieren"] = RuleActionKind.MarkRead,
        ["behalten"] = RuleActionKind.Keep,
        ["anzeigen"] = RuleActionKind.Show,
    };

    #region Writing

    public static string Write(IEnumerable<Rule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return string.Join("\n\n", rules.Select(Write));
    }

    public static string Write(Rule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var text = new StringBuilder();
        RuleScope scope = rule.Scope;
        string folders = scope.Folders switch { RuleFolders.Inbox => Quote("Posteingang"), RuleFolders.All => Quote("Alle"), _ => List(scope.ChosenFolders) };
        List<string> settings = [Quote(rule.Name), $"aktiv={Truth(rule.IsEnabled)}", $"ort={Quote(scope.Place == RulePlace.Archive ? "Archiv" : "Server")}", $"ordner={folders}"];
        if (scope is { Folders: RuleFolders.Chosen, WithSubfolders: true })
        {
            settings.Add("unterordner=True");
        }

        if (scope.Accounts.Count > 0)
        {
            settings.Add($"konten={List(scope.Accounts)}");
        }

        // A filter always works on the mails that are shown.
        text.Append(rule.IsFilter ? $"@filter({Quote(rule.Name)})" : Call("@regel", settings, 0)).Append('\n');
        text.Append("def ").Append(FunctionName(rule)).Append("(mail):\n");

        // A condition that is used several times gets a name, and so does one whose result goes nowhere.
        Dictionary<RuleCondition, string> names = [];
        foreach (RuleCondition condition in NamedConditions(rule))
        {
            string line = Condition(condition, names, 4, isInner: false);
            names[condition] = $"bedingung{names.Count + 1}";
            text.Append("    ").Append(names[condition]).Append(" = ").Append(line.Contains('\n', StringComparison.Ordinal) ? $"({line})" : line).Append('\n');
        }

        WriteSteps(rule.Steps, 4);
        foreach (RuleChain chain in rule.Loose.Where(c => c.Steps.Count > 0))
        {
            text.Append("    with nicht_verbunden():\n");
            WriteSteps(chain.Steps, 8);
        }

        return text.ToString();

        void WriteSteps(List<RuleStep> steps, int indent)
        {
            string margin = new(' ', indent);
            if (steps.Count == 0)
            {
                text.Append(margin).Append("pass\n");
            }

            foreach (RuleStep step in steps)
            {
                if (step is RuleAction action)
                {
                    text.Append(margin).Append(Action(action)).Append('\n');
                    continue;
                }

                var branch = (RuleBranch)step;
                string word = "if";
                while (true)
                {
                    text.Append(margin).Append(word).Append(' ').Append(Test(branch, names, indent)).Append(":\n");
                    WriteSteps(branch.Then, indent + 4);
                    if (branch.Else is not [RuleBranch next])
                    {
                        break;
                    }

                    (branch, word) = (next, "elif");
                }

                if (branch.Else.Count > 0)
                {
                    text.Append(margin).Append("else:\n");
                    WriteSteps(branch.Else, indent + 4);
                }
            }
        }
    }

    /// <summary>Named conditions in an order in which every one stands before those that use it.</summary>
    private static List<RuleCondition> NamedConditions(Rule rule)
    {
        var uses = new Dictionary<RuleCondition, int>();
        var order = new List<RuleCondition>();
        foreach (RuleBranch branch in RuleGraph.AllSteps(rule).OfType<RuleBranch>())
        {
            branch.Condition.Items.ForEach(Visit);
        }

        rule.LooseConditions.ForEach(Visit);
        return [.. order.Where(c => uses[c] > 1 || rule.LooseConditions.Contains(c))];

        void Visit(RuleCondition condition)
        {
            if (!uses.TryAdd(condition, 1))
            {
                uses[condition]++;
                return;
            }

            (condition as RuleGroup)?.Items.ForEach(Visit);
            order.Add(condition);
        }
    }

    private static string Test(RuleBranch branch, Dictionary<RuleCondition, string> names, int indent)
    {
        RuleCondition? condition = branch.Condition switch
        {
            { Mode: RuleGroupMode.All, Items: [] } => null,
            { Mode: RuleGroupMode.All, Items: [var only] } => only,
            var group => group,
        };
        if (condition is null)
        {
            return "...";
        }

        string text = Condition(condition, names, indent, isInner: false);
        return text.Contains('\n', StringComparison.Ordinal) ? $"({text})" : text;
    }

    /// <summary>
    /// A condition as an expression. One that is too long for a line starts with a line break and needs parentheses, in
    /// which Python ignores line breaks.
    /// </summary>
    private static string Condition(RuleCondition condition, Dictionary<RuleCondition, string> names, int indent, bool isInner)
    {
        if (names.TryGetValue(condition, out string? name))
        {
            return name;
        }

        if (condition is RuleCheck check)
        {
            return Check(check, indent);
        }

        var group = (RuleGroup)condition;
        if (group.Mode == RuleGroupMode.None && group.Items.Count > 0)
        {
            RuleCondition input = group.Items is [var only] ? only : new RuleGroup { Mode = RuleGroupMode.Any, Items = group.Items };
            return "not " + Condition(input, names, indent, isInner: true);
        }

        if (group.Items.Count < 2)
        {
            return $"{Groups.First(g => g.Value == group.Mode).Key}({(group.Items is [var single] ? Condition(single, names, indent, isInner: true) : string.Empty)})";
        }

        string word = group.Mode == RuleGroupMode.All ? "and" : "or";
        string line = string.Join($" {word} ", group.Items.Select(i => Condition(i, names, indent, isInner: true)));
        if (line.Contains('\n', StringComparison.Ordinal) || indent + line.Length > Width)
        {
            string margin = "\n" + new string(' ', indent + 4);
            line = margin + string.Join($"{margin}{word} ", group.Items.Select(i => Condition(i, names, indent + 4, isInner: true))) + "\n" + new string(' ', indent);
        }

        return isInner ? $"({line})" : line;
    }

    private static string Check(RuleCheck check, int indent)
    {
        if (States.FirstOrDefault(s => s.Value == (check.Property, check.Test)).Key is { } state)
        {
            return "mail." + state;
        }

        if (Numbers.FirstOrDefault(n => n.Value == check.Property).Key is { } number && check.HasNumber)
        {
            return check.Test == RuleTest.Between ? $"mail.{number}.{Between}({Number(check.Number)}, {Number(check.NumberTo)})"
                : $"mail.{number} {(check.Test == RuleTest.Greater ? '>' : '<')} {Number(check.Number)}";
        }

        if (check is { Property: RuleProperty.Date, Test: RuleTest.Between })
        {
            return $"mail.{DateName}." + (check switch
            {
                { From: not null, To: null } => $"{Since}({Day(check.From)})",
                { From: null, To: not null } => $"{Until}({Day(check.To)})",
                _ => $"{Between}({Day(check.From)}, {Day(check.To)})",
            });
        }

        string start = "mail." + (check.Property == RuleProperty.Header
            ? $"kopfzeile({Quote(check.Header ?? string.Empty)})"
            : Texts.FirstOrDefault(t => t.Value == check.Property).Key ?? check.Property.ToString().ToLowerInvariant());
        return check.HasValues ? Call($"{start}.{TextTests.First(t => t.Value == check.Test).Key}", [.. check.Values.Select(Quote)], indent)
            : check.Property == RuleProperty.Header && check.Test is RuleTest.Present or RuleTest.Missing ? $"{start}.{(check.Test == RuleTest.Present ? "vorhanden" : "fehlt")}"
            // Does not fit the property; the rule has a problem, and the code says which test it is.
            : $"{start}.{check.Test.ToString().ToLowerInvariant()}";
    }

    private static string Number(double? value) => value?.ToString("0.###############", CultureInfo.InvariantCulture) ?? "None";

    private static string Day(DateOnly? day) => day is { } known ? Quote(known.ToString(DateFormat, CultureInfo.InvariantCulture)) : "None";

    private static string Action(RuleAction action)
    {
        List<string> values = [];
        if (action.HasFolder && (action.Kind != RuleActionKind.Archive || !string.IsNullOrEmpty(action.Folder)))
        {
            values.Add(Quote(action.Folder ?? string.Empty));
        }

        if (action is { Kind: RuleActionKind.Move, Account: { } account })
        {
            values.Add($"konto={Quote(account)}");
        }

        return $"{Actions.First(a => a.Value == action.Kind).Key}({string.Join(", ", values)})";
    }

    private static string Call(string start, List<string> values, int indent)
    {
        string line = $"{start}({string.Join(", ", values)})";
        if (indent + line.Length <= Width || values.Count < 2)
        {
            return line;
        }

        // As many values in a line as fit.
        string margin = new(' ', indent + 4);
        var text = new StringBuilder(start).Append("(\n").Append(margin);
        int used = margin.Length;
        for (int i = 0; i < values.Count; i++)
        {
            string value = values[i] + (i < values.Count - 1 ? "," : string.Empty);
            if (i > 0 && used + 1 + value.Length > Width)
            {
                text.Append('\n').Append(margin);
                used = margin.Length;
            }
            else if (i > 0)
            {
                text.Append(' ');
                used++;
            }

            text.Append(value);
            used += value.Length;
        }

        return text.Append('\n').Append(' ', indent).Append(')').ToString();
    }

    private static string List(IEnumerable<string> values) => $"[{string.Join(", ", values.Select(Quote))}]";

    private static string Truth(bool value) => value ? "True" : "False";

    private static string Quote(string text)
    {
        var quoted = new StringBuilder("\"");
        foreach (char c in text)
        {
            quoted.Append(c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                _ when char.IsControl(c) || c is '\u2028' or '\u2029' => $"\\u{(int)c:x4}",
                _ => c.ToString(),
            });
        }

        return quoted.Append('"').ToString();
    }

    /// <summary>A name for the function. It has no meaning, the name of the rule stands above it.</summary>
    private static string FunctionName(Rule rule)
    {
        var text = new StringBuilder();
        foreach (char c in rule.Name.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c))
            {
                text.Append(c);
            }
            else if (text.Length > 0 && text[^1] != '_')
            {
                text.Append('_');
            }
        }

        string result = text.ToString().TrimEnd('_');
        return result.Length == 0 || char.IsDigit(result[0]) || RuleCodeReader.IsReserved(result) ? (rule.IsFilter ? "filter_" : "regel_") + result : result;
    }

    #endregion

    #region Reading

    /// <summary>Reads all rules of a text, or all filters; throws <see cref="RuleCodeException"/>.</summary>
    public static List<Rule> Read(string code, bool filters = false)
    {
        ArgumentNullException.ThrowIfNull(code);
        return new RuleCodeReader(code, filters).ReadRules();
    }

    /// <summary>
    /// Gives a rule the content of the code, which has to hold exactly one rule. Blocks that are still there keep their
    /// number, place and size. Returns false when the code has the same meaning as the rule; nothing is changed then.
    /// </summary>
    public static bool Apply(Rule rule, string code)
    {
        ArgumentNullException.ThrowIfNull(rule);
        List<Rule> read = Read(code, rule.IsFilter);
        if (read.Count != 1)
        {
            throw new RuleCodeException(1, (read.Count == 0, rule.IsFilter) switch
            {
                (true, false) => "Hier fehlt die Regel. Sie beginnt mit @regel(\"Name\").",
                (true, true) => "Hier fehlt der Filter. Er beginnt mit @filter(\"Name\").",
                (false, false) => "Hier darf nur eine Regel stehen. Mehrere Regeln lassen sich mit „Importieren…“ einlesen.",
                _ => "Hier darf nur ein Filter stehen. Mehrere Filter lassen sich mit „Importieren…“ einlesen.",
            });
        }

        Rule changed = read[0];
        RuleGraph.Normalize(rule);
        if (Write(rule) == Write(changed))
        {
            return false;
        }

        KeepPlaces(rule, changed);
        (rule.Name, rule.IsEnabled, rule.Scope, rule.Steps, rule.Loose, rule.LooseConditions) = (changed.Name, changed.IsEnabled, changed.Scope, changed.Steps, changed.Loose, changed.LooseConditions);
        return true;
    }

    private static void KeepPlaces(Rule before, Rule after)
    {
        List<RuleNode> old = [.. RuleGraph.AllNodes(before)];
        List<RuleNode> open = [.. RuleGraph.AllNodes(after)];

        // First the blocks with the same content, then those of the same kind, for example with another text.
        foreach (Func<RuleNode, string> key in new Func<RuleNode, string>[] { ContentOf, KindOf })
        {
            foreach (RuleNode node in open.ToArray())
            {
                string wanted = key(node);
                if (old.FirstOrDefault(n => key(n) == wanted) is { } match)
                {
                    (node.Id, node.X, node.Y, node.Width, node.Height) = (match.Id, match.X, match.Y, match.Width, match.Height);
                    old.Remove(match);
                    open.Remove(node);
                }
            }
        }

        static string ContentOf(RuleNode node) => KindOf(node) + node switch
        {
            RuleAction action => Action(action),
            RuleBranch branch => RuleText.Describe(branch.Condition),
            RuleCondition condition => RuleText.Describe(condition),
            _ => string.Empty,
        };

        static string KindOf(RuleNode node) => node switch
        {
            RuleAction action => $"{action.Kind}:",
            RuleBranch => "Branch:",
            RuleGroup group => $"{group.Mode}:",
            RuleCheck check => $"{check.Property}:",
            _ => string.Empty,
        };
    }

    #endregion
}
