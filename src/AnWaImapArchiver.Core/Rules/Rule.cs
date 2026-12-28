using System.Text.Json.Serialization;

namespace AnWaImapArchiver.Core.Rules;

/// <summary>Where the mails of a rule are.</summary>
public enum RulePlace
{
    Server,
    Archive,

    /// <summary>The mails that the list shows, on the server or in the archive. Such a rule is a filter and never runs.</summary>
    View,
}

/// <summary>Which folders of a mailbox a rule looks at.</summary>
public enum RuleFolders
{
    Inbox,

    /// <summary>The inbox and all own folders, without junk, trash, drafts and sent mails.</summary>
    All,
    Chosen,
}

public enum RuleProperty
{
    Sender,
    Recipient,
    Subject,
    Text,
    Header,
    Attachment,
    Unread,
    Flagged,

    /// <summary>The user has written to the sender before.</summary>
    Contact,
    Size,
    Age,

    /// <summary>The day on which the mail arrived.</summary>
    Date,

    /// <summary>The archive has a copy of the mail.</summary>
    Archived,
}

public enum RuleTest
{
    Contains,
    Is,
    StartsWith,
    Yes,
    No,
    Present,
    Missing,
    Greater,
    Less,

    /// <summary>From a value to another one, both included. A period can be open at one end.</summary>
    Between,
}

public enum RuleGroupMode
{
    All,
    Any,
    None,
}

public enum RuleActionKind
{
    Move,
    Copy,
    Archive,
    Trash,
    Flag,
    MarkRead,

    /// <summary>The mail stays in its folder, and no later rule applies.</summary>
    Keep,

    /// <summary>The only action of a filter: the list shows the mail.</summary>
    Show,
}

/// <summary>Mailboxes and folders of a rule. No account means all accounts.</summary>
public sealed class RuleScope
{
    public RulePlace Place { get; set; }

    /// <summary>Identities of the mailboxes.</summary>
    public List<string> Accounts { get; set; } = [];

    public RuleFolders Folders { get; set; }

    /// <summary>Folder names from the root, separated by "/", for <see cref="RuleFolders.Chosen"/>.</summary>
    public List<string> ChosenFolders { get; set; } = [];

    public bool WithSubfolders { get; set; }
}

/// <summary>
/// A rule: steps that run one after the other. The classes can be changed, because the form and the graph edit the same
/// object; a run works on a copy.
/// </summary>
public sealed class Rule
{
    public string Id { get; set; } = NewId();

    public string Name { get; set; } = string.Empty;

    public bool IsEnabled { get; set; }

    public RuleScope Scope { get; set; } = new();

    /// <summary>True for a filter of the mail list, which has the same blocks as a rule.</summary>
    [JsonIgnore]
    public bool IsFilter => Scope?.Place == RulePlace.View;

    public List<RuleStep> Steps { get; set; } = [];

    /// <summary>Blocks of the graph that are not connected with the source. They never run.</summary>
    public List<RuleChain> Loose { get; set; } = [];

    /// <summary>Conditions of the graph whose result goes nowhere. They have no effect.</summary>
    public List<RuleCondition> LooseConditions { get; set; } = [];

    /// <summary>Place of the source block in the graph.</summary>
    public double? X { get; set; }

    public double? Y { get; set; }

    /// <summary>Size of the source block when the user has changed it; otherwise it follows from the text.</summary>
    public double? Width { get; set; }

    public double? Height { get; set; }

    public static string NewId() => Guid.NewGuid().ToString("N")[..12];
}

/// <summary>Connected blocks without a connection to the source.</summary>
public sealed class RuleChain
{
    public List<RuleStep> Steps { get; set; } = [];
}

/// <summary>A block of the graph. Its place and size have no meaning for the result.</summary>
public abstract class RuleNode
{
    public string Id { get; set; } = Rule.NewId();

    public double? X { get; set; }

    public double? Y { get; set; }

    /// <summary>Size of the block when the user has changed it; otherwise it follows from the text.</summary>
    public double? Width { get; set; }

    public double? Height { get; set; }
}

/// <summary>An action or a branch.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "Type")]
[JsonDerivedType(typeof(RuleAction), "Action")]
[JsonDerivedType(typeof(RuleBranch), "Branch")]
public abstract class RuleStep : RuleNode;

public sealed class RuleAction : RuleStep
{
    public RuleActionKind Kind { get; set; }

    /// <summary>Target folder, separated by "/". Null for an archive action keeps the folder of the server.</summary>
    public string? Folder { get; set; }

    /// <summary>Identity of the mailbox that takes a moved mail; null for the same one.</summary>
    public string? Account { get; set; }

    /// <summary>True when the action decides where the mail is afterwards; it ends the evaluation of all rules.</summary>
    [JsonIgnore]
    public bool IsPlacement => Kind is RuleActionKind.Move or RuleActionKind.Archive or RuleActionKind.Trash or RuleActionKind.Keep or RuleActionKind.Show;

    [JsonIgnore]
    public bool HasFolder => Kind is RuleActionKind.Move or RuleActionKind.Copy or RuleActionKind.Archive;

    /// <summary>The actions that a place has; the first one is the default.</summary>
    public static IReadOnlyList<RuleActionKind> KindsFor(RulePlace place) => place switch
    {
        RulePlace.View => [RuleActionKind.Show],
        RulePlace.Archive => [RuleActionKind.Move, RuleActionKind.Keep],
        _ => [.. Enum.GetValues<RuleActionKind>().Where(k => k != RuleActionKind.Show)],
    };
}

/// <summary>A condition with the steps for both results. A branch is the last step of its list.</summary>
public sealed class RuleBranch : RuleStep
{
    /// <summary>
    /// The outermost group. After <see cref="RuleGraph.Normalize"/> it only holds the one condition that is connected with
    /// the block, or nothing.
    /// </summary>
    public RuleGroup Condition { get; set; } = new();

    public List<RuleStep> Then { get; set; } = [];

    public List<RuleStep> Else { get; set; } = [];
}

/// <summary>
/// A test or a group. The same object can stand in several places; in a file these are copies with the same ID.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "Type")]
[JsonDerivedType(typeof(RuleGroup), "Group")]
[JsonDerivedType(typeof(RuleCheck), "Check")]
public abstract class RuleCondition : RuleNode;

public sealed class RuleGroup : RuleCondition
{
    public RuleGroupMode Mode { get; set; }

    public List<RuleCondition> Items { get; set; } = [];
}

public sealed class RuleCheck : RuleCondition
{
    public RuleProperty Property { get; set; }

    public RuleTest Test { get; set; }

    /// <summary>Texts of which one is enough.</summary>
    public List<string> Values { get; set; } = [];

    /// <summary>Name of the header for <see cref="RuleProperty.Header"/>.</summary>
    public string? Header { get; set; }

    /// <summary>Megabytes for the size, days for the age. With <see cref="RuleTest.Between"/> the lower end.</summary>
    public double? Number { get; set; }

    /// <summary>The upper end for <see cref="RuleTest.Between"/>.</summary>
    public double? NumberTo { get; set; }

    /// <summary>First day of a period, or null when it has no beginning.</summary>
    public DateOnly? From { get; set; }

    /// <summary>Last day of a period, or null when it has no end.</summary>
    public DateOnly? To { get; set; }

    [JsonIgnore]
    public bool HasValues => Test is RuleTest.Contains or RuleTest.Is or RuleTest.StartsWith;

    [JsonIgnore]
    public bool HasNumber => Property is RuleProperty.Size or RuleProperty.Age && Test is RuleTest.Greater or RuleTest.Less or RuleTest.Between;

    /// <summary>The properties in the order in which they are offered.</summary>
    public static IReadOnlyList<RuleProperty> Properties { get; } =
    [
        RuleProperty.Subject, RuleProperty.Sender, RuleProperty.Recipient, RuleProperty.Text, RuleProperty.Date, RuleProperty.Age, RuleProperty.Size, RuleProperty.Attachment,
        RuleProperty.Unread, RuleProperty.Flagged, RuleProperty.Archived, RuleProperty.Contact, RuleProperty.Header,
    ];

    /// <summary>A new test on a property, to be filled in.</summary>
    public static RuleCheck For(RuleProperty property)
    {
        var check = new RuleCheck();
        check.ChangeTo(property);
        return check;
    }

    /// <summary>Chooses another property. Texts are kept when they fit it.</summary>
    public void ChangeTo(RuleProperty property)
    {
        bool keepsTexts = HasValues && TestsFor(property).Contains(Test);
        Property = property;
        Test = keepsTexts ? Test : TestsFor(property)[0];
        Values = keepsTexts ? Values : [];
        Header = property == RuleProperty.Header ? "List-Unsubscribe" : null;
        (Number, NumberTo, From, To) = (null, null, null, null);
    }

    /// <summary>The tests that fit a property; the first one is the default.</summary>
    public static IReadOnlyList<RuleTest> TestsFor(RuleProperty property) => property switch
    {
        RuleProperty.Sender or RuleProperty.Recipient or RuleProperty.Subject or RuleProperty.Text => [RuleTest.Contains, RuleTest.Is, RuleTest.StartsWith],
        RuleProperty.Header => [RuleTest.Present, RuleTest.Missing, RuleTest.Contains],
        RuleProperty.Size or RuleProperty.Age => [RuleTest.Greater, RuleTest.Less, RuleTest.Between],
        RuleProperty.Date => [RuleTest.Between],
        _ => [RuleTest.Yes, RuleTest.No],
    };
}
