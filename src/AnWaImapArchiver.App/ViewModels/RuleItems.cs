using System.Globalization;
using System.Windows;

using AnWaImapArchiver.Core.Rules;

namespace AnWaImapArchiver.ViewModels;

/// <summary>A rule in the list. The switch changes the rule and calls <paramref name="switched"/>.</summary>
public sealed class RuleRow(Rule rule, Action switched) : Observable
{
    public Rule Rule { get; } = rule;

    public string Name => string.IsNullOrWhiteSpace(Rule.Name) ? "(ohne Namen)" : Rule.Name;

    /// <summary>A filter is chosen for the list and has no switch.</summary>
    public Visibility SwitchVisibility => Rule.IsFilter ? Visibility.Collapsed : Visibility.Visible;

    public bool IsEnabled
    {
        get => Rule.IsEnabled;
        set
        {
            if (Rule.IsEnabled != value)
            {
                Rule.IsEnabled = value;
                Raise(nameof(IsEnabled));
                Raise(nameof(AccessibleName));
                switched();
            }
        }
    }

    /// <summary>What the last dry run found, or where the rule works.</summary>
    public string Detail
    {
        get;
        private set => Set(ref field, value);
    } = string.Empty;

    public Visibility ProblemVisibility
    {
        get;
        private set => Set(ref field, value);
    } = Visibility.Collapsed;

    public string? ProblemText
    {
        get;
        private set => Set(ref field, value);
    }

    public string AccessibleName => $"{Name}, {(Rule.IsFilter ? string.Empty : IsEnabled ? "an, " : "aus, ")}{Detail}" + (ProblemText is null ? string.Empty : ", unvollständig");

    public void Refresh(int? hits)
    {
        string[] problems = [.. RuleValidation.Check(Rule).Select(p => p.Text).Distinct()];
        ProblemText = problems.Length == 0 ? null : string.Join(Environment.NewLine, problems);
        ProblemVisibility = problems.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Detail = Rule.IsFilter ? (Rule.Steps is [RuleBranch branch, ..] ? RuleText.Describe(branch.Condition) : "ohne Bedingung") : (Rule.Scope.Place == RulePlace.Archive ? "Archiv" : "Server") + (hits is { } count ? $" · {Format.Mails(count)}" : string.Empty);
        Raise(nameof(Name));
        Raise(nameof(IsEnabled));
        Raise(nameof(AccessibleName));
    }
}

/// <summary>A tile of the dry run that limits the list of mails.</summary>
public sealed record PlanTile(string Name, string Hint, IReadOnlyList<PlannedMail> Mails)
{
    public string Count => Mails.Count.ToString("N0", CultureInfo.GetCultureInfo("de-DE"));

    public override string ToString() => $"{Name}: {Count}";
}

/// <summary>A mail in the list of the dry run.</summary>
public sealed class PlannedMailRow(PlannedMail mail, Func<string, string> accountName)
{
    public PlannedMail Mail { get; } = mail;

    public DateTimeOffset? Date => Mail.Facts.Date?.ToLocalTime();

    public string Subject => Mail.Facts.Subject;

    public string Sender => Format.Names(Mail.Facts.Sender);

    public string Place => $"{accountName(Mail.Identity)}, {Mail.Folder.FullName}";

    public string Rule => Mail.Decision.Rule?.Name ?? "–";

    public string Result => Mail.State switch
    {
        PlannedState.Change => string.Join(", ", Mail.Actions.Select(a => RuleText.Describe(a.Action, accountName))),
        PlannedState.Done => "nichts zu tun",
        PlannedState.NoRule => "bleibt, keine Regel",
        PlannedState.Unclear => "bleibt, unklar",
        _ => "bleibt, nicht möglich",
    };

    /// <summary>Why the mail gets this result.</summary>
    public string Reason => Mail.Hint is { } hint ? hint
        : Mail.State == PlannedState.NoRule ? "Keine eingeschaltete Regel passt auf diese Mail."
        : $"Regel „{Rule}“: {Result}." + (Mail.State == PlannedState.Done ? " Die Mail ist schon so, wie die Regel sie haben will." : string.Empty)
            + (Mail.Decision.Others.Count == 0 ? string.Empty : $" Auch passend, aber weiter unten in der Liste: {string.Join(", ", Mail.Decision.Others.Select(r => $"„{r.Name}“"))}.");
}
