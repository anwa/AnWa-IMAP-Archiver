using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;

using Microsoft.Extensions.Logging;

using MimeKit;

namespace AnWaImapArchiver.Core.Rules;

/// <summary>What has to be loaded for some rules.</summary>
internal sealed record RuleNeeds(bool Text, bool Attachments, bool Contacts, bool Archived, IReadOnlyCollection<string> Headers)
{
    public static RuleNeeds Of(IEnumerable<Rule> rules)
    {
        RuleCheck[] checks = [.. rules.SelectMany(r => RuleGraph.StepsOf(r.Steps)).OfType<RuleBranch>().SelectMany(b => ChecksOf(b.Condition))];
        return new RuleNeeds(checks.Any(c => c.Property == RuleProperty.Text), checks.Any(c => c.Property == RuleProperty.Attachment), checks.Any(c => c.Property == RuleProperty.Contact), checks.Any(c => c.Property == RuleProperty.Archived),
            [.. checks.Where(c => c.Property == RuleProperty.Header).Select(c => c.Header!).Distinct(StringComparer.OrdinalIgnoreCase)]);
    }

    private static IEnumerable<RuleCheck> ChecksOf(RuleCondition condition) => condition is RuleGroup group ? group.Items.SelectMany(ChecksOf) : [(RuleCheck)condition];
}

/// <summary>Reads what a rule or a filter needs to know from the archive. It never writes.</summary>
internal static class MailFactsReader
{
    /// <summary>Adds the headers and the text of an archived mail, as far as they are needed.</summary>
    public static MailFacts ReadFile(MailArchive archive, string path, MailFacts facts, RuleNeeds needs, ILogger logger)
    {
        try
        {
            using FileStream file = File.OpenRead(archive.Layout.FullPath(path));
            if (needs.Headers.Count > 0 && MessageContent.ReadHeaders(file, needs.Headers) is { } headers)
            {
                facts = facts with { Headers = headers };
            }

            if (needs.Text)
            {
                file.Position = 0;
                facts = facts with { Text = MessageContent.Read(file).Body };
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A network drive that went away would fail for every mail.
            archive.Layout.EnsureAvailable();
            logger.LogWarning(ex, "An archived message could not be read.");
        }

        return facts;
    }

    public static bool? IsContact(IReadOnlySet<string>? contacts, string sender) => contacts is null ? null : AddressesOf(sender).Any(contacts.Contains);

    /// <summary>The recipients of the archived sent mails, or null when the mailbox has no such folder there.</summary>
    public static HashSet<string>? ReadContacts(MailArchive archive, string identity)
    {
        long[] sent = [.. archive.Index.GetFolders().Where(f => f.AccountIdentity == identity && FolderSelection.RoleFromName(f.Path[^1]) == FolderRole.Sent).Select(f => f.Id)];
        return sent.Length == 0 ? null : new HashSet<string>(archive.Index.Search(new SearchRequest(FolderIds: sent, Limit: int.MaxValue)).Messages.SelectMany(m => AddressesOf(m.Recipients)), StringComparer.OrdinalIgnoreCase);
    }

    public static IEnumerable<string> AddressesOf(string addresses) =>
        InternetAddressList.TryParse(addresses, out InternetAddressList? list) ? list.Mailboxes.Select(m => m.Address).Where(a => a.Length > 0) : [];
}
