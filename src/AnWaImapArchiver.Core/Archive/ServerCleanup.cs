using AnWaImapArchiver.Core.Mail;

using Microsoft.Extensions.Logging;

namespace AnWaImapArchiver.Core.Archive;

/// <summary>Which archived messages may be deleted on the server.</summary>
public sealed record CleanupOptions(DateTimeOffset ReceivedBefore, bool KeepFlagged = true, bool KeepUnread = true);

/// <summary>A server message that is archived and may be deleted.</summary>
public sealed record CleanupCandidate(string Folder, uint UidValidity, ServerMessage Message, long ArchivedMessage);

/// <summary>Preview of a clean-up: the candidates, and how many old messages stay for which reason.</summary>
public sealed record CleanupPlan(CleanupOptions Options, IReadOnlyList<CleanupCandidate> Candidates, int KeptFlagged, int KeptUnread, int NotArchived);

/// <summary>Result of a clean-up. <c>Skipped</c> messages no longer met the conditions and stayed on the server.</summary>
public sealed record CleanupResult(int Deleted, int Skipped, bool Cancelled, string? Problem);

/// <summary>
/// Deletes archived messages on the server. It is the only code that changes the server, runs only for a plan that the
/// user has seen and confirmed, and checks every message again immediately before it is deleted: the archived file is
/// intact and the server message is still the same one.
/// </summary>
public sealed class ServerCleanup(IMailConnector connector, ILogger<ServerCleanup> logger)
{
    private const int FetchSize = 500;
    private const int DeleteSize = 50;

    /// <summary>Finds the messages that may be deleted, without changing anything.</summary>
    public async Task<CleanupPlan> PlanAsync(MailArchive archive, MailAccount account, string password, CleanupOptions options, IProgress<ArchiveProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(options);
        archive.Layout.EnsureAvailable();
        await using IMailConnection connection = await connector.ConnectAsync(account, password, cancellationToken).ConfigureAwait(false);
        EnsureCanDelete(connection);

        IReadOnlyList<MailFolder> onServer = await connection.GetFoldersAsync(cancellationToken).ConfigureAwait(false);
        HashSet<string> available = [.. onServer.Where(f => f.CanOpen).Select(f => f.FullName)];
        IndexedFolder[] folders = [.. archive.Index.GetFolders().Where(f => f.AccountIdentity == account.Identity && available.Contains(f.FullName))];
        var candidates = new List<CleanupCandidate>();
        int flagged = 0, unread = 0, notArchived = 0;
        for (int i = 0; i < folders.Length; i++)
        {
            IndexedFolder folder = folders[i];
            uint validity = await connection.OpenFolderAsync(folder.FullName, writable: false, cancellationToken).ConfigureAwait(false);
            IReadOnlyDictionary<uint, long> archived = archive.Index.GetArchivedUids(folder.Id, validity);
            IReadOnlyList<uint> uids = await connection.GetUidsAsync(cancellationToken).ConfigureAwait(false);
            int done = 0;
            foreach (uint[] batch in uids.Chunk(FetchSize))
            {
                foreach (ServerMessage message in await connection.GetMessagesAsync(batch, cancellationToken).ConfigureAwait(false))
                {
                    if (!IsOldEnough(message, options))
                    {
                        continue;
                    }

                    if (!archived.TryGetValue(message.Uid, out long id) || archive.Index.Get(id) is not { } indexed || !IsSameMessage(message, indexed))
                    {
                        notArchived++;
                    }
                    else if (options.KeepFlagged && message.IsFlagged)
                    {
                        flagged++;
                    }
                    else if (options.KeepUnread && !message.IsSeen)
                    {
                        unread++;
                    }
                    else
                    {
                        candidates.Add(new CleanupCandidate(folder.FullName, validity, message, id));
                    }
                }

                done += batch.Length;
                progress?.Report(new ArchiveProgress(folder.FullName, i + 1, folders.Length, done, uids.Count));
            }
        }

        return new CleanupPlan(options, candidates, flagged, unread, notArchived);
    }

    /// <summary>Deletes the candidates of a confirmed plan.</summary>
    public async Task<CleanupResult> ExecuteAsync(MailArchive archive, MailAccount account, string password, CleanupPlan plan, IProgress<ArchiveProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(plan);
        archive.Layout.EnsureAvailable();
        int deleted = 0, processed = 0;
        try
        {
            await using IMailConnection connection = await connector.ConnectAsync(account, password, cancellationToken).ConfigureAwait(false);
            EnsureCanDelete(connection);
            IGrouping<(string Folder, uint UidValidity), CleanupCandidate>[] groups = [.. plan.Candidates.GroupBy(c => (c.Folder, c.UidValidity))];
            for (int i = 0; i < groups.Length; i++)
            {
                uint validity = await connection.OpenFolderAsync(groups[i].Key.Folder, writable: true, cancellationToken).ConfigureAwait(false);
                if (validity != groups[i].Key.UidValidity)
                {
                    logger.LogWarning("The message numbers of a folder have changed since the preview; the folder is skipped.");
                    processed += groups[i].Count();
                    continue;
                }

                foreach (CleanupCandidate[] batch in groups[i].Chunk(DeleteSize))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    List<uint> confirmed = await ConfirmAsync(archive, connection, plan.Options, batch, cancellationToken).ConfigureAwait(false);
                    if (confirmed.Count > 0)
                    {
                        // Not cancellable: a started deletion is finished, so that the count stays right.
                        await connection.DeleteAsync(confirmed, CancellationToken.None).ConfigureAwait(false);
                        deleted += confirmed.Count;
                        logger.LogInformation("Deleted {Count} archived messages on the server for account {Account}, UIDVALIDITY {Validity}, UIDs {Uids}.",
                            confirmed.Count, account.Id, validity, string.Join(',', confirmed));
                    }

                    processed += batch.Length;
                    progress?.Report(new ArchiveProgress(groups[i].Key.Folder, i + 1, groups.Length, processed, plan.Candidates.Count));
                }
            }

            return new CleanupResult(deleted, plan.Candidates.Count - deleted, false, null);
        }
        catch (OperationCanceledException)
        {
            return new CleanupResult(deleted, plan.Candidates.Count - deleted, true, null);
        }
        catch (Exception ex) when (ex is MailException or IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "The clean-up stopped after {Deleted} messages.", deleted);
            return new CleanupResult(deleted, plan.Candidates.Count - deleted, false, ex.Message);
        }
    }

    private static async Task<List<uint>> ConfirmAsync(MailArchive archive, IMailConnection connection, CleanupOptions options, CleanupCandidate[] batch, CancellationToken cancellationToken)
    {
        IReadOnlyList<ServerMessage> current = await connection.GetMessagesAsync([.. batch.Select(c => c.Message.Uid)], cancellationToken).ConfigureAwait(false);
        Dictionary<uint, ServerMessage> byUid = current.ToDictionary(m => m.Uid);
        var confirmed = new List<uint>();
        foreach (CleanupCandidate candidate in batch)
        {
            if (byUid.TryGetValue(candidate.Message.Uid, out ServerMessage? message)
                && IsOldEnough(message, options)
                && !(options.KeepFlagged && message.IsFlagged)
                && !(options.KeepUnread && !message.IsSeen)
                && archive.Index.Get(candidate.ArchivedMessage) is { } indexed
                && IsSameMessage(message, indexed)
                && await FileHash.MatchesAsync(archive.Layout.FullPath(indexed.Path), indexed.Sha256, cancellationToken).ConfigureAwait(false))
            {
                confirmed.Add(message.Uid);
            }
        }

        return confirmed;
    }

    /// <summary>The age counts from the arrival on the server, because the date header is set by the sender.</summary>
    private static bool IsOldEnough(ServerMessage message, CleanupOptions options) => message.ReceivedAt is { } received && received < options.ReceivedBefore;

    /// <summary>
    /// Compares the Message-ID, in case a server uses the same numbers for another message. Mails without a Message-ID
    /// cannot be compared and stay on the server.
    /// </summary>
    private static bool IsSameMessage(ServerMessage message, IndexedMessage indexed) =>
        Normalize(message.MessageId) is { Length: > 0 } id && id == Normalize(indexed.MessageId);

    private static string? Normalize(string? messageId) => messageId?.Trim().Trim('<', '>');

    private static void EnsureCanDelete(IMailConnection connection)
    {
        if (!connection.CanDeleteSingleMessages)
        {
            throw new MailException("Der Server kann einzelne Mails nicht gezielt löschen (UIDPLUS fehlt). Das Aufräumen ist für dieses Konto nicht möglich.");
        }
    }
}
