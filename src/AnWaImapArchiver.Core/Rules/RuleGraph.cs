namespace AnWaImapArchiver.Core.Rules;

/// <summary>An output of a block.</summary>
public enum RulePort
{
    Next,
    Yes,
    No,
}

/// <summary>A connection in the graph; <c>From</c> is null for the source block.</summary>
public sealed record RuleLink(RuleStep? From, RulePort Port, RuleStep To);

/// <summary>Size of a block in the graph.</summary>
public readonly record struct BlockSize(double Width, double Height);

/// <summary>
/// The steps of a rule as connected blocks. Every block has one input and every output one connection, so that a graph
/// and the nested steps of the form are always the same rule.
/// </summary>
public static class RuleGraph
{
    public const double Start = 24;
    private const double ColumnGap = 50;
    private const double RowGap = 24;

    /// <summary>Size of a block with little text.</summary>
    public static BlockSize DefaultSize { get; } = new(220, 88);

    /// <summary>All steps of a list, with those of its branches.</summary>
    public static IEnumerable<RuleStep> StepsOf(IEnumerable<RuleStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        foreach (RuleStep step in steps)
        {
            yield return step;
            if (step is RuleBranch branch)
            {
                foreach (RuleStep below in StepsOf(branch.Then.Concat(branch.Else)))
                {
                    yield return below;
                }
            }
        }
    }

    /// <summary>All blocks of a rule, also those that are not connected.</summary>
    public static IEnumerable<RuleStep> AllSteps(Rule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return StepsOf(rule.Steps.Concat(rule.Loose.SelectMany(c => c.Steps)));
    }

    public static IReadOnlyList<RuleLink> GetLinks(Rule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var links = new List<RuleLink>();
        Follow(null, RulePort.Next, rule.Steps, links);
        foreach (RuleChain chain in rule.Loose)
        {
            Follow(null, RulePort.Next, chain.Steps, links, isLoose: true);
        }

        return links;
    }

    /// <summary>The outputs of a block. An action that gives the mail its place has none.</summary>
    public static IReadOnlyList<RulePort> PortsOf(RuleStep? step) => step switch
    {
        RuleBranch => [RulePort.Yes, RulePort.No],
        RuleAction { IsPlacement: true } => [],
        _ => [RulePort.Next],
    };

    /// <summary>Adds a block without a connection.</summary>
    public static void Add(Rule rule, RuleStep step)
    {
        ArgumentNullException.ThrowIfNull(rule);
        rule.Loose.Add(new RuleChain { Steps = [step] });
    }

    /// <summary>Why two blocks cannot be connected as a German text, or null.</summary>
    public static string? WhyNot(Rule rule, RuleStep? from, RulePort port, RuleStep to)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(to);
        if (!PortsOf(from).Contains(port))
        {
            return "Nach diesem Baustein geht es nicht weiter: Die Mail hat ihren Platz.";
        }

        (List<RuleStep> list, int index) = Find(rule, to);
        return from is not null && StepsOf(list.Skip(index)).Contains(from) ? "Eine Verbindung kann nicht im Kreis führen." : null;
    }

    /// <summary>
    /// Connects an output with a block and what follows it. What was connected before on either side becomes loose.
    /// </summary>
    public static void Connect(Rule rule, RuleStep? from, RulePort port, RuleStep to)
    {
        if (WhyNot(rule, from, port, to) is { } reason)
        {
            throw new InvalidOperationException(reason);
        }

        Detach(rule, to);
        RuleChain chain = rule.Loose.First(c => c.Steps[0] == to);
        rule.Loose.Remove(chain);
        (List<RuleStep> output, int index) = OutputOf(rule, from, port);
        Cut(rule, output, index);
        output.AddRange(chain.Steps);
    }

    /// <summary>
    /// Connects a new, loose block after another one, before what follows there. Next to an action that gives the mail its
    /// place it goes before that action. It stays loose when nothing may be cut off for it.
    /// </summary>
    public static void Insert(Rule rule, RuleStep? after, RuleStep step)
    {
        ArgumentNullException.ThrowIfNull(rule);
        IReadOnlyList<RuleLink> links = GetLinks(rule);
        IReadOnlyList<RulePort> ports = PortsOf(after);
        if (ports.Count == 0)
        {
            if (links.FirstOrDefault(l => l.To == after) is not { } before)
            {
                return;
            }

            (after, ports) = (before.From, [before.Port]);
        }

        RulePort port = ports.Cast<RulePort?>().FirstOrDefault(p => !links.Any(l => l.From == after && l.Port == p)) ?? ports[0];
        RuleStep? next = links.FirstOrDefault(l => l.From == after && l.Port == port)?.To;
        if (next is null)
        {
            Connect(rule, after, port, step);
        }
        else if (PortsOf(step) is { Count: > 0 } outputs)
        {
            Connect(rule, after, port, step);
            Connect(rule, step, outputs[0], next);

            // What follows moves on, so that the new block does not lie on it.
            (List<RuleStep> list, int index) = Find(rule, next);
            foreach (RuleStep moved in StepsOf(list.Skip(index)))
            {
                (moved.X, moved.Y) = (null, null);
            }
        }
    }

    /// <summary>Removes the connection to a block; it stays connected with what follows it.</summary>
    public static void Detach(Rule rule, RuleStep step)
    {
        (List<RuleStep> list, int index) = Find(rule, step);
        if (index > 0 || !rule.Loose.Any(c => c.Steps == list))
        {
            Cut(rule, list, index);
        }
    }

    /// <summary>Deletes a block. What follows it takes its place; the "else" side of a branch becomes loose.</summary>
    public static void Remove(Rule rule, RuleStep step)
    {
        (List<RuleStep> list, int index) = Find(rule, step);
        list.RemoveAt(index);
        if (step is RuleBranch branch)
        {
            list.InsertRange(index, branch.Then);
            if (branch.Else.Count > 0)
            {
                rule.Loose.Add(new RuleChain { Steps = branch.Else });
            }
        }

        rule.Loose.RemoveAll(c => c.Steps.Count == 0);
    }

    /// <summary>
    /// Gives a place to every block that has none, or to all of them, and moves a block away that another one covers, for
    /// example after a text has grown. <paramref name="sizeOf"/> gives the size of a block; null is the source.
    /// </summary>
    public static void Arrange(Rule rule, bool all, Func<RuleStep?, BlockSize>? sizeOf = null)
    {
        ArgumentNullException.ThrowIfNull(rule);
        sizeOf ??= _ => DefaultSize;
        if (all)
        {
            rule.X = rule.Y = null;
            foreach (RuleStep step in AllSteps(rule))
            {
                step.X = step.Y = null;
            }
        }

        rule.X ??= Start;
        rule.Y ??= Start;
        Place(rule, rule.Steps, rule.X.Value + sizeOf(null).Width + ColumnGap, rule.Y.Value, sizeOf);
        foreach (RuleChain chain in rule.Loose)
        {
            double below = AllSteps(rule).Where(s => s.Y is not null).Select(s => s.Y!.Value + sizeOf(s).Height).Append(rule.Y.Value + sizeOf(null).Height).Max() + RowGap;
            Place(rule, chain.Steps, Start, below, sizeOf);
        }

        // The later block gives way, so that a block never moves because of what follows it.
        var before = new List<(double X, double Y, BlockSize Size)> { (rule.X.Value, rule.Y.Value, sizeOf(null)) };
        foreach (RuleStep step in AllSteps(rule))
        {
            BlockSize size = sizeOf(step);
            while (before.Cast<(double X, double Y, BlockSize Size)?>().FirstOrDefault(o => Covers(o!.Value, step.X!.Value, step.Y!.Value, size)) is { } other)
            {
                double right = other.X + other.Size.Width + ColumnGap, below = other.Y + other.Size.Height + RowGap;
                (step.X, step.Y) = right - step.X!.Value < below - step.Y!.Value ? (right, step.Y!.Value) : (step.X!.Value, below);
            }

            before.Add((step.X!.Value, step.Y!.Value, size));
        }
    }

    private static void Place(Rule rule, List<RuleStep> steps, double x, double y, Func<RuleStep?, BlockSize> sizeOf)
    {
        foreach (RuleStep step in steps)
        {
            BlockSize size = sizeOf(step);
            if (step.X is null || step.Y is null)
            {
                while (AllSteps(rule).FirstOrDefault(s => s is { X: { } left, Y: { } top } && Covers((left, top, sizeOf(s)), x, y, size)) is { } other)
                {
                    y = other.Y!.Value + sizeOf(other).Height + RowGap;
                }

                (step.X, step.Y) = (x, y);
            }

            (x, y) = (step.X.Value + size.Width + ColumnGap, step.Y.Value);
            if (step is RuleBranch branch)
            {
                Place(rule, branch.Then, x, y, sizeOf);
                Place(rule, branch.Else, x, y + DefaultSize.Height + RowGap, sizeOf);
            }
        }
    }

    private static bool Covers((double X, double Y, BlockSize Size) other, double x, double y, BlockSize size) =>
        x < other.X + other.Size.Width && other.X < x + size.Width && y < other.Y + other.Size.Height && other.Y < y + size.Height;

    private static void Follow(RuleStep? from, RulePort port, List<RuleStep> steps, List<RuleLink> links, bool isLoose = false)
    {
        foreach (RuleStep step in steps)
        {
            if (!isLoose)
            {
                links.Add(new RuleLink(from, port, step));
            }

            (isLoose, from, port) = (false, step, RulePort.Next);
            if (step is RuleBranch branch)
            {
                Follow(step, RulePort.Yes, branch.Then, links);
                Follow(step, RulePort.No, branch.Else, links);
            }
        }
    }

    /// <summary>Makes the steps from <paramref name="index"/> on a chain of their own.</summary>
    private static void Cut(Rule rule, List<RuleStep> list, int index)
    {
        if (index < list.Count)
        {
            rule.Loose.Add(new RuleChain { Steps = [.. list.Skip(index)] });
            list.RemoveRange(index, list.Count - index);
        }
    }

    private static (List<RuleStep> List, int Index) OutputOf(Rule rule, RuleStep? from, RulePort port)
    {
        if (from is null)
        {
            return (rule.Steps, 0);
        }

        if (from is RuleBranch branch)
        {
            return (port == RulePort.Yes ? branch.Then : branch.Else, 0);
        }

        (List<RuleStep> list, int index) = Find(rule, from);
        return (list, index + 1);
    }

    private static (List<RuleStep> List, int Index) Find(Rule rule, RuleStep step)
    {
        ArgumentNullException.ThrowIfNull(rule);
        foreach (List<RuleStep> list in rule.Loose.Select(c => c.Steps).Prepend(rule.Steps)
            .Concat(AllSteps(rule).OfType<RuleBranch>().SelectMany(b => new[] { b.Then, b.Else })))
        {
            if (list.IndexOf(step) is var index and >= 0)
            {
                return (list, index);
            }
        }

        throw new ArgumentException("The step does not belong to the rule.", nameof(step));
    }
}
