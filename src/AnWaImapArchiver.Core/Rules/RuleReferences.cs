using AnWaImapArchiver.Core.Mail;

namespace AnWaImapArchiver.Core.Rules;

/// <summary>Finds and changes the folders that rules refer to.</summary>
public static class RuleReferences
{
    /// <summary>True when an action or the scope of the rule names the folder.</summary>
    public static bool Uses(Rule rule, string folder) => FoldersOf(rule).Any(f => FolderStructure.IsSame(f, folder));

    /// <summary>True when the rule names the folder or one below it.</summary>
    public static bool UsesInside(Rule rule, string folder) => FoldersOf(rule).Any(f => IsInside(f, folder));

    /// <summary>Follows a renamed or replaced folder with its subfolders; returns the number of changed rules.</summary>
    public static int Replace(IEnumerable<Rule> rules, string folder, string by)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(folder);
        int count = 0;
        foreach (Rule rule in rules.Where(r => UsesInside(r, folder)))
        {
            count++;
            rule.Scope.ChosenFolders = [.. rule.Scope.ChosenFolders.Select(Change)];
            foreach (RuleAction action in RuleGraph.AllSteps(rule).OfType<RuleAction>().Where(a => a is { HasFolder: true, Folder: not null }))
            {
                action.Folder = Change(action.Folder!);
            }
        }

        return count;

        string Change(string name) => IsInside(name, folder) ? by + name[folder.Length..] : name;
    }

    private static IEnumerable<string> FoldersOf(Rule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return RuleGraph.AllSteps(rule).OfType<RuleAction>().Where(a => a.HasFolder).Select(a => a.Folder).OfType<string>()
            .Concat(rule.Scope.Folders == RuleFolders.Chosen ? rule.Scope.ChosenFolders : []);
    }

    private static bool IsInside(string name, string folder) =>
        name.Length >= folder.Length && FolderStructure.IsSame(name[..folder.Length], folder) && (name.Length == folder.Length || name[folder.Length] == FolderStructure.Separator);
}
