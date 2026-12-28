using System.Text.Json;

using AnWaImapArchiver.Core.Rules;

using Microsoft.Extensions.Logging;

namespace AnWaImapArchiver.Core.Services;

/// <summary>A file holds no usable rules. The message is a German text for the user.</summary>
public sealed class RuleException(string message) : Exception(message);

/// <summary>Keeps the rules in <c>rules.json</c> in the per-user data folder, and reads and writes the same format elsewhere.</summary>
public class RuleStore
{
    public const string FileName = "rules.json";
    private const string RuleFormat = "AnWa-IMAP-Archiver rules";
    private const string FilterFormat = "AnWa-IMAP-Archiver filters";
    private const int Version = 3;
    private const int MaxDepth = 40;

    private readonly ILogger _logger;
    private readonly string _path;

    public RuleStore(ILogger<RuleStore> logger, IUserDataLocation location) : this(logger, location, FileName, holdsFilters: false)
    {
    }

    private protected RuleStore(ILogger logger, IUserDataLocation location, string fileName, bool holdsFilters)
    {
        ArgumentNullException.ThrowIfNull(location);
        _logger = logger;
        _path = Path.Combine(location.DirectoryPath, fileName);
        HoldsFilters = holdsFilters;
    }

    /// <summary>True when the file holds filters for the mail list instead of rules.</summary>
    public bool HoldsFilters { get; }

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
            return Read(_path, HoldsFilters);
        }
        catch (RuleException ex)
        {
            string aside = $"{_path}.defekt-{DateTime.Now:yyyyMMdd-HHmmss}";
            _logger.LogError(ex, "The rules {Path} are damaged and are set aside as {Aside}.", _path, aside);
            File.Move(_path, aside, overwrite: true);
            problem = $"Die gespeicherten {(HoldsFilters ? "Filter" : "Regeln")} sind beschädigt und wurden als „{Path.GetFileName(aside)}“ zur Seite gelegt.";
            return [];
        }
    }

    /// <summary>The rules for a list that only shows them; empty when they cannot be read. The file stays as it is.</summary>
    public List<Rule> LoadOrEmpty()
    {
        try
        {
            return File.Exists(_path) ? Read(_path, HoldsFilters) : [];
        }
        catch (Exception ex) when (ex is RuleException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "The rules {Path} could not be read.", _path);
            return [];
        }
    }

    public void Save(IReadOnlyList<Rule> rules) => Export(_path, rules, HoldsFilters);

    /// <summary>Reads rules or filters of a file for adding them: they are switched off and get new numbers.</summary>
    public static List<Rule> Import(string path, bool filters = false)
    {
        List<Rule> rules = IsCode(path) ? ReadCode(path, filters) : Read(path, filters);
        foreach (Rule rule in rules)
        {
            rule.IsEnabled = false;
            Renew(rule);
        }

        return rules;
    }

    /// <summary>Writes rules as code when the file has the extension of Python, otherwise in the own format.</summary>
    public static void Export(string path, IReadOnlyList<Rule> rules, bool filters = false)
    {
        if (IsCode(path))
        {
            JsonFile.WriteTextAtomically(path, RuleCode.Write(rules).ReplaceLineEndings());
        }
        else
        {
            JsonFile.WriteAtomically(path, new RuleFile(filters ? FilterFormat : RuleFormat, Version, [.. rules]));
        }
    }

    private static bool IsCode(string path) => Path.GetExtension(path).Equals(RuleCode.Extension, StringComparison.OrdinalIgnoreCase);

    private static List<Rule> ReadCode(string path, bool filters)
    {
        try
        {
            return RuleCode.Read(File.ReadAllText(path), filters);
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
            string text = JsonSerializer.Serialize(new RuleFile(RuleFormat, Version, [rule]), JsonFile.Options);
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

    private static List<Rule> Read(string path, bool filters)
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

        if (file?.Format == (filters ? RuleFormat : FilterFormat))
        {
            throw new RuleException(filters ? "Die Datei enthält Regeln und keine Filter. Regeln werden im Fenster „Regeln“ importiert und dann mit „Aus Regel“ als Filter übernommen."
                : "Die Datei enthält Filter und keine Regeln. Filter werden im Fenster „Filter“ importiert.");
        }

        if (file is not { Rules: { } rules } || file.Format != (filters ? FilterFormat : RuleFormat))
        {
            throw new RuleException($"Die Datei enthält keine {(filters ? "Filter" : "Regeln")} dieses Programms.");
        }

        if (file.Version > Version)
        {
            throw new RuleException("Die Datei stammt aus einer neueren Version dieses Programms.");
        }

        if (!rules.All(r => IsSound(r) && r.IsFilter == filters))
        {
            throw new RuleException($"Die {(filters ? "Filter" : "Regeln")} in der Datei sind unvollständig oder beschädigt.");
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
