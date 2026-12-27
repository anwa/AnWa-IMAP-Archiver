using Microsoft.Extensions.Logging;

namespace AnWaImapArchiver.Core.Archive;

/// <summary>Number of processed files; <c>Total</c> is 0 while it is not known.</summary>
public sealed record MaintenanceProgress(int Done, int Total);

/// <summary>Result of a check: intact files, and paths of missing and changed ones.</summary>
public sealed record VerifyResult(int Intact, IReadOnlyList<string> Missing, IReadOnlyList<string> Changed);

/// <summary>Result of a rebuild. <c>Changed</c> files no longer have the content they were archived with.</summary>
public sealed record RebuildResult(int Messages, IReadOnlyList<string> Changed);

/// <summary>Checks the archive files and rebuilds the index from them.</summary>
public sealed class ArchiveMaintenance(ILogger<ArchiveMaintenance> logger)
{
    /// <summary>
    /// Compares every file with its checksum. Missing files leave the index; missing and changed messages are loaded
    /// again by the next run when the server still has them.
    /// </summary>
    public async Task<VerifyResult> VerifyAsync(MailArchive archive, IProgress<MaintenanceProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(archive);
        archive.Layout.EnsureAvailable();
        IReadOnlyList<IndexedMessage> messages = archive.Index.GetAll();
        var missing = new List<IndexedMessage>();
        var changed = new List<IndexedMessage>();
        for (int i = 0; i < messages.Count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string path = archive.Layout.FullPath(messages[i].Path);
            if (!File.Exists(path))
            {
                missing.Add(messages[i]);
            }
            else if (!await FileHash.MatchesAsync(path, messages[i].Sha256, cancellationToken).ConfigureAwait(false))
            {
                changed.Add(messages[i]);
            }

            progress?.Report(new MaintenanceProgress(i + 1, messages.Count));
        }

        // A network drive that went away during the check must not look like deleted files.
        archive.Layout.EnsureAvailable();
        missing.ForEach(m => archive.Index.Remove(m.Id));
        changed.ForEach(m => archive.Index.UnlinkUids(m.Id));
        logger.LogInformation("Archive checked: {Count} files, {Missing} missing, {Changed} changed.", messages.Count, missing.Count, changed.Count);
        return new VerifyResult(messages.Count - missing.Count - changed.Count, [.. missing.Select(m => m.Path)], [.. changed.Select(m => m.Path)]);
    }

    /// <summary>
    /// Permanently deletes messages from the archive at the user's explicit request; returns the number of deleted
    /// messages. A message whose file cannot be deleted stays in the index.
    /// </summary>
    public int Delete(MailArchive archive, IReadOnlyCollection<long> messageIds, IProgress<MaintenanceProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(messageIds);
        archive.Layout.EnsureAvailable();
        int done = 0;
        foreach (long id in messageIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (archive.Index.Get(id) is { } message)
            {
                string path = archive.Layout.FullPath(message.Path);
                if (File.Exists(path))
                {
                    File.Delete(path);
                }

                archive.Index.Remove(id);
                done++;
            }

            progress?.Report(new MaintenanceProgress(done, messageIds.Count));
        }

        logger.LogInformation("Deleted {Count} messages from the archive.", done);
        return done;
    }

    /// <summary>Builds the index anew from the files of the archive.</summary>
    public async Task<RebuildResult> RebuildAsync(MailArchive archive, IProgress<MaintenanceProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(archive);
        archive.Layout.EnsureAvailable();
        archive.Index.Clear();
        int count = 0;
        var changed = new List<string>();
        var moved = new List<(long Folder, MovedMessage Message)>();
        foreach ((ArchivedAccount account, string accountDirectory) in archive.Layout.GetAccounts().ToList())
        {
            foreach ((ArchivedFolder folder, string directory) in ArchiveLayout.GetFolders(accountDirectory).ToList())
            {
                long folderId = archive.Index.GetOrAddFolder(account.Identity, folder.FullName);
                moved.AddRange(ArchiveLayout.GetMoved(directory).Select(m => (folderId, m)));
                foreach (string file in Directory.EnumerateFiles(directory, "*.eml"))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string sha256 = await FileHash.ComputeAsync(file, cancellationToken).ConfigureAwait(false);
                    MessageOrigin? origin = ArchiveNames.ParseMessageFile(Path.GetFileName(file));
                    string path = archive.Layout.RelativePath(file);
                    if (origin is not null && !sha256.StartsWith(origin.HashPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        // Without the link the next run loads the original again, and clean-up never relies on this file.
                        changed.Add(path);
                        origin = null;
                    }

                    if (origin is { Uid: 0 })
                    {
                        // Moved in the archive; the old folder knows the number.
                        origin = null;
                    }

                    MessageContent content = MessageContent.Read(file);
                    var info = new FileInfo(file);
                    archive.Index.Add(folderId, path, sha256, info.Length, content.Date ?? info.LastWriteTime, content, origin);
                    count++;
                    progress?.Report(new MaintenanceProgress(count, 0));
                }
            }
        }

        foreach (IGrouping<(long Folder, uint Validity), (long Folder, MovedMessage Message)> group in moved.GroupBy(m => (m.Folder, m.Message.UidValidity)))
        {
            IReadOnlyDictionary<uint, long> known = archive.Index.GetArchivedUids(group.Key.Folder, group.Key.Validity);
            foreach (MovedMessage message in group.Select(m => m.Message).Where(m => !known.ContainsKey(m.Uid)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (archive.Index.FindByHash(message.Sha256) is { } found)
                {
                    archive.Index.LinkUid(group.Key.Folder, message.UidValidity, message.Uid, found.Id);
                }
            }
        }

        archive.Index.MarkComplete();
        logger.LogInformation("Index rebuilt: {Count} messages, {Changed} changed files.", count, changed.Count);
        return new RebuildResult(count, changed);
    }
}
