namespace AnWaImapArchiver.Core.Rules;

/// <content>Conditions and groups as blocks, and the places of all blocks.</content>
public static partial class RuleGraph
{
    /// <summary>All conditions and groups that are blocks, each once, also those that are not connected.</summary>
    public static IReadOnlyList<RuleCondition> AllConditions(Rule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var found = new List<RuleCondition>();
        var known = new HashSet<RuleCondition>();
        AddAll(AllSteps(rule).OfType<RuleBranch>().SelectMany(b => b.Condition.Items).Concat(rule.LooseConditions));
        return found;

        void AddAll(IEnumerable<RuleCondition> conditions)
        {
            foreach (RuleCondition condition in conditions)
            {
                if (known.Add(condition))
                {
                    found.Add(condition);
                    AddAll(InputsOf(condition) ?? []);
                }
            }
        }
    }

    /// <summary>All blocks except the source.</summary>
    public static IEnumerable<RuleNode> AllNodes(Rule rule) => AllSteps(rule).Concat<RuleNode>(AllConditions(rule));

    /// <summary>The conditions that are connected with a block, or null when it takes none.</summary>
    public static List<RuleCondition>? InputsOf(RuleNode? node) => node switch
    {
        RuleBranch branch => branch.Condition.Items,
        RuleGroup group => group.Items,
        _ => null,
    };

    /// <summary>True for "Wenn" and "NICHT".</summary>
    public static bool HasOneInput(RuleNode? node) => node is RuleBranch or RuleGroup { Mode: RuleGroupMode.None };

    /// <summary>The blocks that use the result of a condition.</summary>
    public static IReadOnlyList<RuleNode> TargetsOf(Rule rule, RuleCondition condition) => [.. AllNodes(rule).Where(n => InputsOf(n)?.Contains(condition) == true)];

    public static IReadOnlyList<ConditionLink> GetConditionLinks(Rule rule) =>
        [.. AllNodes(rule).SelectMany(n => (InputsOf(n) ?? []).Select(c => new ConditionLink(c, n)))];

    /// <summary>
    /// Gives conditions the form of the graph without a change of their meaning: a branch has one input, and "none of
    /// these" becomes "not" with an "or" before it.
    /// </summary>
    public static void Normalize(Rule rule)
    {
        foreach (RuleBranch branch in AllSteps(rule).OfType<RuleBranch>())
        {
            if (branch.Condition is not { Mode: RuleGroupMode.All, Items.Count: <= 1 })
            {
                branch.Condition = new RuleGroup { Items = [branch.Condition] };
            }
        }

        foreach (RuleGroup group in AllConditions(rule).OfType<RuleGroup>().Where(g => g is { Mode: RuleGroupMode.None, Items.Count: > 1 }))
        {
            group.Items = [new RuleGroup { Mode = RuleGroupMode.Any, Items = group.Items }];
        }
    }

    /// <summary>Adds a condition without a connection.</summary>
    public static void Add(Rule rule, RuleCondition condition)
    {
        ArgumentNullException.ThrowIfNull(rule);
        rule.LooseConditions.Add(condition);
    }

    /// <summary>Why the result of a condition cannot go to a block as a German text, or null.</summary>
    public static string? WhyNot(Rule rule, RuleCondition from, RuleNode to)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return InputsOf(to) is not { } inputs ? "Ein Ergebnis kann nur zu „Wenn“, „UND“, „ODER“ oder „NICHT“ führen."
            : inputs.Contains(from) ? "Die Bausteine sind schon verbunden."
            : to is RuleCondition target && IsInside(target, from) ? "Eine Verbindung kann nicht im Kreis führen."
            : null;
    }

    /// <summary>
    /// Connects the result of a condition with a block, in addition to its other connections. What was at the only input
    /// before becomes loose.
    /// </summary>
    public static void Connect(Rule rule, RuleCondition from, RuleNode to)
    {
        if (WhyNot(rule, from, to) is { } reason)
        {
            throw new InvalidOperationException(reason);
        }

        List<RuleCondition> inputs = InputsOf(to)!;
        RuleCondition[] before = [];
        if (HasOneInput(to))
        {
            before = [.. inputs];
            inputs.Clear();
        }

        inputs.Add(from);
        KeepLoose(rule, before);
    }

    public static void Disconnect(Rule rule, RuleCondition from, RuleNode to)
    {
        if (InputsOf(to)?.Remove(from) == true)
        {
            KeepLoose(rule, from);
        }
    }

    /// <summary>Deletes a condition or a group. What was connected with a group becomes loose.</summary>
    public static void Remove(Rule rule, RuleCondition condition)
    {
        foreach (RuleNode target in TargetsOf(rule, condition))
        {
            InputsOf(target)!.Remove(condition);
        }

        rule.LooseConditions.Remove(condition);
        KeepLoose(rule, [.. InputsOf(condition) ?? []]);
    }

    /// <summary>
    /// Connects a new, loose condition with the block next to it: with a free input, as one more input of the same "and" or
    /// "or", and a new group between the block and what is connected there. Otherwise it stays loose.
    /// </summary>
    public static void Insert(Rule rule, RuleNode? beside, RuleCondition condition)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(condition);
        if (InputsOf(beside) is { } inputs && (inputs.Count == 0 || !HasOneInput(beside)))
        {
            Connect(rule, condition, beside!);
        }
        else if (condition is RuleGroup group && beside is RuleCondition or RuleBranch)
        {
            RuleCondition before = beside as RuleCondition ?? ((RuleBranch)beside).Condition.Items[0];
            foreach (RuleNode target in beside is RuleBranch ? [beside] : TargetsOf(rule, before))
            {
                List<RuleCondition> list = InputsOf(target)!;
                list[list.IndexOf(before)] = group;
            }

            group.Items.Add(before);
            KeepLoose(rule);

            // What comes before moves on, so that the new block has room.
            Forget(before);
        }
        else if (beside is RuleCheck check && TargetsOf(rule, check).FirstOrDefault(t => !HasOneInput(t)) is { } parent)
        {
            Connect(rule, condition, parent);
        }

        static void Forget(RuleCondition condition)
        {
            (condition.X, condition.Y) = (null, null);
            InputsOf(condition)?.ForEach(Forget);
        }
    }

    private static bool IsInside(RuleCondition condition, RuleCondition outer) => condition == outer || (InputsOf(outer) ?? []).Any(c => IsInside(condition, c));

    /// <summary>Keeps conditions that no block uses any more as loose ones, and only those.</summary>
    private static void KeepLoose(Rule rule, params RuleCondition[] conditions)
    {
        rule.LooseConditions.AddRange(conditions.Where(c => !rule.LooseConditions.Contains(c)));
        rule.LooseConditions.RemoveAll(c => TargetsOf(rule, c).Count > 0);
    }

    /// <summary>Removes the places of all blocks, so that they are arranged anew.</summary>
    public static void ForgetPlaces(Rule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        rule.X = rule.Y = null;
        foreach (RuleNode node in AllNodes(rule))
        {
            node.X = node.Y = null;
        }
    }

    /// <summary>
    /// Gives a place to every block that has none, or to all of them, and moves a block away that another one covers, for
    /// example after a text has grown. The steps go from left to right; the conditions of a branch lie below that line and
    /// left of the input of the branch. <paramref name="sizeOf"/> gives the size of a block; null is the source.
    /// </summary>
    public static void Arrange(Rule rule, bool all, Func<RuleNode?, BlockSize>? sizeOf = null)
    {
        ArgumentNullException.ThrowIfNull(rule);
        sizeOf ??= SizeFor;
        Normalize(rule);
        if (all)
        {
            ForgetPlaces(rule);
        }

        rule.X ??= Start;
        rule.Y ??= Start;
        RuleNode[] nodes = [.. AllNodes(rule)];
        BlockSize source = sizeOf(null);
        PlaceSteps(rule.Steps, rule.X.Value + source.Width + ColumnGap, rule.Y.Value, rule.X.Value);
        foreach (RuleChain chain in rule.Loose)
        {
            PlaceSteps(chain.Steps, Start, Below(), Start);
        }

        foreach (RuleCondition condition in rule.LooseConditions)
        {
            PlaceInputs([condition], Start + WidthOf([condition]), Below());
        }

        if (Math.Min(rule.X.Value, nodes.Select(n => n.X!.Value).DefaultIfEmpty(0).Min()) is var left and < 0)
        {
            rule.X += Start - left;
            foreach (RuleNode node in nodes)
            {
                node.X += Start - left;
            }
        }

        // The later block gives way, so that a block never moves because of what follows it.
        var before = new List<(double X, double Y, BlockSize Size)> { (rule.X.Value, rule.Y.Value, source) };
        foreach (RuleNode node in nodes)
        {
            BlockSize size = sizeOf(node);
            while (before.Cast<(double X, double Y, BlockSize Size)?>().FirstOrDefault(o => Covers(o!.Value, node.X!.Value, node.Y!.Value, size)) is { } other)
            {
                double right = other.X + other.Size.Width + ColumnGap, below = other.Y + other.Size.Height + RowGap;
                (node.X, node.Y) = right - node.X!.Value < below - node.Y!.Value ? (right, node.Y!.Value) : (node.X!.Value, below);
            }

            before.Add((node.X!.Value, node.Y!.Value, size));
        }

        double Below() => nodes.Where(n => n.Y is not null).Select(n => n.Y!.Value + sizeOf(n).Height).Append(rule.Y.Value + source.Height).Max() + RowGap;

        // Returns the lower edge of what the steps need.
        double PlaceSteps(List<RuleStep> steps, double x, double y, double left)
        {
            double bottom = y;
            foreach (RuleStep step in steps)
            {
                BlockSize size = sizeOf(step);
                if (step.X is null || step.Y is null)
                {
                    Put(step, step is RuleBranch ? Math.Max(x, left + WidthOf(InputsOf(step)!) - (size.Width / 2)) : x, y);
                }

                (x, y) = (step.X!.Value + size.Width + ColumnGap, step.Y!.Value);
                bottom = Math.Max(bottom, y + size.Height);
                if (step is RuleBranch branch)
                {
                    double inputs = PlaceInputs(branch.Condition.Items, branch.X!.Value + (size.Width / 2), y + size.Height + RowGap);
                    double then = PlaceSteps(branch.Then, x, y, x);
                    double other = PlaceSteps(branch.Else, x, Math.Max(then, y + DefaultSize.Height) + RowGap, x);
                    bottom = Math.Max(bottom, Math.Max(inputs, branch.Else.Count > 0 ? other : then));
                }
            }

            return bottom;
        }

        // The conditions stand one below the other, left of "right", and each one in the middle of its own inputs.
        double PlaceInputs(List<RuleCondition> conditions, double right, double top)
        {
            double bottom = top;
            foreach (RuleCondition condition in conditions)
            {
                BlockSize size = sizeOf(condition);
                List<RuleCondition> inputs = InputsOf(condition) ?? [];
                if (condition.X is not null && condition.Y is not null)
                {
                    PlaceInputs(inputs, condition.X.Value, condition.Y.Value);
                    continue;
                }

                double x = right - ColumnGap - size.Width;
                double end = PlaceInputs(inputs, x, top);
                Put(condition, x, Math.Max(top, top + ((end - top - size.Height) / 2)));
                bottom = Math.Max(end, condition.Y!.Value + size.Height);
                top = bottom + RowGap;
            }

            return bottom;
        }

        double WidthOf(List<RuleCondition> conditions) => conditions.Select(c => sizeOf(c).Width + ColumnGap + WidthOf(InputsOf(c) ?? [])).DefaultIfEmpty(0).Max();

        void Put(RuleNode node, double x, double y)
        {
            BlockSize size = sizeOf(node);
            while (nodes.Where(n => n.X is not null && n.Y is not null).Select(n => (X: n.X!.Value, Y: n.Y!.Value, Size: sizeOf(n))).Append((X: rule.X.Value, Y: rule.Y.Value, Size: source))
                .Cast<(double X, double Y, BlockSize Size)?>().FirstOrDefault(o => Covers(o!.Value, x, y, size)) is { } other)
            {
                y = other.Y + other.Size.Height + RowGap;
            }

            (node.X, node.Y) = (x, y);
        }
    }

    private static bool Covers((double X, double Y, BlockSize Size) other, double x, double y, BlockSize size) =>
        x < other.X + other.Size.Width && other.X < x + size.Width && y < other.Y + other.Size.Height && other.Y < y + size.Height;
}
