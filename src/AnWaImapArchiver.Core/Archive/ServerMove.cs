using System.Security.Cryptography;

using AnWaImapArchiver.Core.Mail;

using Microsoft.Extensions.Logging;

namespace AnWaImapArchiver.Core.Archive;

/// <summary>
/// Where mails are moved to. <c>Folder</c> is the full name of a folder or null for the top level; <c>NewFolder</c> is
/// the name of a folder that is created below it when it does not exist.
/// </summary>
public sealed record MoveTarget(MailAccount Account, string Password, string? Folder, string? NewFolder = null);

/// <summary>
/// Result of a move. <c>Kept</c> messages stayed where they were; <c>FoldersMoved</c> counts the folders that no longer
/// exist at their old place. <c>Bytes</c> is the size of the moved messages; <c>Problems</c> are German texts.
/// </summary>
public sealed record MoveResult(int Moved, int Kept, int FoldersMoved, long Bytes, bool Cancelled, IReadOnlyList<string> Problems)
{
    public bool IsComplete => !Cancelled && Kept == 0 && Problems.Count == 0;
}

/// <summary>Result of copying within a mailbox. <c>Failed</c> holds the mails whose copy is not certain; <c>Problems</c> are German texts.</summary>
public sealed record CopyResult(int Copied, IReadOnlyList<MailSelection> Failed, IReadOnlyList<string> Problems);

/// <summary>A copy on the server keeps the Message-ID, the size and the time of arrival; together they name a mail.</summary>
internal sealed record MessageKey(string? MessageId, long Size, long? ReceivedAt)
{
    public static MessageKey Of(ServerMessage message) => new(message.MessageId, message.Size, message.ReceivedAt?.ToUnixTimeSeconds());
}

/// <summary>
/// Moves mails and folders to another folder of the same mailbox or of another account. The server moves within a
/// mailbox. Between mailboxes a mail is copied, loaded again from the target and compared with its original; only then
/// <see cref="ServerDeletion"/> deletes the original.
/// </summary>
public sealed class ServerMove(IMailConnector connector, ServerDeletion deletion, ILogger<ServerMove> logger)
{
    /// <summary>Small, because an interrupted connection can leave the copies of one batch behind.</summary>
    private const int CopyBatchSize = 10;

    private const int KeyBatchSize = 500;

    /// <summary>
    /// Moves the chosen mails. With <paramref name="keepFolders"/> a completely chosen folder becomes a subfolder of the
    /// target; the inbox and special folders only hand over their mails.
    /// </summary>
    public async Task<MoveResult> MoveAsync(MailAccount account, string password, IReadOnlyList<MailSelection> selections, MoveTarget target, bool keepFolders,
        IProgress<ArchiveProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(selections);
        ArgumentNullException.ThrowIfNull(target);
        if (selections.Any(s => s.Uids is null || s.UidValidity is null))
        {
            throw new ArgumentException("A move needs the exact messages the user has seen.", nameof(selections));
        }

        var totals = new Totals();
        IMailConnection? other = null;
        try
        {
            await using IMailConnection source = await connector.ConnectAsync(account, password, cancellationToken).ConfigureAwait(false);
            if (account.Identity != target.Account.Identity)
            {
                other = await ConnectTargetAsync(target, cancellationToken).ConfigureAwait(false);
            }

            if (!source.CanDeleteSingleMessages && (other is not null || !source.CanMove))
            {
                throw new MailException(ServerDeletion.NoUidPlus);
            }

            await MoveAsync(source, other, account, selections, target, keepFolders, totals, progress, cancellationToken).ConfigureAwait(false);
            return totals.ToResult(false);
        }
        catch (OperationCanceledException)
        {
            return totals.ToResult(true);
        }
        catch (MailException ex)
        {
            logger.LogError(ex, "The move stopped after {Moved} messages.", totals.Moved);
            totals.Problems.Add(ex.Message);
            return totals.ToResult(false);
        }
        finally
        {
            if (other is not null)
            {
                await other.DisposeAsync().ConfigureAwait(false);
            }

            logger.LogInformation("Moved {Moved} messages with {Bytes} bytes and {Folders} folders from account {Source} to account {Target}; {Kept} messages stayed.",
                totals.Moved, totals.Bytes, totals.FoldersMoved, account.Id, target.Account.Id, totals.Kept);
        }
    }

    /// <summary>
    /// True when the target lies in one of the chosen folders, so that the folder would have to be moved into itself.
    /// </summary>
    public static bool IsInside(IReadOnlyList<MailSelection> selections, MailFolder target)
    {
        ArgumentNullException.ThrowIfNull(selections);
        ArgumentNullException.ThrowIfNull(target);
        return selections.Any(s => MovesAsFolder(s) && FolderTree.StartsWith(target.Path, s.Folder.Path));
    }

    /// <summary>True for a completely chosen folder that can be moved itself.</summary>
    public static bool MovesAsFolder(MailSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        return selection.IsWholeFolder && selection.Folder.Role == FolderRole.None;
    }

    private async Task<IMailConnection> ConnectTargetAsync(MoveTarget target, CancellationToken cancellationToken)
    {
        try
        {
            IMailConnection connection = await connector.ConnectAsync(target.Account, target.Password, cancellationToken).ConfigureAwait(false);
            if (!connection.CanDeleteSingleMessages)
            {
                await connection.DisposeAsync().ConfigureAwait(false);
                throw new MailException("Der Server meldet nicht, unter welcher Nummer er eine Mail ablegt (UIDPLUS fehlt). Die Kopien könnten nicht geprüft werden.");
            }

            return connection;
        }
        catch (MailException ex)
        {
            throw new MailException($"Zielkonto „{target.Account.Name}“: {ex.Message}", ex.ConnectionLost, ex);
        }
    }

    private async Task MoveAsync(IMailConnection source, IMailConnection? other, MailAccount account, IReadOnlyList<MailSelection> selections, MoveTarget target, bool keepFolders,
        Totals totals, IProgress<ArchiveProgress>? progress, CancellationToken cancellationToken)
    {
        IMailConnection destination = other ?? source;
        IReadOnlyList<MailFolder> folders = await source.GetFoldersAsync(cancellationToken).ConfigureAwait(false);
        if (other is not null)
        {
            folders = await other.GetFoldersAsync(cancellationToken).ConfigureAwait(false);
        }

        MailSelection[] carried = [.. selections.Where(s => keepFolders && MovesAsFolder(s))];
        if (target.Folder is { } name)
        {
            MailFolder folder = folders.FirstOrDefault(f => f.FullName == name) ?? throw new MailException("Der Zielordner ist auf dem Server nicht mehr vorhanden.");
            if (other is null && IsInside(carried, folder))
            {
                throw new MailException("Ein Ordner kann nicht in sich selbst verschoben werden.");
            }
        }
        else if (target.NewFolder is null && carried.Length < selections.Count)
        {
            throw new MailException("Für einzelne Mails muss ein Zielordner gewählt werden.");
        }

        string? parent = target.NewFolder is { } created ? await destination.GetOrCreateFolderAsync(target.Folder, created, cancellationToken).ConfigureAwait(false) : target.Folder;
        var emptied = new List<MailSelection>();
        MailSelection[] ordered = [.. selections.OrderBy(s => s.Folder.Path.Count)];
        for (int i = 0; i < ordered.Length; i++)
        {
            MailSelection selection = ordered[i];
            string from = selection.Folder.FullName;
            int number = i + 1;
            void Report(int done, int total) => progress?.Report(new ArchiveProgress(from, number, ordered.Length, done, total));
            try
            {
                bool asFolder = carried.Contains(selection);
                string to = asFolder ? await CreatePathAsync(destination, parent, selection.Folder, carried, cancellationToken).ConfigureAwait(false) : parent!;
                if (other is null && to == from)
                {
                    // It is there already. The folder must not count as moved, or it would be deleted when it is empty.
                    continue;
                }

                if (await source.OpenFolderAsync(from, writable: true, cancellationToken).ConfigureAwait(false) != selection.UidValidity)
                {
                    totals.Kept += selection.Uids!.Count;
                    totals.Problems.Add($"Ordner „{from}“ hat sich auf dem Server geändert; dort wurde nichts verschoben.");
                    continue;
                }

                HashSet<uint> present = [.. await source.GetUidsAsync(cancellationToken).ConfigureAwait(false)];
                uint[] uids = [.. selection.Uids!.Where(present.Contains).Order()];
                Report(0, uids.Length);
                if (other is null)
                {
                    await MoveWithinAsync(source, account.Id, selection, uids, to, totals, Report, cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await MoveBetweenAsync(source, other, account.Id, target.Account.Id, selection, uids, to, totals, Report, cancellationToken).ConfigureAwait(false);
                }

                if (asFolder)
                {
                    emptied.Add(selection);
                }
            }
            catch (MailException ex) when (!ex.ConnectionLost)
            {
                logger.LogError(ex, "Messages of a folder could not be moved.");
                totals.Problems.Add($"Ordner „{from}“: {ex.Message}");
            }
        }

        // Only folders that are empty now are deleted; one with new, left or not chosen contents stays.
        totals.FoldersMoved = await deletion.DeleteEmptyFoldersAsync(source, emptied, account.Id, totals.Problems, cancellationToken).ConfigureAwait(false);
        if (totals.FoldersMoved < emptied.Count)
        {
            totals.Problems.Add("Nicht leere Ordner und Ordner mit weiteren Unterordnern blieben am alten Platz stehen.");
        }
    }

    /// <summary>The folder below the target that takes the mails of a chosen folder; chosen parent folders are kept.</summary>
    private static async Task<string> CreatePathAsync(IMailConnection destination, string? parent, MailFolder folder, MailSelection[] carried, CancellationToken cancellationToken)
    {
        int above = carried.Where(c => FolderTree.StartsWith(folder.Path, c.Folder.Path)).Min(c => c.Folder.Path.Count) - 1;
        string? current = parent;
        foreach (string name in folder.Path.Skip(above))
        {
            current = await destination.GetOrCreateFolderAsync(current, name, cancellationToken).ConfigureAwait(false);
        }

        return current!;
    }

    /// <summary>
    /// Creates the planned folders that a mailbox does not have yet, and nothing else. A folder that the server refuses
    /// does not stop the others; its subfolders are left out.
    /// </summary>
    public async Task<FolderCreation> CreateFoldersAsync(MailAccount account, string password, IReadOnlyList<PlannedFolder> planned, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(planned);
        await using IMailConnection connection = await connector.ConnectAsync(account, password, cancellationToken).ConfigureAwait(false);
        StructureComparison comparison = FolderStructure.Compare(FolderStructure.Normalize(planned), await connection.GetFoldersAsync(cancellationToken).ConfigureAwait(false));
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var problems = new List<string>();
        int created = 0;
        foreach (FolderMatch match in comparison.Folders)
        {
            if (match.Existing is { } existing)
            {
                names[match.Planned.Folder] = existing.FullName;
                continue;
            }

            string? parent = null;
            if (match.Planned.Parent is { } above && !names.TryGetValue(above, out parent))
            {
                continue;
            }

            try
            {
                names[match.Planned.Folder] = await connection.GetOrCreateFolderAsync(parent, match.Planned.Path[^1], cancellationToken).ConfigureAwait(false);
                created++;
            }
            catch (MailException ex) when (!ex.ConnectionLost)
            {
                logger.LogError(ex, "A planned folder could not be created on the server.");
                problems.Add($"Ordner „{match.Planned.Folder}“: {ex.Message}");
            }
        }

        logger.LogInformation("Created {Count} planned folders for account {Account}; {Problems} were refused.", created, account.Id, problems.Count);
        return new FolderCreation(created, problems);
    }

    private async Task MoveWithinAsync(IMailConnection connection, Guid account, MailSelection selection, uint[] uids, string to, Totals totals, Action<int, int> report, CancellationToken cancellationToken)
    {
        int done = 0;
        foreach (uint[] batch in uids.Chunk(ServerDeletion.BatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyDictionary<uint, long> sizes = await connection.GetSizesAsync(batch, cancellationToken).ConfigureAwait(false);
            uint[] moved = [.. sizes.Keys];
            if (connection.CanMove)
            {
                // Not cancellable: a started move is finished, so that the count stays right.
                await connection.MoveAsync(moved, to, CancellationToken.None).ConfigureAwait(false);
            }
            else
            {
                moved = await CopyWithinAsync(connection, selection, sizes, to).ConfigureAwait(false);
                await deletion.DeleteMovedAsync(connection, account, selection.UidValidity!.Value, moved, moved.Sum(u => sizes[u])).ConfigureAwait(false);
            }

            totals.Moved += moved.Length;
            totals.Bytes += moved.Sum(u => sizes[u]);
            totals.Kept += sizes.Count - moved.Length;
            done += batch.Length;
            report(done, uids.Length);
            if (moved.Length < sizes.Count)
            {
                totals.Kept += uids.Length - done;
                throw new MailException("Der Server hat nicht alle Kopien bestätigt; die übrigen Mails blieben am alten Platz.");
            }
        }
    }

    /// <summary>
    /// Copies the chosen mails to another folder of the mailbox. A mail that the folder already has is left out, so that
    /// repeating a copy never makes doubles.
    /// </summary>
    public async Task<CopyResult> CopyAsync(MailAccount account, string password, IReadOnlyList<MailSelection> selections, string target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(selections);
        await using IMailConnection connection = await connector.ConnectAsync(account, password, cancellationToken).ConfigureAwait(false);
        if (!connection.CanDeleteSingleMessages)
        {
            throw new MailException("Der Server meldet nicht, unter welcher Nummer er eine Mail ablegt (UIDPLUS fehlt). Die Kopien könnten nicht geprüft werden.");
        }

        HashSet<MessageKey> present = await GetKeysAsync(connection, target, cancellationToken).ConfigureAwait(false);
        int copied = 0;
        var problems = new List<string>();
        var failed = new List<MailSelection>();
        foreach (MailSelection selection in selections)
        {
            string from = selection.Folder.FullName;
            foreach (uint[] batch in selection.Uids!.Order().Chunk(ServerDeletion.BatchSize))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (await connection.OpenFolderAsync(from, writable: false, cancellationToken).ConfigureAwait(false) != selection.UidValidity)
                {
                    failed.Add(selection with { Uids = batch.ToHashSet() });
                    problems.Add($"Ordner „{from}“ hat sich auf dem Server geändert; dort wurde nichts kopiert.");
                    break;
                }

                ServerMessage[] messages = [.. (await connection.GetMessagesAsync(batch, withStructure: false, cancellationToken).ConfigureAwait(false)).Where(m => present.Add(MessageKey.Of(m)))];
                if (messages.Length == 0)
                {
                    continue;
                }

                uint[] confirmed = await CopyWithinAsync(connection, selection, messages.ToDictionary(m => m.Uid, m => m.Size), target).ConfigureAwait(false);
                copied += confirmed.Length;
                if (confirmed.Length < messages.Length)
                {
                    failed.Add(selection with { Uids = messages.Select(m => m.Uid).Except(confirmed).ToHashSet() });
                    problems.Add($"Ordner „{from}“: Der Server hat {messages.Length - confirmed.Length} Kopien nicht bestätigt.");
                }
            }
        }

        logger.LogInformation("Copied {Copied} messages within account {Account}; {Failed} were not confirmed.", copied, account.Id, failed.Sum(f => f.Uids!.Count));
        return new CopyResult(copied, failed, problems);
    }

    /// <summary>What tells the mails of a folder apart, read without changing anything.</summary>
    internal static async Task<HashSet<MessageKey>> GetKeysAsync(IMailConnection connection, string folder, CancellationToken cancellationToken)
    {
        await connection.OpenFolderAsync(folder, writable: false, cancellationToken).ConfigureAwait(false);
        var keys = new HashSet<MessageKey>();
        foreach (uint[] batch in (await connection.GetUidsAsync(cancellationToken).ConfigureAwait(false)).Chunk(KeyBatchSize))
        {
            keys.UnionWith((await connection.GetMessagesAsync(batch, withStructure: false, cancellationToken).ConfigureAwait(false)).Select(MessageKey.Of));
        }

        return keys;
    }

    /// <summary>For servers without MOVE: copies the messages and returns those whose copy is there with the same size.</summary>
    private static async Task<uint[]> CopyWithinAsync(IMailConnection connection, MailSelection selection, IReadOnlyDictionary<uint, long> sizes, string to)
    {
        MessageCopies copies = await connection.CopyAsync([.. sizes.Keys], to, CancellationToken.None).ConfigureAwait(false);
        uint validity = await connection.OpenFolderAsync(to, writable: false, CancellationToken.None).ConfigureAwait(false);
        IReadOnlyDictionary<uint, long> copied = validity == copies.UidValidity
            ? await connection.GetSizesAsync([.. copies.Uids.Values], CancellationToken.None).ConfigureAwait(false)
            : new Dictionary<uint, long>();
        return await connection.OpenFolderAsync(selection.Folder.FullName, writable: true, CancellationToken.None).ConfigureAwait(false) == selection.UidValidity
            ? [.. copies.Uids.Where(c => copied.TryGetValue(c.Value, out long size) && size == sizes[c.Key]).Select(c => c.Key)]
            : [];
    }

    private async Task MoveBetweenAsync(IMailConnection source, IMailConnection destination, Guid sourceId, Guid targetId, MailSelection selection, uint[] uids, string to,
        Totals totals, Action<int, int> report, CancellationToken cancellationToken)
    {
        int done = 0;
        foreach (uint[] batch in uids.Chunk(CopyBatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<ServerMessage> messages = await source.GetMessagesAsync(batch, withStructure: false, cancellationToken).ConfigureAwait(false);
            var copies = new List<(ServerMessage Message, string Sha256, MessageLocation Copy)>();
            string? refusal = null;
            foreach (ServerMessage message in messages)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    // What is already copied is finished below, so that no mail is left in both places.
                    break;
                }

                try
                {
                    using var content = new MemoryStream();
                    if (await source.DownloadAsync(message.Uid, content, CancellationToken.None).ConfigureAwait(false) && content.Length > 0)
                    {
                        byte[] bytes = content.ToArray();
                        MessageLocation copy = await destination.AppendAsync(to, bytes, message, CancellationToken.None).ConfigureAwait(false);
                        copies.Add((message, Fingerprint(bytes), copy));
                    }
                }
                catch (MailException ex) when (!ex.ConnectionLost)
                {
                    logger.LogError(ex, "Message {Uid} could not be copied.", message.Uid);
                    refusal = ex.Message;
                }
            }

            uint[] verified = await VerifyAsync(destination, targetId, to, copies).ConfigureAwait(false);
            long size = messages.Where(m => verified.Contains(m.Uid)).Sum(m => m.Size);
            await deletion.DeleteMovedAsync(source, sourceId, selection.UidValidity!.Value, verified, size).ConfigureAwait(false);
            totals.Moved += verified.Length;
            totals.Bytes += size;
            done += batch.Length;
            report(done, uids.Length);
            cancellationToken.ThrowIfCancellationRequested();
            int kept = messages.Count - verified.Length;
            totals.Kept += kept;
            string reason = refusal ?? "Der Zielserver hat die Kopie verändert oder nicht bestätigt.";
            if (kept > 0 && verified.Length == 0)
            {
                // For example a full mailbox; the rest would fail in the same way.
                totals.Kept += uids.Length - done;
                throw new MailException($"{reason} Die übrigen Mails blieben am alten Platz.");
            }

            if (kept > 0)
            {
                totals.Problems.Add($"Ordner „{selection.Folder.FullName}“: {(kept == 1 ? "1 Mail blieb" : $"{kept} Mails blieben")} am alten Platz. {reason}");
            }
        }
    }

    /// <summary>
    /// Loads the copies from the target and returns the originals whose copy is the same byte by byte apart from line ends. Another copy is
    /// removed again, because its original stays.
    /// </summary>
    private async Task<uint[]> VerifyAsync(IMailConnection destination, Guid targetId, string folder, List<(ServerMessage Message, string Sha256, MessageLocation Copy)> copies)
    {
        if (copies.Count == 0)
        {
            return [];
        }

        uint validity = await destination.OpenFolderAsync(folder, writable: true, CancellationToken.None).ConfigureAwait(false);
        var verified = new List<uint>();
        var wrong = new List<uint>();
        foreach ((ServerMessage message, string sha256, MessageLocation copy) in copies.Where(c => c.Copy.UidValidity == validity))
        {
            using var content = new MemoryStream();
            if (!await destination.DownloadAsync(copy.Uid, content, CancellationToken.None).ConfigureAwait(false))
            {
                continue;
            }

            if (Fingerprint(content.ToArray()) == sha256)
            {
                verified.Add(message.Uid);
            }
            else
            {
                wrong.Add(copy.Uid);
            }
        }

        await deletion.DeleteWrongCopiesAsync(destination, targetId, validity, wrong).ConfigureAwait(false);
        return [.. verified];
    }

    /// <summary>
    /// SHA-256 of the whole message. Sending can only change how a line ends: IMAP asks for CR LF, and a missing one at
    /// the end is added. Both count as the same; every other difference does not.
    /// </summary>
    private static string Fingerprint(byte[] content)
    {
        int end = content.Length;
        while (end > 0 && content[end - 1] is ((byte)'\r' or (byte)'\n'))
        {
            end--;
        }

        using var normalized = new MemoryStream(end);
        for (int i = 0; i < end; i++)
        {
            if (content[i] == '\n' && (i == 0 || content[i - 1] != '\r'))
            {
                normalized.WriteByte((byte)'\r');
            }

            normalized.WriteByte(content[i]);
        }

        return Convert.ToHexStringLower(SHA256.HashData(normalized.ToArray()));
    }

    private sealed class Totals
    {
        public int Moved;
        public int Kept;
        public int FoldersMoved;
        public long Bytes;

        public List<string> Problems { get; } = [];

        public MoveResult ToResult(bool cancelled) => new(Moved, Kept, FoldersMoved, Bytes, cancelled, Problems);
    }
}
