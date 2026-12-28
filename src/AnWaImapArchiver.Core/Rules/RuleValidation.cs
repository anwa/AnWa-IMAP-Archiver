namespace AnWaImapArchiver.Core.Rules;

/// <summary>Why a rule cannot run. <c>StepId</c> names the block, or is null for the rule itself. The text is German.</summary>
public sealed record RuleProblem(string? StepId, string Text);

/// <summary>Finds what is unfinished or contradictory in a rule.</summary>
public static class RuleValidation
{
    public static IReadOnlyList<RuleProblem> Check(Rule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var problems = new List<RuleProblem>();
        if (string.IsNullOrWhiteSpace(rule.Name))
        {
            problems.Add(new RuleProblem(null, rule.IsFilter ? "Der Filter braucht einen Namen." : "Die Regel braucht einen Namen."));
        }

        if (rule.Scope.Folders == RuleFolders.Chosen && !rule.Scope.ChosenFolders.Any(f => !string.IsNullOrWhiteSpace(f)))
        {
            problems.Add(new RuleProblem(null, "Bitte mindestens einen Ordner eintragen, für den die Regel gilt."));
        }

        if (!RuleGraph.StepsOf(rule.Steps).OfType<RuleAction>().Any())
        {
            problems.Add(new RuleProblem(null, rule.IsFilter ? "Der Filter zeigt noch keine Mail: Es fehlt „Anzeigen“." : "Die Regel hat noch keine Aktion."));
        }

        CheckSteps(rule.Steps, rule.Scope.Place, problems);
        foreach (RuleChain chain in rule.Loose.Where(c => c.Steps.Count > 0))
        {
            problems.Add(new RuleProblem(chain.Steps[0].Id, "Ein Baustein ist nicht verbunden. Bitte verbinden oder löschen."));
        }

        foreach (RuleCondition loose in rule.LooseConditions)
        {
            problems.Add(new RuleProblem(loose.Id, $"Der Baustein „{(loose is RuleGroup group ? RuleText.BlockName(group.Mode) : RuleText.Describe(loose))}“ ist nicht verbunden. Bitte verbinden oder löschen."));
        }

        // A condition that is used several times is reported once.
        return [.. problems.Distinct()];
    }

    private static void CheckSteps(List<RuleStep> steps, RulePlace place, List<RuleProblem> problems)
    {
        for (int i = 0; i < steps.Count; i++)
        {
            RuleStep step = steps[i];
            bool isLast = i == steps.Count - 1;
            if (step is RuleAction action)
            {
                CheckAction(action, place, problems);
                if (action.IsPlacement && !isLast)
                {
                    problems.Add(new RuleProblem(steps[i + 1].Id, "Dieser Schritt wird nie erreicht: Davor ist über die Mail schon entschieden."));
                }
            }
            else if (step is RuleBranch branch)
            {
                if (branch.Condition.Items.Count == 0)
                {
                    problems.Add(new RuleProblem(branch.Id, "Bei „Wenn“ fehlt die Bedingung."));
                }
                else
                {
                    CheckCondition(branch.Condition, place, problems);
                }

                if (branch.Then.Count + branch.Else.Count == 0)
                {
                    problems.Add(new RuleProblem(branch.Id, "Nach „Wenn“ fehlt eine Aktion."));
                }

                if (!isLast)
                {
                    problems.Add(new RuleProblem(steps[i + 1].Id, "Nach „Wenn“ kann nur „Dann“ oder „Sonst“ weiterführen."));
                }

                CheckSteps(branch.Then, place, problems);
                CheckSteps(branch.Else, place, problems);
            }
        }
    }

    private static void CheckAction(RuleAction action, RulePlace place, List<RuleProblem> problems)
    {
        if (!RuleAction.KindsFor(place).Contains(action.Kind))
        {
            problems.Add(new RuleProblem(action.Id, $"„{RuleText.Name(action.Kind)}“ gibt es {place switch { RulePlace.Archive => "im Archiv nicht", RulePlace.View => "in einem Filter nicht", _ => "nur in einem Filter" }}."));
        }
        else if (action.Kind is RuleActionKind.Move or RuleActionKind.Copy && string.IsNullOrWhiteSpace(action.Folder))
        {
            problems.Add(new RuleProblem(action.Id, $"„{RuleText.Name(action.Kind)}“ braucht einen Zielordner."));
        }
    }

    private static void CheckCondition(RuleCondition condition, RulePlace place, List<RuleProblem> problems)
    {
        if (condition is RuleGroup group)
        {
            if (group.Items.Count == 0)
            {
                problems.Add(new RuleProblem(condition.Id, "Eine Gruppe hat noch keine Bedingung."));
            }

            foreach (RuleCondition item in group.Items)
            {
                CheckCondition(item, place, problems);
            }
        }
        else if (condition is RuleCheck check && ProblemOf(check, place) is { } text)
        {
            problems.Add(new RuleProblem(condition.Id, text));
        }
    }

    private static string? ProblemOf(RuleCheck check, RulePlace place)
    {
        string name = $"„{RuleText.Name(check.Property)}“";
        return !RuleCheck.TestsFor(check.Property).Contains(check.Test) ? $"Der Vergleich passt nicht zu {name}."
            : place == RulePlace.Archive && check.Property is RuleProperty.Unread or RuleProperty.Flagged ? $"{name} ist im Archiv nicht bekannt."
            : place == RulePlace.Archive && check.Property == RuleProperty.Archived ? $"Im Archiv ist jede Mail archiviert, {name} hilft hier nicht."
            : check.Property == RuleProperty.Header && !IsHeaderName(check.Header) ? "Bitte den Namen der Kopfzeile eintragen, zum Beispiel List-Unsubscribe."
            : check.HasValues && !check.Values.Any(v => !string.IsNullOrWhiteSpace(v)) ? $"Bei {name} fehlt der Suchtext."
            : check.HasNumber && check.Number is not >= 0 ? $"Bei {name} fehlt die Zahl."
            : check is { HasNumber: true, Test: RuleTest.Between, NumberTo: null } ? $"Bei {name} fehlt die zweite Zahl."
            : check is { HasNumber: true, Test: RuleTest.Between } && check.NumberTo < check.Number ? $"Bei {name} ist die zweite Zahl kleiner als die erste."
            : check is { Property: RuleProperty.Date, From: null, To: null } ? $"Bei {name} fehlt ein Datum. „Von“ oder „Bis“ genügt."
            : check.Property == RuleProperty.Date && check.To < check.From ? $"Bei {name} liegt „Bis“ vor „Von“."
            : null;
    }

    private static bool IsHeaderName(string? name) => !string.IsNullOrEmpty(name) && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
