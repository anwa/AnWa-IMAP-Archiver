namespace AnWaImapArchiver.Core.Rules;

/// <summary>What the user has selected in the graph as the place for a new block.</summary>
public abstract record RuleAnchor;

/// <summary>A block; null is the source.</summary>
public sealed record BlockAnchor(RuleNode? Block) : RuleAnchor;

/// <summary>A connection on the way of the mail.</summary>
public sealed record LinkAnchor(RuleLink Link) : RuleAnchor;

/// <summary>A connection that carries the result of a condition.</summary>
public sealed record ResultAnchor(ConditionLink Link) : RuleAnchor;

/// <summary>An output of a block; null is the source.</summary>
public sealed record OutputAnchor(RuleNode? Block, RulePort Port) : RuleAnchor;

/// <summary>The input of a step, or the one for the results of conditions.</summary>
public sealed record InputAnchor(RuleNode Block, bool ForResult) : RuleAnchor;

/// <summary>Where a new block would go, as a German text, and the change that connects it.</summary>
public sealed record RuleInsertion(string Where, Action Connect);

/// <content>Puts new blocks at a place that the user has selected.</content>
public static partial class RuleGraph
{
    /// <summary>
    /// Finds out where a new, loose block goes. Null when it does not fit there without a loss of what is connected; it
    /// then stays loose. Nothing is changed before <see cref="RuleInsertion.Connect"/> is called.
    /// </summary>
    public static RuleInsertion? PlanInsertion(Rule rule, RuleAnchor? anchor, RuleNode node)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return node switch
        {
            RuleStep step => PlanStep(rule, anchor, step),
            RuleCondition condition => PlanCondition(rule, anchor, condition),
            _ => null,
        };
    }

    /// <summary>Connects a new, loose block with the block next to it, when it fits there.</summary>
    public static void Insert(Rule rule, RuleNode? beside, RuleNode node) => PlanInsertion(rule, new BlockAnchor(beside), node)?.Connect();

    /// <summary>A short German name of a block; null is the source.</summary>
    public static string NameOf(RuleNode? node)
    {
        string name = node switch
        {
            null => "Quelle",
            RuleBranch => "Wenn",
            RuleGroup group => RuleText.BlockName(group.Mode),
            RuleAction action => RuleText.Name(action.Kind),
            RuleCondition condition => RuleText.Describe(condition),
            _ => string.Empty,
        };
        return name.Length > 40 ? $"„{name[..38].TrimEnd()}…“" : $"„{name}“";
    }

    private static RuleInsertion? PlanStep(Rule rule, RuleAnchor? anchor, RuleStep step)
    {
        IReadOnlyList<RuleLink> links = GetLinks(rule);
        IReadOnlyList<RulePort> outputs = PortsOf(step);
        switch (anchor)
        {
            case LinkAnchor { Link: var link }:
                // An action that gives the mail its place would cut off what follows.
                return outputs.Count == 0 ? null : new RuleInsertion($"zwischen {NameOf(link.From)}{SideOf(link.Port)} und {NameOf(link.To)}", () =>
                {
                    Connect(rule, link.From, link.Port, step);
                    Connect(rule, step, outputs[0], link.To);

                    // What follows moves on, so that the new block does not lie on it.
                    (List<RuleStep> list, int index) = Find(rule, link.To);
                    foreach (RuleStep moved in StepsOf(list.Skip(index)))
                    {
                        (moved.X, moved.Y) = (null, null);
                    }
                });
            case OutputAnchor { Block: null or RuleStep, Port: var port } output:
                var from = (RuleStep?)output.Block;
                return links.FirstOrDefault(l => l.From == from && l.Port == port) is { } next
                    ? PlanStep(rule, new LinkAnchor(next), step)
                    : new RuleInsertion($"hinter {NameOf(from)}{SideOf(port)}", () => Connect(rule, from, port, step));
            case InputAnchor { ForResult: false, Block: RuleStep to }:
                return links.FirstOrDefault(l => l.To == to) is { } before ? PlanStep(rule, new LinkAnchor(before), step)
                    : outputs.Count == 0 ? null
                    : new RuleInsertion($"vor {NameOf(to)}", () => Connect(rule, step, outputs[0], to));
            case BlockAnchor { Block: null or RuleStep } block:
                IReadOnlyList<RulePort> ports = PortsOf(block.Block);
                if (ports.Count == 0)
                {
                    // Next to an action that gives the mail its place it goes before that action.
                    return links.FirstOrDefault(l => l.To == block.Block) is { } last ? PlanStep(rule, new LinkAnchor(last), step) : null;
                }

                RulePort free = ports.Cast<RulePort?>().FirstOrDefault(p => !links.Any(l => l.From == block.Block && l.Port == p)) ?? ports[0];
                return PlanStep(rule, new OutputAnchor(block.Block, free), step);
            default:
                return null;
        }
    }

    private static RuleInsertion? PlanCondition(Rule rule, RuleAnchor? anchor, RuleCondition condition)
    {
        switch (anchor)
        {
            case ResultAnchor { Link: var link }:
                return condition is RuleGroup ? Between(link.From, [link.To], $"zwischen {NameOf(link.From)} und {NameOf(link.To)}") : HasOneInput(link.To) ? null : AsInput(link.To);
            case OutputAnchor { Block: RuleCondition from }:
                return condition is RuleGroup group ? new RuleInsertion($"hinter {NameOf(from)}", () => Connect(rule, from, group)) : null;
            case InputAnchor { ForResult: true, Block: var to }:
                return InputsOf(to) is not { } inputs ? null
                    : inputs.Count == 0 || !HasOneInput(to) ? AsInput(to)
                    : PlanCondition(rule, new ResultAnchor(new ConditionLink(inputs[0], to)), condition);
            case BlockAnchor { Block: { } block }:
                if (InputsOf(block) is { } own && (own.Count == 0 || !HasOneInput(block)))
                {
                    return AsInput(block);
                }

                if (condition is RuleGroup)
                {
                    return block is RuleCondition before ? Between(before, TargetsOf(rule, before), $"hinter {NameOf(before)}")
                        : InputsOf(block) is [var input] ? Between(input, [block], $"zwischen {NameOf(input)} und {NameOf(block)}")
                        : null;
                }

                return block is RuleCheck check && TargetsOf(rule, check).FirstOrDefault(t => !HasOneInput(t)) is { } parent ? AsInput(parent) : null;
            default:
                return null;
        }

        RuleInsertion AsInput(RuleNode to) => new($"am Eingang von {NameOf(to)}", () => Connect(rule, condition, to));

        RuleInsertion Between(RuleCondition before, IReadOnlyList<RuleNode> targets, string where) => new(where, () =>
        {
            var group = (RuleGroup)condition;
            foreach (RuleNode target in targets)
            {
                List<RuleCondition> list = InputsOf(target)!;
                list[list.IndexOf(before)] = group;
            }

            group.Items.Add(before);
            KeepLoose(rule);

            // What comes before moves on, so that the new block has room.
            Forget(before);
        });

        static void Forget(RuleCondition condition)
        {
            (condition.X, condition.Y) = (null, null);
            InputsOf(condition)?.ForEach(Forget);
        }
    }

    private static string SideOf(RulePort port) => port switch { RulePort.Yes => " bei „ja“", RulePort.No => " bei „nein“", _ => string.Empty };

    /// <summary>
    /// Deletes several blocks. Unlike <see cref="Remove(Rule, RuleStep)"/> the conditions of a deleted branch stay as loose
    /// blocks, because the user sees them as blocks of their own. The only input of a deleted logic block takes its place.
    /// </summary>
    public static void RemoveAll(Rule rule, IEnumerable<RuleNode> nodes)
    {
        ArgumentNullException.ThrowIfNull(rule);
        RuleNode[] chosen = [.. nodes];
        foreach (RuleCondition condition in chosen.OfType<RuleCondition>().OrderBy(c => c is RuleGroup))
        {
            RuleCondition? input = condition is RuleGroup { Items: [var only] } ? only : null;
            RuleNode[] targets = [.. TargetsOf(rule, condition)];
            Remove(rule, condition);
            foreach (RuleNode target in input is null ? [] : targets.Where(t => WhyNot(rule, input, t) is null))
            {
                Connect(rule, input!, target);
            }
        }

        foreach (RuleStep step in chosen.OfType<RuleStep>())
        {
            if (step is RuleBranch { Condition.Items: [var input] })
            {
                Disconnect(rule, input, step);
            }

            Remove(rule, step);
        }
    }
}
