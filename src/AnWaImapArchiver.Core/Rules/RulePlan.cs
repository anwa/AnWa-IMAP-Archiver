using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;

namespace AnWaImapArchiver.Core.Rules;

/// <summary>What a run would do with a mail.</summary>
public enum PlannedState
{
    /// <summary>No rule applies; the mail stays.</summary>
    NoRule,
    Change,

    /// <summary>A rule applies, but everything is as it wants it.</summary>
    Done,

    /// <summary>Something that decides is not known, so the mail is not touched.</summary>
    Unclear,

    /// <summary>The rule cannot be carried out, for example because the target folder is missing.</summary>
    Blocked,
}

/// <summary>An action with the folder and mailbox that it needs. <c>Identity</c> is the mailbox of the target.</summary>
public sealed record PlannedAction(RuleAction Action, MailFolder? Target, string Identity);

/// <summary>
/// A mail in the dry run. <c>Uid</c> and <c>UidValidity</c> name it on the server, <c>ArchiveId</c> in the archive.
/// <c>Hint</c> is a German text for a mail that is unclear or blocked. The text of the mail is not kept, because a mailbox can hold very many.
/// </summary>
public sealed record PlannedMail(string Identity, MailFolder Folder, uint UidValidity, uint Uid, long ArchiveId, MailFacts Facts, RuleDecision Decision,
    PlannedState State, IReadOnlyList<PlannedAction> Actions, string? Hint, string? MessageId = null)
{
    internal ServerMessage? Message { get; init; }
}

/// <summary>Result of a dry run. <c>Rules</c> are the enabled rules as they were then; <c>Problems</c> are German texts.</summary>
public sealed record RulePlan(RulePlace Place, IReadOnlyList<Rule> Rules, IReadOnlyList<PlannedMail> Mails, IReadOnlyList<string> Problems, DateTimeOffset CreatedAt);

/// <summary>Accounts and passwords for a dry run and a run. <c>All</c> are the accounts that can be a target.</summary>
public sealed record RuleAccounts(IReadOnlyList<MailAccount> All, Func<MailAccount, string> Password)
{
    /// <summary>Folders that are offered in the archive although they are empty.</summary>
    public IReadOnlyList<PlannedFolder> Structure { get; init; } = [];
}

/// <summary>Result of a run for one mailbox. <c>SavedBytes</c> is the space saved on the server.</summary>
public sealed record RuleAccountResult(string Identity, int Moved, int Archived, int Trashed, int Copied, int Flagged, int Skipped, long SavedBytes, IReadOnlyList<string> Problems)
{
    public int Changed => Moved + Archived + Trashed + Copied + Flagged;
}

public sealed record RuleRunResult(IReadOnlyList<RuleAccountResult> Accounts, bool Cancelled)
{
    public bool IsComplete => !Cancelled && Accounts.All(a => a.Problems.Count == 0);
}
