using System.Security.Cryptography;

using AnWaImapArchiver.Core.Mail;

using Microsoft.Extensions.Logging;

namespace AnWaImapArchiver.Core.Archive;

/// <summary>Progress within one folder of a run.</summary>
public sealed record ArchiveProgress(string Folder, int FolderNumber, int FolderCount, int Done, int Total, bool Deleting = false);

/// <summary>
/// What a run does. Without a selection it takes the folders that <see cref="FolderSelection"/> chooses. A run copies;
/// with <paramref name="DeleteOnServer"/> it moves: every mail is deleted on the server after its copy was verified.
/// </summary>
public sealed record ArchiveRequest(IReadOnlyList<MailSelection>? Selection = null, bool DeleteOnServer = false, bool DeleteEmptyFolders = false);

/// <summary>Result of a run. <c>DeletedBytes</c> is the size of the messages deleted on the server. <c>Problems</c> are German texts about folders and messages that could not be archived or deleted.</summary>
public sealed record ArchiveRunResult(int Added, int AlreadyArchived, int Failed, long Bytes, IReadOnlyList<string> Problems, int Deleted = 0, int FoldersDeleted = 0, long DeletedBytes = 0)
{
    public bool IsComplete => Failed == 0 && Problems.Count == 0;
}

/// <summary>
/// Copies or moves messages of an account into the archive. Copying only reads: folders are opened read-only and
/// nothing is marked as read. Deleting is left to <see cref="ServerDeletion"/>. A run can be stopped at any time; the next one continues where it stopped.
/// </summary>
public sealed class ArchiveRunner(IMailConnector connector, ServerDeletion deletion, ILogger<ArchiveRunner> logger)
{
    private const int BatchSize = 100;
    private const string TemporaryPrefix = "~anwa-";

    public async Task<ArchiveRunResult> RunAsync(MailArchive archive, MailAccount account, string password, ArchiveRequest request, IProgress<ArchiveProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(request);
        archive.Layout.EnsureAvailable();
        await using IMailConnection connection = await connector.ConnectAsync(account, password, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<MailFolder> all = await connection.GetFoldersAsync(cancellationToken).ConfigureAwait(false);
        MailSelection[] folders = request.Selection is { } selection ? [.. selection] : [.. all.Where(f => FolderSelection.IsArchived(account, f)).Select(f => new MailSelection(f, null, null, true))];
        string accountDirectory = archive.Layout.GetAccountDirectory(account);
        var totals = new Totals();
        logger.LogInformation("Archiving {Folders} folders of account {Account}.", folders.Length, account.Id);

        for (int i = 0; i < folders.Length; i++)
        {
            MailFolder folder = folders[i].Folder;
            try
            {
                int number = i + 1;
                await ArchiveFolderAsync(archive, account, connection, folders[i], request.DeleteOnServer, accountDirectory, totals,
                    (done, total, deleting) => progress?.Report(new ArchiveProgress(folder.FullName, number, folders.Length, done, total, deleting)), cancellationToken).ConfigureAwait(false);
            }
            catch (MailException ex) when (!ex.ConnectionLost)
            {
                logger.LogError(ex, "A folder could not be archived.");
                totals.Problems.Add($"Ordner „{folder.FullName}“: {ex.Message}");
            }
        }

        int foldersDeleted = request.DeleteOnServer && request.DeleteEmptyFolders
            ? await deletion.DeleteEmptyFoldersAsync(connection, folders, account.Id, totals.Problems, cancellationToken).ConfigureAwait(false)
            : 0;
        logger.LogInformation("Archiving finished: {Added} added, {Known} already archived, {Failed} failed, {Deleted} deleted on the server with {Bytes} bytes.", totals.Added, totals.AlreadyArchived, totals.Failed, totals.Deleted, totals.DeletedBytes);
        return new ArchiveRunResult(totals.Added, totals.AlreadyArchived, totals.Failed, totals.Bytes, totals.Problems, totals.Deleted, foldersDeleted, totals.DeletedBytes);
    }

    private async Task ArchiveFolderAsync(MailArchive archive, MailAccount account, IMailConnection connection, MailSelection selection, bool deleteOnServer, string accountDirectory,
        Totals totals, Action<int, int, bool> report, CancellationToken cancellationToken)
    {
        MailFolder folder = selection.Folder;
        report(0, 0, false);
        uint validity = await connection.OpenFolderAsync(folder.FullName, writable: false, cancellationToken).ConfigureAwait(false);
        if (selection.UidValidity is { } expected && expected != validity)
        {
            totals.Problems.Add($"Ordner „{folder.FullName}“ hat sich auf dem Server geändert. Bitte den Ordner neu laden und die Auswahl wiederholen.");
            return;
        }

        IReadOnlyList<uint> uids = await connection.GetUidsAsync(cancellationToken).ConfigureAwait(false);
        if (selection.Uids is { } chosen)
        {
            uids = [.. uids.Where(chosen.Contains)];
        }

        string directory = ArchiveLayout.GetFolderDirectory(accountDirectory, folder);
        long folderId = archive.Index.GetOrAddFolder(account.Identity, folder.FullName);
        IReadOnlyDictionary<uint, long> known = archive.Index.GetArchivedUids(folderId, validity);
        uint[] missing = [.. uids.Where(u => !known.ContainsKey(u))];
        totals.AlreadyArchived += uids.Count - missing.Length;

        // Remains of a run that was killed while it wrote a file.
        foreach (string leftover in Directory.EnumerateFiles(directory, TemporaryPrefix + "*.tmp"))
        {
            File.Delete(leftover);
        }

        int done = 0;
        int failedHere = 0;
        report(0, missing.Length, false);
        foreach (uint[] batch in missing.Chunk(BatchSize))
        {
            IReadOnlyList<ServerMessage> messages = await connection.GetMessagesAsync(batch, withStructure: false, cancellationToken).ConfigureAwait(false);
            foreach (ServerMessage message in messages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    await ArchiveMessageAsync(archive, connection, folderId, directory, validity, message, totals, cancellationToken).ConfigureAwait(false);
                }
                catch (MailException ex) when (!ex.ConnectionLost)
                {
                    logger.LogError(ex, "Message {Uid} could not be loaded.", message.Uid);
                    totals.Failed++;
                    failedHere++;
                }

                report(++done, missing.Length, false);
            }
        }

        if (failedHere > 0)
        {
            totals.Problems.Add($"Ordner „{folder.FullName}“: {failedHere} Mails konnten nicht geladen werden.");
        }

        if (deleteOnServer && uids.Count > 0)
        {
            await DeleteMovedAsync(archive, account, connection, folder, folderId, validity, uids, totals, report, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task DeleteMovedAsync(MailArchive archive, MailAccount account, IMailConnection connection, MailFolder folder, long folderId, uint validity,
        IReadOnlyList<uint> uids, Totals totals, Action<int, int, bool> report, CancellationToken cancellationToken)
    {
        if (!connection.CanDeleteSingleMessages)
        {
            totals.Problems.Add($"Ordner „{folder.FullName}“: Die Mails sind archiviert, blieben aber auf dem Server. {ServerDeletion.NoUidPlus}");
            return;
        }

        report(0, uids.Count, true);
        if (await connection.OpenFolderAsync(folder.FullName, writable: true, cancellationToken).ConfigureAwait(false) != validity)
        {
            totals.Problems.Add($"Ordner „{folder.FullName}“ hat sich auf dem Server geändert; die Mails blieben dort.");
            return;
        }

        int before = totals.Deleted;
        int kept = 0;
        foreach (uint[] batch in uids.Chunk(ServerDeletion.BatchSize))
        {
            (int deleted, int unsafeCount, long bytes) = await deletion.DeleteArchivedAsync(archive, connection, account.Id, folderId, validity, batch, null, cancellationToken).ConfigureAwait(false);
            totals.Deleted += deleted;
            totals.DeletedBytes += bytes;
            kept += unsafeCount;
            report(totals.Deleted - before + kept, uids.Count, true);
        }

        if (kept > 0)
        {
            totals.Problems.Add($"Ordner „{folder.FullName}“: {kept} Mails blieben auf dem Server, weil ihre vollständige Kopie im Archiv nicht bestätigt werden konnte.");
        }
    }

    private static async Task ArchiveMessageAsync(MailArchive archive, IMailConnection connection, long folderId, string directory, uint validity,
        ServerMessage message, Totals totals, CancellationToken cancellationToken)
    {
        string temporary = Path.Combine(directory, $"{TemporaryPrefix}{Guid.NewGuid():N}.tmp");
        try
        {
            string sha256;
            long size;
            await using (FileStream file = new(temporary, FileMode.CreateNew, FileAccess.ReadWrite))
            {
                if (!await connection.DownloadAsync(message.Uid, file, cancellationToken).ConfigureAwait(false))
                {
                    // Deleted or moved by another client in the meantime.
                    return;
                }

                size = file.Length;
                if (size == 0)
                {
                    throw new MailException("Der Server hat eine leere Mail geliefert.");
                }

                file.Flush(flushToDisk: true);
                file.Position = 0;
                sha256 = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, cancellationToken).ConfigureAwait(false));
            }

            IndexedMessage? same = archive.Index.FindByHash(folderId, sha256);
            if (same is not null)
            {
                // The same mail under a new number, for example after the provider moved the mailbox. A damaged or
                // missing file is replaced by the fresh copy.
                string existing = archive.Layout.FullPath(same.Path);
                if (!await FileHash.MatchesAsync(existing, sha256, cancellationToken).ConfigureAwait(false))
                {
                    File.Move(temporary, existing, overwrite: true);
                }

                archive.Index.LinkUid(folderId, validity, message.Uid, same.Id);
                totals.AlreadyArchived++;
                return;
            }

            MessageContent content = MessageContent.Read(temporary);
            DateTimeOffset date = content.Date ?? message.ReceivedAt ?? DateTimeOffset.Now;
            string target = Path.Combine(directory, ArchiveNames.MessageFile(date, content.Subject, validity, message.Uid, sha256));
            File.SetLastWriteTimeUtc(temporary, SafeFileTime(date));
            File.Move(temporary, target, overwrite: true);
            archive.Index.Add(folderId, archive.Layout.RelativePath(target), sha256, size, date, content,
                new MessageOrigin(validity, message.Uid, sha256[..ArchiveNames.HashPrefixLength]));
            totals.Added++;
            totals.Bytes += size;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Mails with a wrong date header may lie outside the range of file times.</summary>
    private static DateTime SafeFileTime(DateTimeOffset date) => date.Year is < 1980 or > 2100 ? DateTime.UtcNow : date.UtcDateTime;

    private sealed class Totals
    {
        public int Added;
        public int AlreadyArchived;
        public int Failed;
        public long Bytes;
        public int Deleted;
        public long DeletedBytes;
        public List<string> Problems { get; } = [];
    }
}
