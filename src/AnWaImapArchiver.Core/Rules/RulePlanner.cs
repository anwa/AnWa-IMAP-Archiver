using System.ComponentModel;

using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;
using AnWaImapArchiver.Core.Services;

using Microsoft.Extensions.Logging;

using MimeKit;

namespace AnWaImapArchiver.Core.Rules;

/// <summary>The dry run: finds out what the rules would do with every mail. It only reads.</summary>
public sealed class RulePlanner(IMailConnector connector, ILogger<RulePlanner> logger)
{
    private const int BatchSize = 250;
    private const int ProgressStep = 25;

    /// <summary>The enabled rules of a place. A rule with a problem would change what the later rules get, so it stops the dry run.</summary>
    public static IReadOnlyList<Rule> GetActive(IEnumerable<Rule> rules, RulePlace place)
    {
        Rule[] active = [.. RuleStore.Copy(rules).Where(r => r.IsEnabled && r.Scope.Place == place)];
        string[] problems = [.. active.SelectMany(r => RuleValidation.Check(r).Select(p => $"„{r.Name}“: {p.Text}"))];
        return problems.Length == 0 ? active : throw new RuleException(string.Join(Environment.NewLine, problems));
    }

    /// <summary>Applies the rules to the mailboxes of <paramref name="accounts"/>. An account that fails does not stop the others.</summary>
    public async Task<RulePlan> PlanServerAsync(MailArchive? archive, IEnumerable<Rule> rules, IReadOnlyList<MailAccount> accounts, RuleAccounts context, IProgress<ArchiveProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(context);
        IReadOnlyList<Rule> active = GetActive(rules, RulePlace.Server);
        DateTimeOffset now = DateTimeOffset.Now;
        var mails = new List<PlannedMail>();
        var problems = new List<string>();
        var targets = new Targets(this, archive, context);
        foreach (MailAccount account in accounts)
        {
            Rule[] own = [.. active.Where(r => IsFor(r, account.Identity))];
            if (own.Length == 0)
            {
                continue;
            }

            try
            {
                mails.AddRange(await PlanAccountAsync(archive, own, account, context, targets, now, problems, progress, cancellationToken).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is MailException or Win32Exception)
            {
                logger.LogError(ex, "The dry run failed for account {Account}.", account.Id);
                problems.Add($"{account.Name}: {ex.Message}");
            }
        }

        logger.LogInformation("Dry run of {Rules} rules on the server: {Mails} mails, {Changes} to change.", active.Count, mails.Count, mails.Count(m => m.State == PlannedState.Change));
        return new RulePlan(RulePlace.Server, active, mails, problems, now);
    }

    /// <summary>Applies the rules to mailboxes of the archive.</summary>
    public RulePlan PlanArchive(MailArchive archive, IEnumerable<Rule> rules, IReadOnlyList<ArchivedAccount> accounts, RuleAccounts context, IProgress<ArchiveProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(context);
        archive.Layout.EnsureAvailable();
        IReadOnlyList<Rule> active = GetActive(rules, RulePlace.Archive);
        DateTimeOffset now = DateTimeOffset.Now;
        var mails = new List<PlannedMail>();
        var problems = new List<string>();
        var targets = new Targets(this, archive, context);
        IReadOnlyList<IndexedFolder> all = archive.Index.GetFolders();
        foreach (ArchivedAccount account in accounts)
        {
            Rule[] own = [.. active.Where(r => IsFor(r, account.Identity))];
            Needs needs = Needs.Of(own);
            IReadOnlyDictionary<long, Dictionary<long, long>> filled = archive.Index.GetSizesByFolder(account.Identity);
            (IndexedFolder Indexed, MailFolder Folder)[] folders = [.. all.Where(f => f.AccountIdentity == account.Identity && filled.ContainsKey(f.Id)).Select(f => (f, WithRole(ArchiveMove.ToMailFolder(f))))];
            HashSet<string>? contacts = needs.Contacts ? ReadContacts(archive, account.Identity) : null;
            if (needs.Contacts && contacts is null)
            {
                problems.Add(NoSentFolder(account.Name));
            }

            for (int i = 0; i < folders.Length; i++)
            {
                (IndexedFolder indexed, MailFolder folder) = folders[i];
                Rule[] here = [.. own.Where(r => IsFor(r, folder))];
                if (here.Length == 0)
                {
                    continue;
                }

                IReadOnlyList<IndexedMessage> messages = archive.Index.Search(new SearchRequest(FolderId: indexed.Id, Limit: int.MaxValue)).Messages;
                for (int done = 0; done < messages.Count; done++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    IndexedMessage message = messages[done];
                    var facts = new MailFacts
                    {
                        Subject = message.Subject,
                        Sender = message.Sender,
                        Recipients = message.Recipients,
                        Size = message.Size,
                        Date = message.Date,
                        HasAttachments = message.HasAttachments,
                        IsContact = IsContact(contacts, message.Sender),
                    };
                    RuleDecision decision = RuleEvaluator.Decide(here, facts, now);
                    if (decision.IsUnclear && (needs.Text || needs.Headers.Count > 0))
                    {
                        // Reading a file costs time on a network drive; most mails are decided without it.
                        facts = ReadFile(archive, message, facts, needs);
                        decision = RuleEvaluator.Decide(here, facts, now);
                    }

                    (PlannedState state, IReadOnlyList<PlannedAction> actions, string? hint) =
                        // Targets in the archive are found without a server, so this never waits.
                        targets.ResolveAsync(account.Identity, RulePlace.Archive, folder, null, decision, cancellationToken).GetAwaiter().GetResult();
                    mails.Add(new PlannedMail(account.Identity, folder, 0, 0, message.Id, facts with { Text = null }, decision, state, actions, hint));
                    if ((done + 1) % BatchSize == 0 || done == messages.Count - 1)
                    {
                        progress?.Report(new ArchiveProgress($"{account.Name}, {folder.FullName}", i + 1, folders.Length, done + 1, messages.Count));
                    }
                }
            }
        }

        logger.LogInformation("Dry run of {Rules} rules in the archive: {Mails} mails, {Changes} to change.", active.Count, mails.Count, mails.Count(m => m.State == PlannedState.Change));
        return new RulePlan(RulePlace.Archive, active, mails, problems, now);
    }

    private async Task<List<PlannedMail>> PlanAccountAsync(MailArchive? archive, Rule[] rules, MailAccount account, RuleAccounts context, Targets targets, DateTimeOffset now,
        List<string> problems, IProgress<ArchiveProgress>? progress, CancellationToken cancellationToken)
    {
        await using IMailConnection connection = await connector.ConnectAsync(account, context.Password(account), cancellationToken).ConfigureAwait(false);
        IReadOnlyList<MailFolder> existing = await connection.GetFoldersAsync(cancellationToken).ConfigureAwait(false);
        targets.Add(account.Identity, existing);
        Needs needs = Needs.Of(rules);
        HashSet<string>? contacts = null;
        if (needs.Contacts)
        {
            contacts = await ReadContactsAsync(archive, connection, account.Identity, existing, cancellationToken).ConfigureAwait(false);
            if (contacts is null)
            {
                problems.Add(NoSentFolder(account.Name));
            }
        }

        var mails = new List<PlannedMail>();
        MailFolder[] folders = [.. FolderTree.Sort(existing).Where(f => f.CanOpen && rules.Any(r => IsFor(r, f)))];
        for (int i = 0; i < folders.Length; i++)
        {
            MailFolder folder = folders[i];
            Rule[] here = [.. rules.Where(r => IsFor(r, folder))];
            Needs wanted = Needs.Of(here);
            uint validity = await connection.OpenFolderAsync(folder.FullName, writable: false, cancellationToken).ConfigureAwait(false);
            IReadOnlyList<uint> uids = await connection.GetUidsAsync(cancellationToken).ConfigureAwait(false);
            int done = 0;
            foreach (uint[] batch in uids.OrderDescending().Chunk(BatchSize))
            {
                IReadOnlyList<ServerMessage> messages = await connection.GetMessagesAsync(batch, wanted.Attachments, cancellationToken).ConfigureAwait(false);
                IReadOnlyDictionary<uint, IReadOnlyDictionary<string, string?>> headers = wanted.Headers.Count == 0 ? new Dictionary<uint, IReadOnlyDictionary<string, string?>>()
                    : await connection.GetHeadersAsync(batch, wanted.Headers, cancellationToken).ConfigureAwait(false);
                foreach (ServerMessage message in messages.OrderByDescending(m => m.Uid))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var facts = new MailFacts
                    {
                        Subject = message.Subject,
                        Sender = message.Sender,
                        Recipients = message.Recipients,
                        Size = message.Size,
                        Date = message.ReceivedAt,
                        HasAttachments = wanted.Attachments ? message.HasAttachments : null,
                        IsUnread = !message.IsSeen,
                        IsFlagged = message.IsFlagged,
                        IsContact = IsContact(contacts, message.Sender),
                    };
                    if (headers.TryGetValue(message.Uid, out IReadOnlyDictionary<string, string?>? found))
                    {
                        facts = facts with { Headers = found };
                    }

                    RuleDecision decision = RuleEvaluator.Decide(here, facts, now);
                    if (decision.IsUnclear && wanted.Text)
                    {
                        // Only the mails whose text decides are loaded; reading never marks them as read.
                        facts = facts with { Text = await LoadTextAsync(connection, message.Uid, cancellationToken).ConfigureAwait(false) };
                        decision = RuleEvaluator.Decide(here, facts, now);
                    }

                    (PlannedState state, IReadOnlyList<PlannedAction> actions, string? hint) = await targets.ResolveAsync(account.Identity, RulePlace.Server, folder, message, decision, cancellationToken).ConfigureAwait(false);
                    mails.Add(new PlannedMail(account.Identity, folder, validity, message.Uid, 0, facts with { Text = null }, decision, state, actions, hint, message.MessageId) { Message = message });
                    if (++done % ProgressStep == 0 || done == uids.Count)
                    {
                        progress?.Report(new ArchiveProgress($"{account.Name}, {folder.FullName}", i + 1, folders.Length, done, uids.Count));
                    }
                }
            }
        }

        return await RemoveKnownCopiesAsync(connection, mails, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>A mail that the target folder already has is not copied again.</summary>
    private static async Task<List<PlannedMail>> RemoveKnownCopiesAsync(IMailConnection connection, List<PlannedMail> mails, CancellationToken cancellationToken)
    {
        string[] folders = [.. mails.SelectMany(m => m.Actions).Where(a => a.Action.Kind == RuleActionKind.Copy).Select(a => a.Target!.FullName).Distinct(StringComparer.Ordinal)];
        foreach (string folder in folders)
        {
            HashSet<MessageKey> present = await ServerMove.GetKeysAsync(connection, folder, cancellationToken).ConfigureAwait(false);
            for (int i = 0; i < mails.Count; i++)
            {
                PlannedMail mail = mails[i];
                if (mail.Actions.Any(IsCopyToHere) && present.Contains(MessageKey.Of(mail.Message!)))
                {
                    PlannedAction[] left = [.. mail.Actions.Where(a => !IsCopyToHere(a))];
                    mails[i] = mail with { Actions = left, State = left.Length == 0 ? PlannedState.Done : mail.State };
                }
            }

            bool IsCopyToHere(PlannedAction action) => action.Action.Kind == RuleActionKind.Copy && action.Target!.FullName == folder;
        }

        return mails;
    }

    private async Task<string?> LoadTextAsync(IMailConnection connection, uint uid, CancellationToken cancellationToken)
    {
        try
        {
            using var content = new MemoryStream();
            if (!await connection.DownloadAsync(uid, content, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            content.Position = 0;
            return MessageContent.Read(content).Body;
        }
        catch (MailException ex) when (!ex.ConnectionLost)
        {
            logger.LogWarning(ex, "The text of message {Uid} could not be loaded.", uid);
            return null;
        }
    }

    private MailFacts ReadFile(MailArchive archive, IndexedMessage message, MailFacts facts, Needs needs)
    {
        try
        {
            using FileStream file = File.OpenRead(archive.Layout.FullPath(message.Path));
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

    #region Contacts

    private static string NoSentFolder(string account) => $"{account}: Es gibt keinen Ordner für gesendete Mails, deshalb sind die Kontakte nicht bekannt.";

    private static bool? IsContact(HashSet<string>? contacts, string sender) => contacts is null ? null : AddressesOf(sender).Any(contacts.Contains);

    /// <summary>The addresses that the user has written to, or null when no sent mails of the mailbox are known.</summary>
    private static async Task<HashSet<string>?> ReadContactsAsync(MailArchive? archive, IMailConnection connection, string identity, IReadOnlyList<MailFolder> folders, CancellationToken cancellationToken)
    {
        HashSet<string>? contacts = archive is null ? null : ReadContacts(archive, identity);
        foreach (MailFolder folder in folders.Where(f => f is { Role: FolderRole.Sent, CanOpen: true }))
        {
            contacts ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            await connection.OpenFolderAsync(folder.FullName, writable: false, cancellationToken).ConfigureAwait(false);
            foreach (uint[] batch in (await connection.GetUidsAsync(cancellationToken).ConfigureAwait(false)).Chunk(BatchSize))
            {
                contacts.UnionWith((await connection.GetMessagesAsync(batch, withStructure: false, cancellationToken).ConfigureAwait(false)).SelectMany(m => AddressesOf(m.Recipients)));
            }
        }

        return contacts;
    }

    private static HashSet<string>? ReadContacts(MailArchive archive, string identity)
    {
        long[] sent = [.. archive.Index.GetFolders().Where(f => f.AccountIdentity == identity && FolderSelection.RoleFromName(f.Path[^1]) == FolderRole.Sent).Select(f => f.Id)];
        return sent.Length == 0 ? null : new HashSet<string>(archive.Index.Search(new SearchRequest(FolderIds: sent, Limit: int.MaxValue)).Messages.SelectMany(m => AddressesOf(m.Recipients)), StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> AddressesOf(string addresses) =>
        InternetAddressList.TryParse(addresses, out InternetAddressList? list) ? list.Mailboxes.Select(m => m.Address).Where(a => a.Length > 0) : [];

    #endregion

    #region Scope

    private static bool IsFor(Rule rule, string identity) => rule.Scope.Accounts.Count == 0 || rule.Scope.Accounts.Contains(identity, StringComparer.OrdinalIgnoreCase);

    private static bool IsFor(Rule rule, MailFolder folder) => rule.Scope.Folders switch
    {
        RuleFolders.Inbox => folder.Role == FolderRole.Inbox,
        RuleFolders.All => folder.Role is FolderRole.Inbox or FolderRole.None,
        _ => rule.Scope.ChosenFolders.Where(f => !string.IsNullOrWhiteSpace(f)).Any(f => Enumerable.Range(rule.Scope.WithSubfolders ? 1 : folder.Path.Count, rule.Scope.WithSubfolders ? folder.Path.Count : 1)
            .Any(depth => FolderStructure.IsSame(string.Join(FolderStructure.Separator, folder.Path.Take(depth)), f.Trim()) || IsBelowInbox(folder, depth, f.Trim()))),
    };

    /// <summary>Some servers keep all folders in the inbox; there "Rechnungen" stands for "INBOX/Rechnungen".</summary>
    private static bool IsBelowInbox(MailFolder folder, int depth, string name) =>
        depth > 1 && folder.Path[0].Equals("INBOX", StringComparison.OrdinalIgnoreCase) && FolderStructure.IsSame(string.Join(FolderStructure.Separator, folder.Path.Take(depth).Skip(1)), name);

    /// <summary>The archive does not store the role of a folder; it follows from the name.</summary>
    private static MailFolder WithRole(MailFolder folder) => folder.Role == FolderRole.None ? folder with { Role = FolderSelection.RoleFromName(folder.Path[^1]) } : folder;

    /// <summary>What has to be loaded for some rules.</summary>
    private sealed record Needs(bool Text, bool Attachments, bool Contacts, IReadOnlyCollection<string> Headers)
    {
        public static Needs Of(IEnumerable<Rule> rules)
        {
            RuleCheck[] checks = [.. rules.SelectMany(r => RuleGraph.StepsOf(r.Steps)).OfType<RuleBranch>().SelectMany(b => ChecksOf(b.Condition))];
            return new Needs(checks.Any(c => c.Property == RuleProperty.Text), checks.Any(c => c.Property == RuleProperty.Attachment), checks.Any(c => c.Property == RuleProperty.Contact),
                [.. checks.Where(c => c.Property == RuleProperty.Header).Select(c => c.Header!).Distinct(StringComparer.OrdinalIgnoreCase)]);
        }

        private static IEnumerable<RuleCheck> ChecksOf(RuleCondition condition) => condition is RuleGroup group ? group.Items.SelectMany(ChecksOf) : [(RuleCheck)condition];
    }

    #endregion

    /// <summary>Finds the folders that actions need, and what is left to do for a mail.</summary>
    private sealed class Targets(RulePlanner planner, MailArchive? archive, RuleAccounts context)
    {
        private readonly Dictionary<string, (IReadOnlyList<MailFolder>? Folders, string? Problem)> _server = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, IReadOnlyList<MailFolder>> _archive = new(StringComparer.OrdinalIgnoreCase);

        public void Add(string identity, IReadOnlyList<MailFolder> folders) => _server[identity] = (folders, null);

        public async Task<(PlannedState State, IReadOnlyList<PlannedAction> Actions, string? Hint)> ResolveAsync(string identity, RulePlace place, MailFolder folder, ServerMessage? message, RuleDecision decision, CancellationToken cancellationToken)
        {
            if (decision.IsUnclear)
            {
                return (PlannedState.Unclear, [], $"Für „{decision.Rule!.Name}“ ist nicht alles über die Mail bekannt.");
            }

            if (decision.Rule is null)
            {
                return (PlannedState.NoRule, [], null);
            }

            var actions = new List<PlannedAction>();
            foreach (RuleAction action in decision.Actions)
            {
                string mailbox = action is { Kind: RuleActionKind.Move, Account: { } other } ? other : identity;
                switch (action.Kind)
                {
                    case RuleActionKind.Keep:
                    case RuleActionKind.Flag when message is { IsFlagged: true }:
                    case RuleActionKind.MarkRead when message is { IsSeen: true }:
                        continue;
                    case RuleActionKind.Flag or RuleActionKind.MarkRead:
                        if (actions.Any(a => a.Action.Kind == action.Kind))
                        {
                            continue;
                        }

                        break;
                    case RuleActionKind.Archive when archive is null:
                        return Blocked("Es ist kein Archiv geöffnet.");
                    case RuleActionKind.Archive when string.IsNullOrWhiteSpace(action.Folder):
                        break;
                    default:
                        bool inArchive = place == RulePlace.Archive || action.Kind == RuleActionKind.Archive;
                        (IReadOnlyList<MailFolder>? folders, string? problem) = inArchive ? (GetArchive(mailbox), null) : await GetServerAsync(mailbox, cancellationToken).ConfigureAwait(false);
                        if (folders is null)
                        {
                            return Blocked(problem!);
                        }

                        MailFolder? target = action.Kind == RuleActionKind.Trash ? folders.FirstOrDefault(f => f is { Role: FolderRole.Trash, CanOpen: true }) : FolderStructure.Find(folders, action.Folder!.Trim());
                        if (target is not { CanOpen: true })
                        {
                            return Blocked(action.Kind == RuleActionKind.Trash ? "Das Konto hat keinen Papierkorb."
                                : $"Der Zielordner „{action.Folder}“ fehlt{(inArchive ? " im Archiv" : " auf dem Server")}. Er lässt sich in der Ordnerstruktur anlegen.");
                        }

                        if (!(inArchive && place == RulePlace.Server) && mailbox.Equals(identity, StringComparison.OrdinalIgnoreCase) && target.FullName == folder.FullName)
                        {
                            continue;
                        }

                        actions.Add(new PlannedAction(action, target, mailbox));
                        continue;
                }

                actions.Add(new PlannedAction(action, null, mailbox));
            }

            return (actions.Count == 0 ? PlannedState.Done : PlannedState.Change, actions, null);

            static (PlannedState, IReadOnlyList<PlannedAction>, string?) Blocked(string hint) => (PlannedState.Blocked, [], hint);
        }

        private IReadOnlyList<MailFolder> GetArchive(string identity)
        {
            if (!_archive.TryGetValue(identity, out IReadOnlyList<MailFolder>? folders))
            {
                _archive[identity] = folders = ArchiveMove.GetTargets(archive!, identity, context.Structure);
            }

            return folders;
        }

        private async Task<(IReadOnlyList<MailFolder>? Folders, string? Problem)> GetServerAsync(string identity, CancellationToken cancellationToken)
        {
            if (_server.TryGetValue(identity, out (IReadOnlyList<MailFolder>?, string?) known))
            {
                return known;
            }

            if (context.All.FirstOrDefault(a => a.Identity.Equals(identity, StringComparison.OrdinalIgnoreCase)) is not { } account)
            {
                return _server[identity] = (null, "Das Zielkonto gibt es nicht mehr.");
            }

            try
            {
                await using IMailConnection connection = await planner.Connect(account, context, cancellationToken).ConfigureAwait(false);
                return _server[identity] = (await connection.GetFoldersAsync(cancellationToken).ConfigureAwait(false), null);
            }
            catch (Exception ex) when (ex is MailException or Win32Exception)
            {
                planner.LogTarget(ex, account.Id);
                return _server[identity] = (null, $"Zielkonto „{account.Name}“: {ex.Message}");
            }
        }
    }

    private Task<IMailConnection> Connect(MailAccount account, RuleAccounts context, CancellationToken cancellationToken) => connector.ConnectAsync(account, context.Password(account), cancellationToken);

    private void LogTarget(Exception exception, Guid account) => logger.LogError(exception, "The folders of target account {Account} could not be read.", account);
}
