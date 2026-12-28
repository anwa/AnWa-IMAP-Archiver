using System.Globalization;
using System.Text;

using AnWaImapArchiver.Core.Services;

namespace AnWaImapArchiver.Core.Rules;

/// <summary>Reads the notation of <see cref="RuleCode"/>: a small part of Python, only the names that a rule knows.</summary>
internal sealed class RuleCodeReader
{
    private const int MaxSteps = 1000;

    private static readonly HashSet<string> s_reserved = new(StringComparer.Ordinal)
    {
        "def", "if", "elif", "else", "and", "or", "not", "pass", "with", "True", "False", "None", "mail", "regel", "nicht_verbunden",
        "return", "for", "while", "in", "is", "import", "from", "as", "class", "lambda", "try", "except", "finally", "raise", "yield", "del", "global", "nonlocal", "assert", "break", "continue", "async", "await",
    };

    private readonly List<Token> _tokens;
    private readonly bool _filters;
    private int _next;
    private int _depth;
    private Dictionary<string, RuleCondition> _names = [];

    /// <param name="filters">True when the text holds filters instead of rules.</param>
    public RuleCodeReader(string code, bool filters) => (_tokens, _filters) = (Split(code), filters);

    private string What => _filters ? "Der Filter" : "Die Regel";

    private enum Kind
    {
        Name,
        Text,
        Number,
        Sign,
        NewLine,
        Indent,
        Dedent,
        End,
    }

    private readonly record struct Token(Kind Kind, string Text, int Line);

    private Token Current => _tokens[_next];

    public static bool IsReserved(string name) => s_reserved.Contains(name) || RuleCode.Groups.ContainsKey(name) || RuleCode.Actions.ContainsKey(name);

    public List<Rule> ReadRules()
    {
        var rules = new List<Rule>();
        while (Current.Kind != Kind.End)
        {
            int line = Current.Line;
            if (Current is not { Kind: Kind.Sign, Text: "@" })
            {
                throw Error(_filters ? "Ein Filter beginnt mit @filter(\"Name\")." : "Eine Regel beginnt mit @regel(\"Name\").");
            }

            Rule rule = ReadRule();
            if (!RuleStore.CanStore(rule))
            {
                throw new RuleCodeException(line, $"{What} ist zu tief verschachtelt.");
            }

            rules.Add(rule);
        }

        return rules;
    }

    private static RuleCodeException ErrorAt(Token token, string text) => new(token.Line, text);

    private RuleCodeException Error(string text) => ErrorAt(Current, text);

    #region Rule

    private Rule ReadRule()
    {
        _names = new Dictionary<string, RuleCondition>(StringComparer.Ordinal);
        Take("@");
        if (IsWord(_filters ? "regel" : "filter"))
        {
            throw Error(_filters ? "Das ist eine Regel und kein Filter. Ein Filter beginnt mit @filter(\"Name\")." : "Das ist ein Filter und keine Regel. Eine Regel beginnt mit @regel(\"Name\").");
        }

        TakeWord(_filters ? "filter" : "regel");
        Rule rule = ReadSettings();
        TakeNewLine();
        TakeWord("def");
        TakeName("Hier fehlt der Name der Funktion.");
        Take("(");
        TakeWord("mail");
        Take(")");
        Take(":");
        rule.Steps = ReadBlock(rule);

        var used = new HashSet<RuleCondition>();
        foreach (RuleCondition condition in RuleGraph.AllSteps(rule).OfType<RuleBranch>().SelectMany(b => b.Condition.Items))
        {
            Use(condition);
        }

        foreach (RuleGroup group in _names.Values.OfType<RuleGroup>())
        {
            group.Items.ForEach(Use);
        }

        // The result of a condition that is only named goes nowhere.
        rule.LooseConditions = [.. _names.Values.Distinct().Where(c => !used.Contains(c))];
        RuleGraph.Normalize(rule);
        return rule;

        void Use(RuleCondition condition)
        {
            if (used.Add(condition))
            {
                (condition as RuleGroup)?.Items.ForEach(Use);
            }
        }
    }

    private Rule ReadSettings()
    {
        var rule = new Rule { Name = string.Empty, Scope = new RuleScope { Place = _filters ? RulePlace.View : RulePlace.Server } };
        var known = new HashSet<string>(StringComparer.Ordinal);
        Take("(");
        if (Current.Kind != Kind.Text)
        {
            throw Error($"Hier fehlt der Name {(_filters ? "des Filters" : "der Regel")} in Anführungszeichen.");
        }

        rule.Name = Take().Text.Trim();
        while (Has(","))
        {
            if (Is(")"))
            {
                break;
            }

            if (_filters)
            {
                throw Error("Ein Filter hat nur einen Namen. Er gilt für die Mails, die in der Liste stehen.");
            }

            Token name = TakeName("Hier fehlt eine Angabe wie ordner=\"Posteingang\".");
            if (!known.Add(name.Text))
            {
                throw ErrorAt(name, $"„{name.Text}“ steht doppelt.");
            }

            Take("=");
            Token value = Current;
            switch (name.Text)
            {
                case "aktiv":
                    rule.IsEnabled = ReadTruth();
                    break;
                case "ort":
                    rule.Scope.Place = TakeText() switch
                    {
                        "Server" => RulePlace.Server,
                        "Archiv" => RulePlace.Archive,
                        _ => throw ErrorAt(value, "ort ist \"Server\" oder \"Archiv\"."),
                    };
                    break;
                case "ordner" when Is("["):
                    rule.Scope.Folders = RuleFolders.Chosen;
                    rule.Scope.ChosenFolders = ReadList();
                    break;
                case "ordner":
                    rule.Scope.Folders = TakeText() switch
                    {
                        "Posteingang" => RuleFolders.Inbox,
                        "Alle" => RuleFolders.All,
                        _ => throw ErrorAt(value, "ordner ist \"Posteingang\", \"Alle\" oder eine Liste wie [\"Rechnungen\"]."),
                    };
                    break;
                case "unterordner":
                    rule.Scope.WithSubfolders = ReadTruth();
                    break;
                case "konten":
                    rule.Scope.Accounts = ReadList();
                    break;
                default:
                    throw ErrorAt(name, $"„{name.Text}“ gibt es hier nicht. Möglich sind aktiv, ort, ordner, unterordner und konten.");
            }
        }

        Take(")");
        return rule;
    }

    private bool ReadTruth()
    {
        Token token = Take();
        return token switch
        {
            { Kind: Kind.Name, Text: "True" } => true,
            { Kind: Kind.Name, Text: "False" } => false,
            _ => throw ErrorAt(token, "Hier muss True oder False stehen."),
        };
    }

    private List<string> ReadList()
    {
        Take("[");
        List<string> values = ReadTexts("]");
        Take("]");
        return values;
    }

    private List<string> ReadTexts(string end)
    {
        var values = new List<string>();
        while (!Is(end))
        {
            values.Add(TakeText());
            if (!Has(","))
            {
                break;
            }
        }

        return values;
    }

    #endregion

    #region Steps

    /// <summary>The lines below a colon. <paramref name="rule"/> is only given for the outermost block.</summary>
    private List<RuleStep> ReadBlock(Rule? rule)
    {
        var steps = new List<RuleStep>();
        if (Current.Kind != Kind.NewLine)
        {
            // A single command behind the colon.
            ReadCommand(steps);
            return steps;
        }

        Token colon = Take();
        if (Current.Kind != Kind.Indent)
        {
            throw ErrorAt(colon, "Darunter fehlt eine eingerückte Zeile. Ohne Aktion schreibst du „pass“.");
        }

        if (++_depth > RuleCode.MaxDepth)
        {
            throw Error($"{What} ist zu tief verschachtelt.");
        }

        Take();
        while (Current.Kind != Kind.Dedent)
        {
            if (IsWord("if"))
            {
                Follow(steps, ReadIf(0), Current);
            }
            else if (IsWord("with"))
            {
                Token with = Take();
                TakeWord("nicht_verbunden");
                Take("(");
                Take(")");
                Take(":");
                List<RuleStep> loose = ReadBlock(null);
                if (rule is null)
                {
                    throw ErrorAt(with, "„with nicht_verbunden()“ steht nur ganz außen in der Regel.");
                }

                if (loose.Count > 0)
                {
                    rule.Loose.Add(new RuleChain { Steps = loose });
                }
            }
            else
            {
                ReadCommand(steps);
            }
        }

        Take();
        _depth--;
        return steps;
    }

    private RuleBranch ReadIf(int chained)
    {
        Take();
        if (_depth + chained > RuleCode.MaxDepth)
        {
            throw Error($"{What} ist zu tief verschachtelt.");
        }

        var branch = new RuleBranch();
        if (!Has("..."))
        {
            branch.Condition.Items.Add(ReadCondition());
        }

        if (Is("="))
        {
            throw Error("„=“ passt hier nicht. Texte vergleichst du mit .enthält(…), .ist(…) oder .beginnt_mit(…).");
        }

        Take(":");
        branch.Then = ReadBlock(null);
        if (IsWord("elif"))
        {
            branch.Else = [ReadIf(chained + 1)];
        }
        else if (IsWord("else"))
        {
            Take();
            Take(":");
            branch.Else = ReadBlock(null);
        }

        return branch;
    }

    /// <summary>A line with an action, a name for a condition, or "pass".</summary>
    private void ReadCommand(List<RuleStep> steps)
    {
        Token token = Current;
        if (token.Kind == Kind.Indent)
        {
            throw Error("Die Zeile ist zu weit eingerückt.");
        }

        if (token is { Kind: Kind.Name, Text: "elif" or "else" })
        {
            throw Error($"Zu „{token.Text}“ fehlt das „if“ mit derselben Einrückung.");
        }

        TakeName($"Hier wird eine Aktion wie {(_filters ? "anzeigen()" : "verschieben(\"Ordner\")")} erwartet.");
        if (token.Text == "pass")
        {
            TakeNewLine();
        }
        else if (Is("="))
        {
            if (IsReserved(token.Text))
            {
                throw ErrorAt(token, $"„{token.Text}“ hat schon eine Bedeutung und kann kein Name sein.");
            }

            Take();
            RuleCondition condition = ReadCondition();
            if (!_names.TryAdd(token.Text, condition))
            {
                throw ErrorAt(token, $"Der Name „{token.Text}“ ist schon vergeben.");
            }

            TakeNewLine();
        }
        else if (RuleCode.Actions.TryGetValue(token.Text, out RuleActionKind kind) && kind == RuleActionKind.Show == _filters)
        {
            RuleAction action = ReadAction(token, kind);
            TakeNewLine();
            Follow(steps, action, token);
        }
        else
        {
            throw ErrorAt(token, $"„{token.Text}“ ist keine Aktion {(_filters ? "eines Filters. Möglich ist nur anzeigen()." : $"einer Regel. Möglich sind {string.Join(", ", RuleCode.Actions.Where(a => a.Value != RuleActionKind.Show).Select(a => a.Key))}.")}");
        }
    }

    private RuleAction ReadAction(Token name, RuleActionKind kind)
    {
        var action = new RuleAction { Kind = kind };
        Take("(");
        if (action.HasFolder && Current.Kind == Kind.Text)
        {
            string folder = Take().Text;
            action.Folder = folder.Length == 0 ? null : folder;
            if (kind == RuleActionKind.Move && Has(",") && !Is(")"))
            {
                TakeWord("konto");
                Take("=");
                action.Account = TakeText();
            }
        }
        else if (kind is RuleActionKind.Move or RuleActionKind.Copy)
        {
            throw Error($"„{name.Text}“ braucht einen Ordner, zum Beispiel {name.Text}(\"Rechnungen\").");
        }

        Take(")");
        return action;
    }

    /// <summary>
    /// Adds a step. What stands below an "if" follows on each of its ways that is still open, as in Python; the graph has
    /// no blocks with two inputs, so every way gets its own copy.
    /// </summary>
    private void Follow(List<RuleStep> steps, RuleStep step, Token place)
    {
        if (steps is not [.., RuleBranch])
        {
            steps.Add(step);
            return;
        }

        List<List<RuleStep>> ends = [.. EndsOf(steps)];
        if (ends.Count == 0)
        {
            throw ErrorAt(place, "Dieser Schritt wird nie erreicht: Davor ist über jede Mail schon entschieden.");
        }

        if (ends.Count * RuleGraph.StepsOf([step]).Count() > MaxSteps)
        {
            throw ErrorAt(place, $"{What} wird zu groß, weil der Schritt für jeden Weg eigens gebraucht wird.");
        }

        for (int i = 0; i < ends.Count; i++)
        {
            ends[i].Add(i == 0 ? step : Copy(step));
        }
    }

    private static IEnumerable<List<RuleStep>> EndsOf(List<RuleStep> steps) =>
        steps.Any(s => s is RuleAction { IsPlacement: true }) ? []
        : steps is [.., RuleBranch branch] ? EndsOf(branch.Then).Concat(EndsOf(branch.Else))
        : [steps];

    /// <summary>A new step with the same conditions.</summary>
    private static RuleStep Copy(RuleStep step) => step switch
    {
        RuleAction action => new RuleAction { Kind = action.Kind, Folder = action.Folder, Account = action.Account },
        RuleBranch branch => new RuleBranch { Condition = new RuleGroup { Items = [.. branch.Condition.Items] }, Then = [.. branch.Then.Select(Copy)], Else = [.. branch.Else.Select(Copy)] },
        _ => throw new InvalidOperationException(),
    };

    #endregion

    #region Conditions

    private RuleCondition ReadCondition()
    {
        if (++_depth > RuleCode.MaxDepth)
        {
            throw Error("Die Bedingung ist zu tief verschachtelt.");
        }

        RuleCondition condition = ReadChain("or", RuleGroupMode.Any, () => ReadChain("and", RuleGroupMode.All, ReadNot));
        _depth--;
        return condition;
    }

    private RuleCondition ReadChain(string word, RuleGroupMode mode, Func<RuleCondition> read)
    {
        RuleCondition first = read();
        if (!IsWord(word))
        {
            return first;
        }

        var group = new RuleGroup { Mode = mode, Items = [first] };
        while (IsWord(word))
        {
            Take();
            AddInput(group, read());
        }

        // The same condition twice is one.
        return group.Items.Count == 1 ? first : group;
    }

    private RuleCondition ReadNot()
    {
        if (!IsWord("not"))
        {
            return ReadPart();
        }

        Take();
        if (++_depth > RuleCode.MaxDepth)
        {
            throw Error("Die Bedingung ist zu tief verschachtelt.");
        }

        var group = new RuleGroup { Mode = RuleGroupMode.None, Items = [ReadNot()] };
        _depth--;
        return group;
    }

    private RuleCondition ReadPart()
    {
        if (Has("("))
        {
            RuleCondition inner = ReadCondition();
            Take(")");
            return inner;
        }

        Token name = TakeName("Hier fehlt eine Bedingung wie mail.betreff.enthält(\"Rechnung\").");
        if (RuleCode.Groups.TryGetValue(name.Text, out RuleGroupMode mode) && Is("("))
        {
            var group = new RuleGroup { Mode = mode };
            Take("(");
            while (!Is(")"))
            {
                AddInput(group, ReadCondition());
                if (!Has(","))
                {
                    break;
                }
            }

            Take(")");
            return group;
        }

        if (name.Text != "mail")
        {
            return _names.TryGetValue(name.Text, out RuleCondition? known) ? known
                : throw ErrorAt(name, $"„{name.Text}“ ist nicht bekannt. Eigenschaften einer Mail beginnen mit „mail.“, zum Beispiel mail.betreff.");
        }

        Take(".");
        return ReadCheck();
    }

    private static void AddInput(RuleGroup group, RuleCondition condition)
    {
        if (!group.Items.Contains(condition))
        {
            group.Items.Add(condition);
        }
    }

    private RuleCheck ReadCheck()
    {
        Token name = TakeName("Hier fehlt eine Eigenschaft der Mail.");
        if (RuleCode.States.TryGetValue(name.Text, out (RuleProperty Property, RuleTest Test) state))
        {
            return new RuleCheck { Property = state.Property, Test = state.Test };
        }

        if (RuleCode.Numbers.TryGetValue(name.Text, out RuleProperty number))
        {
            if (Has("."))
            {
                TakeCompare(RuleCode.Between);
                Take("(");
                double? from = ReadNumber();
                Take(",");
                double? to = ReadNumber();
                Take(")");
                return new RuleCheck { Property = number, Test = RuleTest.Between, Number = from, NumberTo = to };
            }

            RuleTest test = Has(">") ? RuleTest.Greater : Has("<") ? RuleTest.Less : throw Error($"Nach „{name.Text}“ folgt > oder < und eine Zahl, oder .zwischen(…, …).");
            return new RuleCheck { Property = number, Test = test, Number = ReadNumber() };
        }

        if (name.Text == RuleCode.DateName)
        {
            Take(".");
            string kind = TakeCompare(RuleCode.Between, RuleCode.Since, RuleCode.Until);
            var period = new RuleCheck { Property = RuleProperty.Date, Test = RuleTest.Between };
            Take("(");
            if (kind != RuleCode.Until)
            {
                period.From = ReadDay();
            }

            if (kind == RuleCode.Between)
            {
                Take(",");
            }

            if (kind != RuleCode.Since)
            {
                period.To = ReadDay();
            }

            Take(")");
            return period;
        }

        var check = new RuleCheck();
        if (name.Text == "kopfzeile")
        {
            Take("(");
            check.Property = RuleProperty.Header;
            check.Header = TakeText();
            check.Header = check.Header.Length == 0 ? null : check.Header;
            Take(")");
        }
        else if (RuleCode.Texts.TryGetValue(name.Text, out RuleProperty property))
        {
            check.Property = property;
        }
        else
        {
            throw ErrorAt(name, $"„mail.{name.Text}“ gibt es nicht. Möglich sind {string.Join(", ", RuleCode.Texts.Keys.Append("kopfzeile(…)").Concat(RuleCode.States.Keys).Concat(RuleCode.Numbers.Keys).Append(RuleCode.DateName))}.");
        }

        string tests = check.Property == RuleProperty.Header ? "vorhanden, fehlt oder enthält(…)" : "enthält(…), ist(…) oder beginnt_mit(…)";
        if (!Has("."))
        {
            throw Error($"Danach fehlt der Vergleich: {tests}.");
        }

        Token compare = TakeName($"Hier fehlt der Vergleich: {tests}.");
        if (check.Property == RuleProperty.Header && compare.Text is "vorhanden" or "fehlt")
        {
            check.Test = compare.Text == "fehlt" ? RuleTest.Missing : RuleTest.Present;
            return check;
        }

        if (!RuleCode.TextTests.TryGetValue(compare.Text, out RuleTest compared) || !RuleCheck.TestsFor(check.Property).Contains(compared))
        {
            throw ErrorAt(compare, $"„{compare.Text}“ passt hier nicht. Möglich ist {tests}.");
        }

        check.Test = compared;
        Take("(");
        check.Values = ReadTexts(")");
        Take(")");
        return check;
    }

    private string TakeCompare(params string[] allowed)
    {
        string tests = string.Join(" oder ", allowed.Select(a => $"{a}(…)"));
        Token compare = TakeName($"Hier fehlt der Vergleich: {tests}.");
        return allowed.Contains(compare.Text) ? compare.Text : throw ErrorAt(compare, $"„{compare.Text}“ passt hier nicht. Möglich ist {tests}.");
    }

    /// <summary>A number, or null for "None".</summary>
    private double? ReadNumber()
    {
        bool isNegative = Has("-");
        Token value = Take();
        return value is { Kind: Kind.Name, Text: "None" } ? null
            : value.Kind == Kind.Number && double.TryParse(value.Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double amount) && double.IsFinite(amount) ? isNegative ? -amount : amount
            : throw ErrorAt(value, "Hier fehlt eine Zahl. Kommastellen stehen nach einem Punkt, zum Beispiel 2.5.");
    }

    /// <summary>A day as "2026-01-31" or "31.01.2026", or null for "None".</summary>
    private DateOnly? ReadDay()
    {
        if (IsWord("None"))
        {
            Take();
            return null;
        }

        Token token = Current;
        return DateOnly.TryParseExact(TakeText(), [RuleCode.DateFormat, "d.M.yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly day) ? day
            : throw ErrorAt(token, "Hier fehlt ein Datum, zum Beispiel \"2026-01-31\".");
    }

    #endregion

    #region Tokens

    private Token Take() => Current.Kind == Kind.End ? Current : _tokens[_next++];

    private bool Is(string sign) => Current.Kind == Kind.Sign && Current.Text == sign;

    private bool IsWord(string word) => Current.Kind == Kind.Name && Current.Text == word;

    private bool Has(string sign)
    {
        bool has = Is(sign);
        _next += has ? 1 : 0;
        return has;
    }

    private void Take(string sign)
    {
        if (!Has(sign))
        {
            throw Error($"Hier fehlt „{sign}“{Found()}.");
        }
    }

    private void TakeWord(string word)
    {
        if (!IsWord(word))
        {
            throw Error($"Hier fehlt „{word}“{Found()}.");
        }

        Take();
    }

    private Token TakeName(string problem) => Current.Kind == Kind.Name ? Take() : throw Error(problem);

    private string TakeText() => Current.Kind == Kind.Text ? Take().Text : throw Error($"Hier fehlt ein Text in Anführungszeichen{Found()}.");

    private void TakeNewLine()
    {
        if (Current.Kind != Kind.NewLine)
        {
            throw Error($"Hier muss die Zeile enden{Found()}.");
        }

        Take();
    }

    private string Found() => Current.Kind is Kind.Name or Kind.Number or Kind.Sign ? $", gefunden wurde „{Current.Text}“" : string.Empty;

    private static List<Token> Split(string code)
    {
        var tokens = new List<Token>();
        var indents = new Stack<int>([0]);
        var open = new Stack<Token>();
        string[] lines = code.TrimStart('\uFEFF').ReplaceLineEndings("\n").Split('\n');
        for (int number = 1; number <= lines.Length; number++)
        {
            string line = lines[number - 1];
            int at = 0, indent = 0;
            for (; at < line.Length && char.IsWhiteSpace(line[at]); at++)
            {
                indent += line[at] == '\t' ? 4 : 1;
            }

            if (at == line.Length || line[at] == '#')
            {
                continue;
            }

            if (open.Count == 0)
            {
                if (indent > indents.Peek())
                {
                    indents.Push(indent);
                    tokens.Add(new Token(Kind.Indent, string.Empty, number));
                }

                while (indent < indents.Peek())
                {
                    indents.Pop();
                    tokens.Add(new Token(Kind.Dedent, string.Empty, number));
                }

                if (indent != indents.Peek())
                {
                    throw new RuleCodeException(number, "Die Einrückung passt zu keiner Zeile darüber.");
                }
            }

            while (at < line.Length && line[at] != '#')
            {
                char c = line[at];
                int start = at;
                if (char.IsWhiteSpace(c))
                {
                    at++;
                }
                else if (char.IsLetter(c) || c == '_')
                {
                    while (at < line.Length && (char.IsLetterOrDigit(line[at]) || line[at] == '_'))
                    {
                        at++;
                    }

                    // An umlaut can also be written as a letter with a mark.
                    tokens.Add(new Token(Kind.Name, line[start..at].Normalize(), number));
                }
                else if (char.IsAsciiDigit(c))
                {
                    while (at < line.Length && (char.IsAsciiDigit(line[at]) || line[at] == '.'))
                    {
                        at++;
                    }

                    tokens.Add(new Token(Kind.Number, line[start..at], number));
                }
                else if (c is '"' or '\'')
                {
                    tokens.Add(new Token(Kind.Text, ReadString(line, ref at, number), number));
                }
                else if (line.AsSpan(at).StartsWith("..."))
                {
                    at += 3;
                    tokens.Add(new Token(Kind.Sign, "...", number));
                }
                else if ("()[]:,.=<>@-".Contains(c, StringComparison.Ordinal))
                {
                    at++;
                    var token = new Token(Kind.Sign, c.ToString(), number);
                    tokens.Add(token);
                    if (c is '(' or '[')
                    {
                        open.Push(token);
                    }
                    else if (c is ')' or ']' && (!open.TryPop(out Token start2) || start2.Text != (c == ')' ? "(" : "[")))
                    {
                        throw new RuleCodeException(number, $"Zu „{c}“ fehlt die öffnende Klammer.");
                    }
                }
                else
                {
                    throw new RuleCodeException(number, $"Das Zeichen „{c}“ passt hier nicht." + (c is '„' or '“' or '”' ? " Texte stehen in geraden Anführungszeichen: \"…\"." : string.Empty));
                }
            }

            if (open.Count == 0)
            {
                tokens.Add(new Token(Kind.NewLine, string.Empty, number));
            }
        }

        if (open.TryPeek(out Token unclosed))
        {
            throw ErrorAt(unclosed, $"Zu „{unclosed.Text}“ fehlt die schließende Klammer.");
        }

        for (; indents.Peek() > 0; indents.Pop())
        {
            tokens.Add(new Token(Kind.Dedent, string.Empty, lines.Length));
        }

        tokens.Add(new Token(Kind.End, string.Empty, lines.Length));
        return tokens;
    }

    private static string ReadString(string line, ref int at, int number)
    {
        char quote = line[at++];
        var text = new StringBuilder();
        while (at < line.Length && line[at] != quote)
        {
            char c = line[at++];
            if (c != '\\')
            {
                text.Append(c);
                continue;
            }

            char escaped = at < line.Length ? line[at++] : ' ';
            if (escaped == 'u' && at + 4 <= line.Length && ushort.TryParse(line.AsSpan(at, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort value))
            {
                text.Append((char)value);
                at += 4;
                continue;
            }

            text.Append(escaped switch
            {
                '\\' or '"' or '\'' => escaped,
                'n' => '\n',
                'r' => '\r',
                't' => '\t',
                _ => throw new RuleCodeException(number, "Ein „\\“ im Text schreibst du doppelt: „\\\\“."),
            });
        }

        if (at >= line.Length)
        {
            throw new RuleCodeException(number, "Dem Text fehlt das schließende Anführungszeichen.");
        }

        at++;
        return text.ToString();
    }

    #endregion
}
