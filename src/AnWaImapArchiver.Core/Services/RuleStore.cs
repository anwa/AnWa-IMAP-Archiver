using System.Text.Json;

using AnWaImapArchiver.Core.Rules;

using Microsoft.Extensions.Logging;

namespace AnWaImapArchiver.Core.Services;

/// <summary>A file holds no usable rules. The message is a German text for the user.</summary>
public sealed class RuleException(string message) : Exception(message);

/// <summary>Keeps the rules in <c>rules.json</c> in the per-user data folder, and reads and writes the same format elsewhere.</summary>
public sealed class RuleStore(ILogger<RuleStore> logger, IUserDataLocation location)
{
    public const string FileName = "rules.json";
    private const string Format = "AnWa-IMAP-Archiver rules";
    private const int Version = 2;
    private const int MaxDepth = 40;

    private readonly string _path = Path.Combine(location.DirectoryPath, FileName);

    private sealed record RuleFile(string? Format, int Version, List<Rule>? Rules);

    /// <summary>
    /// The rules in their order. A damaged file is set aside, so that the next save does not destroy it;
    /// <paramref name="problem"/> then holds a German text for the user.
    /// </summary>
    public List<Rule> Load(out string? problem)
    {
        problem = null;
        if (!File.Exists(_path))
        {
            return [];
        }

        try
        {
            return Read(_path);
        }
        catch (RuleException ex)
        {
            string aside = $"{_path}.defekt-{DateTime.Now:yyyyMMdd-HHmmss}";
            logger.LogError(ex, "The rules {Path} are damaged and are set aside as {Aside}.", _path, aside);
            File.Move(_path, aside, overwrite: true);
            problem = $"Die gespeicherten Regeln sind beschädigt und wurden als „{Path.GetFileName(aside)}“ zur Seite gelegt.";
            return [];
        }
    }

    public void Save(IReadOnlyList<Rule> rules) => Export(_path, rules);

    /// <summary>Reads rules of a file for adding them: they are switched off and get new numbers.</summary>
    public static List<Rule> Import(string path)
    {
        List<Rule> rules = IsCode(path) ? ReadCode(path) : Read(path);
        foreach (Rule rule in rules)
        {
            rule.IsEnabled = false;
            Renew(rule);
        }

        return rules;
    }

    /// <summary>Writes rules as code when the file has the extension of Python, otherwise in the own format.</summary>
    public static void Export(string path, IReadOnlyList<Rule> rules)
    {
        if (IsCode(path))
        {
            JsonFile.WriteTextAtomically(path, RuleCode.Write(rules).ReplaceLineEndings());
        }
        else
        {
            JsonFile.WriteAtomically(path, new RuleFile(Format, Version, [.. rules]));
        }
    }

    private static bool IsCode(string path) => Path.GetExtension(path).Equals(RuleCode.Extension, StringComparison.OrdinalIgnoreCase);

    private static List<Rule> ReadCode(string path)
    {
        try
        {
            return RuleCode.Read(File.ReadAllText(path));
        }
        catch (RuleCodeException ex)
        {
            throw new RuleException(ex.Message);
        }
    }

    /// <summary>True when the rule can be saved and loaded again; one that is nested too deeply cannot.</summary>
    internal static bool CanStore(Rule rule)
    {
        try
        {
            string text = JsonSerializer.Serialize(new RuleFile(Format, Version, [rule]), JsonFile.Options);
            return JsonSerializer.Deserialize<RuleFile>(text, JsonFile.Options) is { Rules: [var read] } && IsSound(read);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>An independent copy with the same numbers.</summary>
    public static List<Rule> Copy(IEnumerable<Rule> rules)
    {
        List<Rule> copies = JsonSerializer.Deserialize<List<Rule>>(JsonSerializer.Serialize(rules, JsonFile.Options), JsonFile.Options)!;
        copies.ForEach(Join);
        return copies;
    }

    /// <summary>
    /// Makes one object of the copies of a condition that is used several times. Copies that differ, for example after a
    /// change by hand, stay apart, so that no test gets lost.
    /// </summary>
    private static void Join(Rule rule)
    {
        var known = new Dictionary<string, RuleCondition>(StringComparer.Ordinal);
        foreach (List<RuleCondition> items in RuleGraph.AllSteps(rule).OfType<RuleBranch>().Select(b => b.Condition.Items).Append(rule.LooseConditions))
        {
            JoinAll(items);
        }

        void JoinAll(List<RuleCondition> items)
        {
            for (int i = 0; i < items.Count; i++)
            {
                RuleCondition item = items[i];
                if (item is RuleGroup group)
                {
                    JoinAll(group.Items);
                }

                if (!known.TryAdd(item.Id, item))
                {
                    if (JsonSerializer.Serialize(item, JsonFile.Options) == JsonSerializer.Serialize(known[item.Id], JsonFile.Options))
                    {
                        items[i] = known[item.Id];
                    }
                    else
                    {
                        item.Id = Rule.NewId();
                    }
                }
            }
        }
    }

    /// <summary>A copy of a rule as a new one, switched off.</summary>
    public static Rule Duplicate(Rule rule)
    {
        Rule copy = Copy([rule])[0];
        copy.IsEnabled = false;
        copy.Name += " (Kopie)";
        Renew(copy);
        return copy;
    }

    private static void Renew(Rule rule)
    {
        rule.Id = Rule.NewId();
        foreach (RuleNode node in RuleGraph.AllNodes(rule))
        {
            node.Id = Rule.NewId();
        }
    }

    private static List<Rule> Read(string path)
    {
        RuleFile? file;
        try
        {
            file = JsonFile.Read<RuleFile>(path);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            file = null;
        }

        if (file is not { Format: Format, Rules: { } rules })
        {
            throw new RuleException("Die Datei enthält keine Regeln dieses Programms.");
        }

        if (file.Version > Version)
        {
            throw new RuleException("Die Datei stammt aus einer neueren Version dieses Programms.");
        }

        if (!rules.All(IsSound))
        {
            throw new RuleException("Die Regeln in der Datei sind unvollständig oder beschädigt.");
        }

        foreach (Rule rule in rules)
        {
            Join(rule);
            RuleGraph.Normalize(rule);
            if (file.Version < 2 && RuleGraph.AllConditions(rule).Count > 0)
            {
                // Conditions had no blocks of their own, so the old places leave no room for them.
                RuleGraph.ForgetPlaces(rule);
            }
        }

        return rules;
    }

    /// <summary>A file can be edited by hand; nothing in it may be missing that the program relies on.</summary>
    private static bool IsSound(Rule? rule) =>
        rule is { Id.Length: > 0, Name: not null, Scope: { Accounts: { } accounts, ChosenFolders: { } folders }, Steps: { } steps, Loose: { } loose, LooseConditions: { } conditions }
        && accounts.All(a => a is not null) && folders.All(f => f is not null) && AreSound(steps, 0) && loose.All(c => c is { Steps.Count: > 0 } && AreSound(c.Steps, 0)) && conditions.All(c => IsSound(c, 0))
        && RuleGraph.AllSteps(rule).Select(s => s.Id).ToArray() is var ids && ids.Distinct(StringComparer.Ordinal).Count() == ids.Length;

    private static bool AreSound(List<RuleStep> steps, int depth) => depth < MaxDepth && steps.All(s => s switch
    {
        RuleAction { Id.Length: > 0 } => true,
        RuleBranch { Id.Length: > 0, Condition: { } condition, Then: { } then, Else: { } other } => IsSound(condition, 0) && AreSound(then, depth + 1) && AreSound(other, depth + 1),
        _ => false,
    });

    private static bool IsSound(RuleCondition? condition, int depth) => depth < MaxDepth && condition switch
    {
        RuleGroup { Id.Length: > 0, Items: { } items } => items.All(i => IsSound(i, depth + 1)),
        RuleCheck { Id.Length: > 0, Values: { } values } => values.All(v => v is not null),
        _ => false,
    };
}
