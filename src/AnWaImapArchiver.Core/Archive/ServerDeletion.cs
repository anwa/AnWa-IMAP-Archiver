using System.Security.Cryptography;

using AnWaImapArchiver.Core.Mail;

using Microsoft.Extensions.Logging;

namespace AnWaImapArchiver.Core.Archive;

/// <summary>Result of a permanent deletion. <c>Bytes</c> is the size of the deleted messages on the server; <c>Problems</c> are German texts.</summary>
public sealed record DeletionResult(int Deleted, int FoldersDeleted, bool Cancelled, IReadOnlyList<string> Problems, long Bytes);

/// <summary>
/// The only code that deletes on the server. It deletes archived mails after it has verified their copy, mails that
/// <see cref="ServerMove"/> has copied and verified, mails that the user has chosen for permanent deletion, and empty
/// folders when the user has asked for that. It also removes the subscriptions of folders that no longer exist.
/// </summary>
public sealed class ServerDeletion(IMailConnector connector, ILogger<ServerDeletion> logger)
{
    public const int BatchSize = 50;
    public const string NoUidPlus = "Der Server kann einzelne Mails nicht gezielt löschen (UIDPLUS fehlt).";

    /// <summary>
    /// Deletes those of the given messages whose complete copy is in the archive and that meet the condition. The folder
    /// is open and writable. Returns the number and size of the deleted messages and the number of messages that stayed.
    /// </summary>
    internal async Task<(int Deleted, int Kept, long Bytes)> DeleteArchivedAsync(MailArchive archive, IMailConnection connection, Guid accountId, long folderId, uint uidValidity,
        IReadOnlyList<uint> uids, Func<ServerMessage, bool>? condition, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<uint, long> archived = archive.Index.GetArchivedUids(folderId, uidValidity);
        var verified = new List<uint>();
        long bytes = 0;
        IReadOnlyList<ServerMessage> messages = await connection.GetMessagesAsync(uids, withStructure: false, cancellationToken).ConfigureAwait(false);
        foreach (ServerMessage message in messages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (condition?.Invoke(message) != false
                && archived.TryGetValue(message.Uid, out long id)
                && archive.Index.Get(id) is { } indexed
                && await IsCompleteAsync(archive, connection, message, indexed, cancellationToken).ConfigureAwait(false))
            {
                verified.Add(message.Uid);
                bytes += message.Size;
            }
        }

        await DeleteAsync(connection, accountId, uidValidity, verified, bytes, "archived").ConfigureAwait(false);
        return (verified.Count, messages.Count - verified.Count, bytes);
    }

    /// <summary>Permanently deletes the chosen mails, archived or not. The user has confirmed the selection.</summary>
    public async Task<DeletionResult> DeletePermanentlyAsync(MailAccount account, string password, IReadOnlyList<MailSelection> selections, bool deleteEmptyFolders,
        IProgress<ArchiveProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(selections);
        if (selections.Any(s => s.Uids is null || s.UidValidity is null))
        {
            throw new ArgumentException("A permanent deletion needs the exact messages the user has seen.", nameof(selections));
        }

        var problems = new List<string>();
        int deleted = 0, folders = 0;
        long bytes = 0;
        try
        {
            await using IMailConnection connection = await connector.ConnectAsync(account, password, cancellationToken).ConfigureAwait(false);
            if (!connection.CanDeleteSingleMessages)
            {
                throw new MailException(NoUidPlus);
            }

            await connection.GetFoldersAsync(cancellationToken).ConfigureAwait(false);
            for (int i = 0; i < selections.Count; i++)
            {
                MailSelection selection = selections[i];
                try
                {
                    if (await connection.OpenFolderAsync(selection.Folder.FullName, writable: true, cancellationToken).ConfigureAwait(false) != selection.UidValidity)
                    {
                        problems.Add($"Ordner „{selection.Folder.FullName}“ hat sich auf dem Server geändert; dort wurde nichts gelöscht.");
                        continue;
                    }

                    HashSet<uint> present = [.. await connection.GetUidsAsync(cancellationToken).ConfigureAwait(false)];
                    uint[] uids = [.. selection.Uids!.Where(present.Contains).Order()];
                    int done = 0;
                    foreach (uint[] batch in uids.Chunk(BatchSize))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        long size = (await connection.GetSizesAsync(batch, cancellationToken).ConfigureAwait(false)).Values.Sum();
                        await DeleteAsync(connection, account.Id, selection.UidValidity!.Value, batch, size, "chosen").ConfigureAwait(false);
                        bytes += size;
                        deleted += batch.Length;
                        done += batch.Length;
                        progress?.Report(new ArchiveProgress(selection.Folder.FullName, i + 1, selections.Count, done, uids.Length, true));
                    }
                }
                catch (MailException ex) when (!ex.ConnectionLost)
                {
                    logger.LogError(ex, "Messages of a folder could not be deleted.");
                    problems.Add($"Ordner „{selection.Folder.FullName}“: {ex.Message}");
                }
            }

            if (deleteEmptyFolders)
            {
                folders = await DeleteEmptyFoldersAsync(connection, selections, account.Id, problems, cancellationToken).ConfigureAwait(false);
            }

            return new DeletionResult(deleted, folders, false, problems, bytes);
        }
        catch (OperationCanceledException)
        {
            return new DeletionResult(deleted, folders, true, problems, bytes);
        }
        catch (MailException ex)
        {
            logger.LogError(ex, "The deletion stopped after {Deleted} messages.", deleted);
            problems.Add(ex.Message);
            return new DeletionResult(deleted, folders, false, problems, bytes);
        }
    }

    /// <summary>
    /// Deletes completely chosen folders that are empty now, subfolders first. The inbox, special folders and folders
    /// with subfolders stay.
    /// </summary>
    internal async Task<int> DeleteEmptyFoldersAsync(IMailConnection connection, IReadOnlyList<MailSelection> selections, Guid accountId, List<string> problems, CancellationToken cancellationToken)
    {
        IReadOnlyList<MailFolder> current = await connection.GetFoldersAsync(cancellationToken).ConfigureAwait(false);
        List<MailFolder> remaining = [.. current];
        int deleted = 0;
        foreach (MailFolder folder in selections.Where(s => s.IsWholeFolder).Select(s => s.Folder).OrderByDescending(f => f.Path.Count))
        {
            if (folder.Role != FolderRole.None || remaining.All(f => f.FullName != folder.FullName) || remaining.Any(f => IsBelow(f, folder)))
            {
                continue;
            }

            try
            {
                await connection.OpenFolderAsync(folder.FullName, writable: false, cancellationToken).ConfigureAwait(false);
                if ((await connection.GetUidsAsync(cancellationToken).ConfigureAwait(false)).Count > 0)
                {
                    continue;
                }

                await connection.DeleteFolderAsync(folder.FullName, cancellationToken).ConfigureAwait(false);
                remaining.RemoveAll(f => f.FullName == folder.FullName);
                deleted++;
                logger.LogInformation("Deleted an empty folder on the server for account {Account}.", accountId);
            }
            catch (MailException ex) when (!ex.ConnectionLost)
            {
                logger.LogError(ex, "A folder could not be deleted.");
                problems.Add($"Ordner „{folder.FullName}“ konnte nicht gelöscht werden: {ex.Message}");
            }
        }

        return deleted;
    }

    /// <summary>
    /// Unsubscribes folders that no longer exist, so that other mail programs stop showing them. Folders and mails are
    /// not changed.
    /// </summary>
    public async Task<int> RemoveStaleSubscriptionsAsync(MailAccount account, string password, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        IMailConnection connection = await connector.ConnectAsync(account, password, cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            int count = await connection.UnsubscribeMissingFoldersAsync(cancellationToken).ConfigureAwait(false);
            logger.LogInformation("Unsubscribed {Count} missing folders on the server for account {Account}.", count, account.Id);
            return count;
        }
    }

    internal static bool HasSameMessageId(ServerMessage message, IndexedMessage indexed) =>
        Normalize(message.MessageId) is { Length: > 0 } id && id == Normalize(indexed.MessageId);

    /// <summary>
    /// True when the archive holds the complete mail with all attachments. The file must have the checksum it was
    /// archived with, and it must be the mail on the server: same Message-ID and same size. Where a server gives no
    /// Message-ID or another size, the mail is loaded once more and compared byte by byte through its checksum.
    /// </summary>
    private static async Task<bool> IsCompleteAsync(MailArchive archive, IMailConnection connection, ServerMessage message, IndexedMessage indexed, CancellationToken cancellationToken)
    {
        string path = archive.Layout.FullPath(indexed.Path);
        if (!await FileHash.MatchesAsync(path, indexed.Sha256, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        if (HasSameMessageId(message, indexed) && message.Size == new FileInfo(path).Length)
        {
            return true;
        }

        using var hash = SHA256.Create();
        await using (var sink = new CryptoStream(Stream.Null, hash, CryptoStreamMode.Write))
        {
            if (!await connection.DownloadAsync(message.Uid, sink, cancellationToken).ConfigureAwait(false))
            {
                return false;
            }
        }

        return Convert.ToHexStringLower(hash.Hash!) == indexed.Sha256;
    }

    /// <summary>Deletes the originals of mails whose copy at the new place <see cref="ServerMove"/> has just verified.</summary>
    internal Task DeleteMovedAsync(IMailConnection connection, Guid accountId, uint uidValidity, IReadOnlyList<uint> uids, long bytes) =>
        DeleteAsync(connection, accountId, uidValidity, uids, bytes, "moved");

    /// <summary>Deletes copies that <see cref="ServerMove"/> has just created and that differ from their original, which stays.</summary>
    internal Task DeleteWrongCopiesAsync(IMailConnection connection, Guid accountId, uint uidValidity, IReadOnlyList<uint> uids) =>
        DeleteAsync(connection, accountId, uidValidity, uids, 0, "wrongly copied");

    private async Task DeleteAsync(IMailConnection connection, Guid accountId, uint uidValidity, IReadOnlyList<uint> uids, long bytes, string reason)
    {
        if (uids.Count == 0)
        {
            return;
        }

        // Not cancellable: a started deletion is finished, so that the count stays right.
        await connection.DeleteAsync(uids, CancellationToken.None).ConfigureAwait(false);
        logger.LogInformation("Deleted {Count} {Reason} messages with {Bytes} bytes on the server for account {Account}, UIDVALIDITY {Validity}, UIDs {Uids}.",
            uids.Count, reason, bytes, accountId, uidValidity, string.Join(',', uids));
    }

    private static bool IsBelow(MailFolder folder, MailFolder parent) => folder.Path.Count > parent.Path.Count && folder.Path.Take(parent.Path.Count).SequenceEqual(parent.Path);

    private static string? Normalize(string? messageId) => messageId?.Trim().Trim('<', '>');
}
