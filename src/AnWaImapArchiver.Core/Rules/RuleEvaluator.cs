using System.Text;

using MimeKit;

namespace AnWaImapArchiver.Core.Rules;

/// <summary>What is known about a mail. Null means unknown, which is neither true nor false for a rule.</summary>
public sealed record MailFacts
{
    public string Subject { get; init; } = string.Empty;

    public string Sender { get; init; } = string.Empty;

    public string Recipients { get; init; } = string.Empty;

    public long Size { get; init; }

    public DateTimeOffset? Date { get; init; }

    public bool? HasAttachments { get; init; }

    public bool? IsUnread { get; init; }

    public bool? IsFlagged { get; init; }

    public bool? IsContact { get; init; }

    public bool? IsArchived { get; init; }

    public string? Text { get; init; }

    /// <summary>The headers that were loaded; the value is null when the mail does not have the header.</summary>
    public IReadOnlyDictionary<string, string?> Headers { get; init; } = new Dictionary<string, string?>();
}

/// <summary>A step that a mail came to, with the result of a branch.</summary>
public sealed record RuleVisit(string StepId, bool? Result);

/// <summary>The way of a mail through one rule. When a condition is unknown, the way ends there and <c>IsUnclear</c> is set.</summary>
public sealed record RuleWalk(Rule Rule, IReadOnlyList<RuleAction> Actions, IReadOnlyList<RuleVisit> Visits, bool IsUnclear)
{
    /// <summary>The results of the conditions that were tested, by their IDs.</summary>
    public IReadOnlyDictionary<string, bool?> Results { get; init; } = new Dictionary<string, bool?>();

    public RuleAction? Placement => Actions.Count > 0 && Actions[^1].IsPlacement ? Actions[^1] : null;
}

/// <summary>
/// Result of all rules for a mail. <c>Rule</c> is the one that gives the mail its place, or the last one that acted;
/// <c>Others</c> are later rules that would have given it a place, too. An unclear mail is not touched.
/// </summary>
public sealed record RuleDecision(Rule? Rule, IReadOnlyList<RuleAction> Actions, IReadOnlyList<Rule> Others, bool IsUnclear)
{
    /// <summary>The results of the conditions on the way through <see cref="Rule"/>, by their IDs.</summary>
    public IReadOnlyDictionary<string, bool?> Results { get; init; } = new Dictionary<string, bool?>();

    /// <summary>The way of the mail through <c>Rule</c>.</summary>
    public IReadOnlyList<RuleVisit> Visits { get; init; } = [];
}

/// <summary>Applies rules to what is known about a mail. It has no access to servers or files.</summary>
public static class RuleEvaluator
{
    private const double Megabyte = 1024 * 1024;

    /// <summary>Applies the rules from top to bottom; the first one that gives the mail a place ends the evaluation.</summary>
    public static RuleDecision Decide(IEnumerable<Rule> rules, MailFacts mail, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var actions = new List<RuleAction>();
        var others = new List<Rule>();
        Rule? acting = null;
        IReadOnlyList<RuleVisit> visits = [];
        IReadOnlyDictionary<string, bool?> results = new Dictionary<string, bool?>();
        bool placed = false;
        foreach (Rule rule in rules)
        {
            RuleWalk walk = Walk(rule, mail, now);
            if (placed)
            {
                if (walk is { IsUnclear: false, Placement: not null })
                {
                    others.Add(rule);
                }

                continue;
            }

            if (walk.IsUnclear)
            {
                // A later rule must not take a mail that may belong to this one.
                return new RuleDecision(rule, [], [], true) { Visits = walk.Visits, Results = walk.Results };
            }

            if (walk.Actions.Count > 0)
            {
                acting = rule;
                (visits, results) = (walk.Visits, walk.Results);
                actions.AddRange(walk.Actions);
                placed = walk.Placement is not null;
            }
        }

        return new RuleDecision(acting, actions, others, false) { Visits = visits, Results = results };
    }

    public static RuleWalk Walk(Rule rule, MailFacts mail, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(mail);
        return Walk(rule, c => Test(c, mail, now));
    }

    /// <summary>
    /// Tries a rule with made-up results of its tests. The results also hold the conditions that are not on the way.
    /// </summary>
    public static RuleWalk Try(Rule rule, Func<RuleCheck, bool?> test)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(test);
        var results = new Dictionary<string, bool?>();
        foreach (RuleCondition condition in RuleGraph.AllConditions(rule))
        {
            Test(condition, test, results);
        }

        return Walk(rule, test) with { Results = results };
    }

    private static RuleWalk Walk(Rule rule, Func<RuleCheck, bool?> test)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var actions = new List<RuleAction>();
        var visits = new List<RuleVisit>();
        var results = new Dictionary<string, bool?>();
        List<RuleStep>? steps = rule.Steps;
        while (steps is not null)
        {
            List<RuleStep>? next = null;
            foreach (RuleStep step in steps)
            {
                if (step is RuleAction action)
                {
                    visits.Add(new RuleVisit(step.Id, null));
                    actions.Add(action);
                    if (action.IsPlacement)
                    {
                        break;
                    }
                }
                else if (step is RuleBranch branch)
                {
                    bool? result = Test(branch.Condition, test, results);
                    visits.Add(new RuleVisit(step.Id, result));
                    if (result is null)
                    {
                        return new RuleWalk(rule, [], visits, true) { Results = results };
                    }

                    next = result.Value ? branch.Then : branch.Else;
                    break;
                }
            }

            steps = next;
        }

        return new RuleWalk(rule, actions, visits, false) { Results = results };
    }

    /// <summary>True, false, or null when something unknown decides.</summary>
    public static bool? Test(RuleCondition condition, MailFacts mail, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(mail);
        return Test(condition, c => Test(c, mail, now), []);
    }

    private static bool? Test(RuleCondition condition, Func<RuleCheck, bool?> test, Dictionary<string, bool?> results)
    {
        ArgumentNullException.ThrowIfNull(condition);
        bool? result = TestOne(condition, test, results);
        results[condition.Id] = result;
        return result;
    }

    private static bool? TestOne(RuleCondition condition, Func<RuleCheck, bool?> test, Dictionary<string, bool?> results)
    {
        switch (condition)
        {
            case RuleGroup { Items.Count: 0 }:
                // An unfinished condition never applies, also not as "none of these".
                return null;
            case RuleGroup { Mode: RuleGroupMode.All } all:
                bool?[] each = [.. all.Items.Select(i => Test(i, test, results))];
                return each.Contains(false) ? false : each.Contains(null) ? null : true;
            case RuleGroup group:
                bool?[] some = [.. group.Items.Select(i => Test(i, test, results))];
                bool? any = some.Contains(true) ? true : some.Contains(null) ? null : false;
                return group.Mode == RuleGroupMode.None ? !any : any;
            case RuleCheck check:
                return test(check);
            default:
                return null;
        }
    }

    private static bool? Test(RuleCheck check, MailFacts mail, DateTimeOffset now) => check.Property switch
    {
        RuleProperty.Sender => TestAddresses(check, mail.Sender),
        RuleProperty.Recipient => TestAddresses(check, mail.Recipients),
        RuleProperty.Subject => TestTexts(check, [mail.Subject]),
        RuleProperty.Text => mail.Text is null ? null : TestTexts(check, [mail.Text]),
        RuleProperty.Header => TestHeader(check, mail),
        RuleProperty.Attachment => TestState(check, mail.HasAttachments),
        RuleProperty.Unread => TestState(check, mail.IsUnread),
        RuleProperty.Flagged => TestState(check, mail.IsFlagged),
        RuleProperty.Contact => TestState(check, mail.IsContact),
        RuleProperty.Archived => TestState(check, mail.IsArchived),
        RuleProperty.Date => TestPeriod(check, mail.Date),
        RuleProperty.Size => TestNumber(check, mail.Size / Megabyte),
        RuleProperty.Age => TestNumber(check, mail.Date is { } date ? (now - date).TotalDays : null),
        _ => null,
    };

    private static bool? TestState(RuleCheck check, bool? state) => check.Test switch
    {
        RuleTest.Yes => state,
        RuleTest.No => !state,
        _ => null,
    };

    private static bool? TestNumber(RuleCheck check, double? value) => value is null || check.Number is null ? null : check.Test switch
    {
        RuleTest.Greater => value > check.Number,
        RuleTest.Less => value < check.Number,
        RuleTest.Between => check.NumberTo is null ? null : value >= check.Number && value <= check.NumberTo,
        _ => null,
    };

    /// <summary>Compares days in the time zone of the computer, like the dates that the lists show.</summary>
    private static bool? TestPeriod(RuleCheck check, DateTimeOffset? date)
    {
        if (date is not { } known || check.Test != RuleTest.Between || (check.From is null && check.To is null))
        {
            return null;
        }

        var day = DateOnly.FromDateTime(known.LocalDateTime);
        return (check.From is null || day >= check.From) && (check.To is null || day <= check.To);
    }

    private static bool? TestHeader(RuleCheck check, MailFacts mail) =>
        check.Header is null || !mail.Headers.TryGetValue(check.Header, out string? value) ? null : check.Test switch
        {
            RuleTest.Present => value is not null,
            RuleTest.Missing => value is null,
            RuleTest.Contains => value is null ? false : TestTexts(check, [value]),
            _ => null,
        };

    /// <summary>"Contains" looks at name and address together, the other tests at each of them.</summary>
    private static bool? TestAddresses(RuleCheck check, string addresses)
    {
        if (check.Test == RuleTest.Contains)
        {
            return TestTexts(check, [addresses]);
        }

        IEnumerable<string> parts = InternetAddressList.TryParse(addresses, out InternetAddressList? list) && list.Mailboxes.Any()
            ? list.Mailboxes.SelectMany(m => new[] { m.Address, m.Name ?? string.Empty })
            : [addresses];
        return TestTexts(check, [.. parts]);
    }

    private static bool? TestTexts(RuleCheck check, string[] texts)
    {
        string[] values = [.. check.Values.Select(Fold).Where(v => v.Length > 0)];
        if (values.Length == 0)
        {
            return null;
        }

        string[] folded = [.. texts.Select(Fold)];
        return check.Test switch
        {
            RuleTest.Contains => folded.Any(t => values.Any(v => t.Contains(v, StringComparison.OrdinalIgnoreCase))),
            RuleTest.Is => folded.Any(t => values.Any(v => t.Equals(v, StringComparison.OrdinalIgnoreCase))),
            RuleTest.StartsWith => folded.Any(t => values.Any(v => t.StartsWith(v, StringComparison.OrdinalIgnoreCase))),
            _ => null,
        };
    }

    /// <summary>The same letters can be written in two ways in Unicode, and mails break lines anywhere.</summary>
    private static string Fold(string text) =>
        string.Join(' ', (text.IsNormalized(NormalizationForm.FormC) ? text : text.Normalize(NormalizationForm.FormC)).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
