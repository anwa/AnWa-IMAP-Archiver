using System.ComponentModel;

using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace AnWaImapArchiver.Core.Rules;

/// <summary>
/// Carries out mails of a dry run that the user has seen. It changes nothing itself: moving, archiving, copying and
/// flagging are left to the classes with the safety checks.
/// </summary>
public sealed class RuleRunner(IMailConnector connector, ServerMove move, ServerFlags flags, ArchiveRunner archiveRunner, ArchiveMove archiveMove, ILogger<RuleRunner> logger)
{
    private const int BatchSize = 250;

    /// <summary>Works on the given mails of a dry run on the server. An account that fails does not stop the others.</summary>
    public async Task<RuleRunResult> RunServerAsync(MailArchive? archive, IReadOnlyList<PlannedMail> mails, RuleAccounts context, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mails);
        ArgumentNullException.ThrowIfNull(context);
        var results = new List<RuleAccountResult>();
        foreach (IGrouping<string, PlannedMail> group in mails.Where(m => m.State == PlannedState.Change).GroupBy(m => m.Identity))
        {
            var totals = new Totals();
            bool cancelled = false;
            try
            {
                MailAccount account = FindAccount(context, group.Key);
                await RunAccountAsync(archive, account, [.. group], context, totals, progress, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
            }
            catch (Exception ex) when (ex is MailException or ArchiveException or IOException or UnauthorizedAccessException or SqliteException or Win32Exception)
            {
                logger.LogError(ex, "The rules stopped for an account.");
                totals.Problems.Add(ex.Message);
            }

            results.Add(totals.ToResult(group.Key));
            logger.LogInformation("Rules on the server: {Moved} moved, {Archived} archived, {Trashed} in the trash, {Copied} copied, {Flagged} flagged, {Skipped} skipped.",
                totals.Moved, totals.Archived, totals.Trashed, totals.Copied, totals.Flagged, totals.Skipped);
            if (cancelled)
            {
                return new RuleRunResult(results, true);
            }
        }

        return new RuleRunResult(results, false);
    }

    /// <summary>Moves the given mails of a dry run in the archive. <paramref name="accounts"/> are its mailboxes with their names.</summary>
    public RuleRunResult RunArchive(MailArchive archive, IReadOnlyList<PlannedMail> mails, IReadOnlyList<ArchivedAccount> accounts, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(mails);
        ArgumentNullException.ThrowIfNull(accounts);
        IndexedFolder[] folders = [.. archive.Index.GetFolders()];
        var totals = new Dictionary<string, Totals>(StringComparer.Ordinal);
        var moves = mails.Where(m => m.State == PlannedState.Change)
            .Select(m => (Mail: m, Move: m.Actions.Single(a => a.Action.Kind == RuleActionKind.Move)))
            .GroupBy(m => (Source: m.Mail.Identity, m.Move.Identity, m.Move.Target!.FullName));
        foreach (var group in moves)
        {
            if (!totals.TryGetValue(group.Key.Source, out Totals? own))
            {
                totals.Add(group.Key.Source, own = new Totals());
            }

            if (accounts.FirstOrDefault(a => a.Identity.Equals(group.Key.Identity, StringComparison.OrdinalIgnoreCase)) is not { } account)
            {
                own.Problems.Add("Das Zielkonto gibt es im Archiv nicht mehr.");
                continue;
            }

            ArchiveSelection[] selections = [.. group.GroupBy(m => m.Mail.Folder.FullName).Join(folders.Where(f => f.AccountIdentity == group.Key.Source), m => m.Key, f => f.FullName,
                (m, f) => new ArchiveSelection(f, [.. m.Select(x => x.Mail.ArchiveId)], false))];
            var steps = new Progress<MaintenanceProgress>(p => progress?.Report($"{group.Key.FullName}: {p.Done:N0} von {p.Total:N0} Mails"));
            try
            {
                MoveResult result = archiveMove.Move(archive, selections, new ArchiveTarget(account, group.Key.FullName), keepFolders: false, steps, cancellationToken);
                own.Add(result, group.Count());
                if (result.Cancelled)
                {
                    return ToResult(true);
                }
            }
            catch (ArchiveException ex)
            {
                archive.Layout.EnsureAvailable();
                logger.LogError(ex, "Archived messages could not be moved by a rule.");
                own.Problems.Add(ex.Message);
            }
        }

        return ToResult(false);

        RuleRunResult ToResult(bool cancelled) => new([.. totals.Select(t => t.Value.ToResult(t.Key))], cancelled);
    }

    private async Task RunAccountAsync(MailArchive? archive, MailAccount account, IReadOnlyList<PlannedMail> planned, RuleAccounts context, Totals totals, IProgress<string>? progress, CancellationToken cancellationToken)
    {
        string password = context.Password(account);
        progress?.Report($"{account.Name}: Mails werden noch einmal geprüft");
        List<PlannedMail> mails = await FindUnchangedAsync(account, password, planned, cancellationToken).ConfigureAwait(false);
        totals.Skipped += planned.Count - mails.Count;

        // Flags and copies come first, because afterwards the mail is no longer where the dry run has seen it.
        foreach (IGrouping<(bool Flag, bool Read), PlannedMail> group in mails.GroupBy(m => (Has(m, RuleActionKind.Flag), Has(m, RuleActionKind.MarkRead))).Where(g => g.Key != (false, false)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report($"{account.Name}: {group.Count():N0} Mails werden markiert");
            await flags.AddAsync(account, password, ToSelections(group), group.Key.Flag, group.Key.Read, cancellationToken).ConfigureAwait(false);
            totals.Flagged += group.Count();
        }

        foreach (string folder in mails.SelectMany(m => m.Actions).Where(a => a.Action.Kind == RuleActionKind.Copy).Select(a => a.Target!.FullName).Distinct(StringComparer.Ordinal).ToArray())
        {
            PlannedMail[] copies = [.. mails.Where(m => m.Actions.Any(a => a.Action.Kind == RuleActionKind.Copy && a.Target!.FullName == folder))];
            progress?.Report($"{account.Name}: {copies.Length:N0} Mails werden nach „{folder}“ kopiert");
            CopyResult result = await move.CopyAsync(account, password, ToSelections(copies), folder, cancellationToken).ConfigureAwait(false);
            totals.Copied += result.Copied;
            totals.Problems.AddRange(result.Problems);

            // Without its copy a mail stays where it is.
            HashSet<(string, uint)> failed = [.. result.Failed.SelectMany(f => f.Uids!.Select(u => (f.Folder.FullName, u)))];
            totals.Skipped += mails.RemoveAll(m => failed.Contains((m.Folder.FullName, m.Uid)));
        }

        foreach (var group in mails.Select(m => (Mail: m, Place: m.Actions.FirstOrDefault(a => a.Action.IsPlacement))).Where(m => m.Place is not null)
            .GroupBy(m => (m.Place!.Action.Kind, m.Place.Identity, Folder: m.Place.Target?.FullName)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            PlannedMail[] own = [.. group.Select(m => m.Mail)];
            MailSelection[] selections = ToSelections(own);
            string where = group.Key.Kind == RuleActionKind.Archive ? "archiviert" : $"nach „{group.Key.Folder}“ verschoben";
            var steps = new Progress<ArchiveProgress>(p => progress?.Report($"{account.Name}: Mails werden {where} – {p.Folder}: {p.Done:N0} von {p.Total:N0}"));
            if (group.Key.Kind == RuleActionKind.Archive)
            {
                await ArchiveAsync(archive ?? throw new ArchiveException("Es ist kein Archiv geöffnet."), account, password, selections, group.Key.Folder, own.Length, totals, steps, cancellationToken).ConfigureAwait(false);
                continue;
            }

            MailAccount target = FindAccount(context, group.Key.Identity);
            MoveResult result = await move.MoveAsync(account, password, selections, new MoveTarget(target, context.Password(target), group.Key.Folder), keepFolders: false, steps, cancellationToken).ConfigureAwait(false);
            totals.Add(result, own.Length, group.Key.Kind == RuleActionKind.Trash, savesSpace: target.Identity != account.Identity);
            if (result.Cancelled)
            {
                throw new OperationCanceledException(cancellationToken);
            }
        }
    }

    /// <summary>Archives with the complete check before anything is deleted on the server, then sorts the archived mails into the folder of the rule.</summary>
    private async Task ArchiveAsync(MailArchive archive, MailAccount account, string password, MailSelection[] selections, string? folder, int count, Totals totals, IProgress<ArchiveProgress> progress, CancellationToken cancellationToken)
    {
        ArchiveRunResult result = await archiveRunner.RunAsync(archive, account, password, new ArchiveRequest(selections, DeleteOnServer: true), progress, cancellationToken).ConfigureAwait(false);
        totals.Archived += result.Deleted;
        totals.Skipped += count - result.Deleted;
        totals.SavedBytes += result.DeletedBytes;
        totals.Problems.AddRange(result.Problems);
        if (folder is null)
        {
            return;
        }

        var archived = new List<ArchiveSelection>();
        foreach (MailSelection selection in selections)
        {
            long id = archive.Index.GetOrAddFolder(account.Identity, selection.Folder.FullName);
            IReadOnlyDictionary<uint, long> known = archive.Index.GetArchivedUids(id, selection.UidValidity!.Value);
            archived.Add(new ArchiveSelection(archive.Index.GetFolders().Single(f => f.Id == id), [.. selection.Uids!.Where(known.ContainsKey).Select(u => known[u]).Distinct()], false));
        }

        // The mails are safe in the archive now; a cancelled run only leaves them in the folder of the server.
        MoveResult sorted = archiveMove.Move(archive, archived, new ArchiveTarget(new ArchivedAccount(account.Identity, account.Name), folder), keepFolders: false, null, cancellationToken);
        totals.Problems.AddRange(sorted.Problems);
        if (sorted.Cancelled)
        {
            throw new OperationCanceledException(cancellationToken);
        }
    }

    /// <summary>The mails that are still as the dry run has seen them. The user may have flagged or read one since then.</summary>
    private async Task<List<PlannedMail>> FindUnchangedAsync(MailAccount account, string password, IReadOnlyList<PlannedMail> planned, CancellationToken cancellationToken)
    {
        await using IMailConnection connection = await connector.ConnectAsync(account, password, cancellationToken).ConfigureAwait(false);
        var unchanged = new List<PlannedMail>();
        foreach (IGrouping<(string FullName, uint UidValidity), PlannedMail> folder in planned.GroupBy(m => (m.Folder.FullName, m.UidValidity)))
        {
            if (await connection.OpenFolderAsync(folder.Key.FullName, writable: false, cancellationToken).ConfigureAwait(false) != folder.Key.UidValidity)
            {
                continue;
            }

            foreach (PlannedMail[] batch in folder.Chunk(BatchSize))
            {
                Dictionary<uint, ServerMessage> now = (await connection.GetMessagesAsync([.. batch.Select(m => m.Uid)], withStructure: false, cancellationToken).ConfigureAwait(false)).ToDictionary(m => m.Uid);
                unchanged.AddRange(batch.Where(m => now.TryGetValue(m.Uid, out ServerMessage? message) && message.MessageId == m.MessageId && message.Size == m.Facts.Size
                    && message.IsFlagged == m.Facts.IsFlagged && message.IsSeen != m.Facts.IsUnread));
            }
        }

        return unchanged;
    }

    private static MailAccount FindAccount(RuleAccounts context, string identity) =>
        context.All.FirstOrDefault(a => a.Identity.Equals(identity, StringComparison.OrdinalIgnoreCase)) ?? throw new MailException("Ein Konto der Regel gibt es nicht mehr.");

    private static bool Has(PlannedMail mail, RuleActionKind kind) => mail.Actions.Any(a => a.Action.Kind == kind);

    private static MailSelection[] ToSelections(IEnumerable<PlannedMail> mails) =>
        [.. mails.GroupBy(m => (m.Folder.FullName, m.UidValidity)).Select(g => new MailSelection(g.First().Folder, g.Key.UidValidity, g.Select(m => m.Uid).ToHashSet(), false))];

    private sealed class Totals
    {
        public int Moved;
        public int Archived;
        public int Trashed;
        public int Copied;
        public int Flagged;
        public int Skipped;
        public long SavedBytes;

        public List<string> Problems { get; } = [];

        public void Add(MoveResult result, int planned, bool trash = false, bool savesSpace = false)
        {
            Moved += trash ? 0 : result.Moved;
            Trashed += trash ? result.Moved : 0;
            Skipped += result.Cancelled ? result.Kept : planned - result.Moved;
            SavedBytes += savesSpace ? result.Bytes : 0;
            Problems.AddRange(result.Problems);
        }

        public RuleAccountResult ToResult(string identity) => new(identity, Moved, Archived, Trashed, Copied, Flagged, Skipped, SavedBytes, Problems);
    }
}
