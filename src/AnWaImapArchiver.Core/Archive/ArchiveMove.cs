using AnWaImapArchiver.Core.Mail;

using Microsoft.Extensions.Logging;

namespace AnWaImapArchiver.Core.Archive;

/// <summary>Messages of an archive folder that the user has chosen; a completely chosen folder can move itself.</summary>
public sealed record ArchiveSelection(IndexedFolder Folder, IReadOnlyCollection<long> Messages, bool IsWholeFolder);

/// <summary>Where archived mails are moved to; the folder names have the same meaning as in <see cref="MoveTarget"/>.</summary>
public sealed record ArchiveTarget(ArchivedAccount Account, string? Folder, string? NewFolder = null);

/// <summary>
/// Moves archived mails to other folders and accounts of the archive. The files are only renamed, never changed or
/// deleted. The folders on the server stay as they are; the old archive folder remembers which of its server messages
/// are archived elsewhere, so that they still count as archived.
/// </summary>
public sealed class ArchiveMove(ILogger<ArchiveMove> logger)
{
    private const char DefaultSeparator = '/';

    /// <summary>The folder of the archive as a folder of the server, for rules that are the same for both.</summary>
    public static MailFolder ToMailFolder(IndexedFolder folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return new MailFolder(folder.FullName, folder.Path, IsInbox(folder.FullName) ? FolderRole.Inbox : FolderRole.None, true);
    }

    /// <summary>
    /// The folders of an account that hold mails, the folders above them, and the empty ones that belong to the
    /// <paramref name="planned"/> structure. Other empty folders are remains of moved or deleted mails.
    /// </summary>
    public static IReadOnlyList<MailFolder> GetTargets(MailArchive archive, string identity, IReadOnlyList<PlannedFolder>? planned = null)
    {
        (List<MailFolder> filled, IReadOnlyList<IndexedFolder> empty) = ReadFolders(archive, identity, planned ?? []);
        return FolderTree.Sort(filled.Concat(empty.Select(ToMailFolder)).DistinctBy(f => f.FullName));
    }

    /// <summary>The empty folders of an account that belong to the planned structure, with their complete path.</summary>
    public static IReadOnlyList<IndexedFolder> GetEmptyPlanned(MailArchive archive, string identity, IReadOnlyList<PlannedFolder> planned)
    {
        ArgumentNullException.ThrowIfNull(planned);
        return planned.Count == 0 ? [] : ReadFolders(archive, identity, planned).Empty;
    }

    private static (List<MailFolder> Filled, IReadOnlyList<IndexedFolder> Empty) ReadFolders(MailArchive archive, string identity, IReadOnlyList<PlannedFolder> planned)
    {
        ArgumentNullException.ThrowIfNull(archive);
        IndexedFolder[] folders = [.. archive.Index.GetFolders().Where(f => f.AccountIdentity == identity)];
        IReadOnlyDictionary<long, Dictionary<long, long>> sizes = archive.Index.GetSizesByFolder(identity);
        char separator = SeparatorOf(folders);
        var filled = new Dictionary<string, MailFolder>(StringComparer.Ordinal);
        foreach (IndexedFolder folder in folders.Where(f => sizes.ContainsKey(f.Id)))
        {
            filled[folder.FullName] = ToMailFolder(folder);
            for (int length = 1; length < folder.Path.Count; length++)
            {
                string[] path = [.. folder.Path.Take(length)];
                string name = string.Join(separator, path);
                filled.TryAdd(name, new MailFolder(name, path, IsInbox(name) ? FolderRole.Inbox : FolderRole.None, true));
            }
        }

        IndexedFolder[] empty = [.. folders.Where(f => !sizes.ContainsKey(f.Id)).Select(f => WithPath(f, separator)).Where(f => f.Path.Count > 0)];
        MailFolder[] all = [.. filled.Values.Concat(empty.Select(ToMailFolder)).DistinctBy(f => f.FullName)];
        HashSet<string> wanted = [.. FolderStructure.Compare(planned, all).Folders.Select(m => m.Existing?.FullName).OfType<string>()];
        return ([.. filled.Values], [.. empty.Where(f => wanted.Contains(f.FullName))]);
    }

    /// <summary>The index knows the path of a folder from its files; for an empty folder it follows from the separator.</summary>
    private static IndexedFolder WithPath(IndexedFolder empty, char separator) => empty with { Path = empty.FullName.Split(separator, StringSplitOptions.RemoveEmptyEntries) };

    /// <summary>
    /// Creates the planned folders that an account of the archive does not have yet. They are described by their
    /// <c>_folder.json</c> like all others, so that a rebuild of the index finds them.
    /// </summary>
    public FolderCreation CreateFolders(MailArchive archive, ArchivedAccount account, IReadOnlyList<PlannedFolder> planned, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(account);
        archive.Layout.EnsureAvailable();
        planned = FolderStructure.Normalize(planned);
        StructureComparison comparison = FolderStructure.Compare(planned, GetTargets(archive, account.Identity, planned));
        char separator = SeparatorOf(archive.Index.GetFolders().Where(f => f.AccountIdentity == account.Identity));
        string accountDirectory = archive.Layout.GetAccountDirectory(account);
        var paths = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        int created = 0;
        foreach (FolderMatch match in comparison.Folders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (match.Existing is { } existing)
            {
                paths[match.Planned.Folder] = existing.Path;
                continue;
            }

            string[] path = [.. match.Planned.Parent is { } parent ? paths[parent] : [], match.Planned.Path[^1].Replace(separator, '_')];
            var folder = new MailFolder(string.Join(separator, path), path, FolderRole.None, true);
            ArchiveLayout.GetFolderDirectory(accountDirectory, folder);
            archive.Index.GetOrAddFolder(account.Identity, folder.FullName);
            paths[match.Planned.Folder] = path;
            created++;
        }

        logger.LogInformation("Created {Count} planned folders in the archive.", created);
        return new FolderCreation(created, []);
    }

    /// <summary>
    /// Moves the chosen mails. With <paramref name="keepFolders"/> a completely chosen folder becomes a subfolder of the
    /// target; the inbox only hands over its mails.
    /// </summary>
    public MoveResult Move(MailArchive archive, IReadOnlyList<ArchiveSelection> selections, ArchiveTarget target, bool keepFolders, IProgress<MaintenanceProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(selections);
        ArgumentNullException.ThrowIfNull(target);
        archive.Layout.EnsureAvailable();
        string identity = target.Account.Identity;
        ArchiveSelection[] carried = [.. selections.Where(s => keepFolders && s.IsWholeFolder && !IsInbox(s.Folder.FullName))];
        IndexedFolder[] known = [.. archive.Index.GetFolders().Where(f => f.AccountIdentity == identity)];
        char separator = SeparatorOf(known);
        string[] parent = target.Folder is null ? [] : [.. GetTargets(archive, identity).FirstOrDefault(f => f.FullName == target.Folder)?.Path
            ?? known.Where(f => f.FullName == target.Folder).Select(f => WithPath(f, separator).Path).FirstOrDefault()
            ?? throw new ArchiveException("Der Zielordner ist im Archiv nicht mehr vorhanden.")];
        if (carried.Any(s => s.Folder.AccountIdentity == identity && FolderTree.StartsWith(parent, s.Folder.Path)))
        {
            throw new ArchiveException("Ein Ordner kann nicht in sich selbst verschoben werden.");
        }

        if (target.NewFolder?.Trim().Replace(separator, '_') is { Length: > 0 } created)
        {
            parent = [.. parent, created];
        }

        if (parent.Length == 0 && carried.Length < selections.Count)
        {
            throw new ArchiveException("Für einzelne Mails muss ein Zielordner gewählt werden.");
        }

        var totals = new Totals(selections.Sum(s => s.Messages.Count));
        bool cancelled = false;

        // If the program is killed between a file and its entry, the next start builds the index anew from the files.
        archive.Index.MarkIncomplete();
        try
        {
            string accountDirectory = archive.Layout.GetAccountDirectory(target.Account);
            foreach (ArchiveSelection selection in selections)
            {
                string[] path = parent;
                if (carried.Contains(selection))
                {
                    int above = carried.Where(c => c.Folder.AccountIdentity == selection.Folder.AccountIdentity && FolderTree.StartsWith(selection.Folder.Path, c.Folder.Path)).Min(c => c.Folder.Path.Count) - 1;
                    path = [.. parent, .. selection.Folder.Path.Skip(above).Select(n => n.Replace(separator, '_'))];
                }

                string name = string.Join(separator, path);
                if (selection.Folder.AccountIdentity == identity && selection.Folder.FullName == name)
                {
                    // It is there already.
                    totals.Done += selection.Messages.Count;
                    continue;
                }

                int kept = totals.Kept;
                MoveFolder(archive, selection, new MailFolder(name, path, FolderRole.None, true), accountDirectory, identity, totals, progress, cancellationToken);
                if (totals.Kept == kept && carried.Contains(selection))
                {
                    totals.Folders++;
                }
            }
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        finally
        {
            if (totals.IsConsistent)
            {
                archive.Index.MarkComplete();
            }

            logger.LogInformation("Moved {Moved} messages with {Bytes} bytes and {Folders} folders in the archive; {Kept} messages stayed.", totals.Moved, totals.Bytes, totals.Folders, totals.Kept);
        }

        return new MoveResult(totals.Moved, totals.Kept, totals.Folders, totals.Bytes, cancelled, totals.Problems);
    }

    private void MoveFolder(MailArchive archive, ArchiveSelection selection, MailFolder to, string accountDirectory, string identity, Totals totals, IProgress<MaintenanceProgress>? progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string directory = ArchiveLayout.GetFolderDirectory(accountDirectory, to);
        long folderId = archive.Index.GetOrAddFolder(identity, to.FullName);
        IndexedMessage[] messages = [.. selection.Messages.Select(archive.Index.Get).OfType<IndexedMessage>().Where(m => m.FolderId == selection.Folder.Id)];
        RememberOrigins(archive, selection.Folder.Id, messages);
        int failed = 0;
        foreach (IndexedMessage message in messages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string source = archive.Layout.FullPath(message.Path);
            string? file = null;
            try
            {
                string free = FreePath(directory, Path.GetFileName(source));
                File.Move(source, free, overwrite: false);
                file = free;
                archive.Index.Move(message.Id, folderId, archive.Layout.RelativePath(free));
                totals.Moved++;
                totals.Bytes += message.Size;
            }
            catch (Exception ex) when (file is null && ex is IOException or UnauthorizedAccessException)
            {
                // A network drive that went away would fail for every mail.
                archive.Layout.EnsureAvailable();
                logger.LogError(ex, "An archived message could not be moved.");
                totals.Kept++;
                failed++;
            }
            catch when (file is not null)
            {
                totals.IsConsistent = false;
                File.Move(file, source, overwrite: false);
                totals.IsConsistent = true;
                throw;
            }

            progress?.Report(new MaintenanceProgress(++totals.Done, totals.Total));
        }

        if (failed > 0)
        {
            totals.Problems.Add($"Ordner „{selection.Folder.FullName}“: {(failed == 1 ? "1 Datei fehlt oder ist" : $"{failed} Dateien fehlen oder sind")} gesperrt und blieb{(failed == 1 ? string.Empty : "en")} am alten Platz.");
        }
    }

    /// <summary>
    /// Writes down which server messages of the old folder the mails are, because their new file names no longer say it.
    /// This comes first: an entry for a mail that then stays is harmless. Origins in other folders were written down
    /// when the mail left them.
    /// </summary>
    private static void RememberOrigins(MailArchive archive, long folderId, IndexedMessage[] messages)
    {
        ILookup<long, MessageLocation> origins = archive.Index.GetOrigins(folderId);
        foreach (IGrouping<string, IndexedMessage> group in messages.Where(m => origins.Contains(m.Id)).GroupBy(m => Path.GetDirectoryName(archive.Layout.FullPath(m.Path))!, StringComparer.OrdinalIgnoreCase))
        {
            ArchiveLayout.AddMoved(group.Key, group.SelectMany(m => origins[m.Id].Select(o => new MovedMessage(o.UidValidity, o.Uid, m.Sha256))));
        }
    }

    private static string FreePath(string directory, string fileName)
    {
        for (int number = 1; ; number++)
        {
            string path = Path.Combine(directory, ArchiveNames.MovedFile(fileName, number));
            if (!File.Exists(path))
            {
                return path;
            }
        }
    }

    /// <summary>The character between folder names, taken from a folder with subfolders.</summary>
    private static char SeparatorOf(IEnumerable<IndexedFolder> folders) =>
        folders.FirstOrDefault(f => f.Path.Count > 1) is { } nested ? nested.FullName[nested.FullName.IndexOf(nested.Path[0], StringComparison.Ordinal) + nested.Path[0].Length] : DefaultSeparator;

    private static bool IsInbox(string name) => name.Equals("INBOX", StringComparison.OrdinalIgnoreCase);

    private sealed class Totals(int total)
    {
        public int Total { get; } = total;
        public int Done;
        public int Moved;
        public int Kept;
        public int Folders;
        public long Bytes;

        /// <summary>False when a file and its entry do not fit together; then the next start rebuilds the index.</summary>
        public bool IsConsistent = true;

        public List<string> Problems { get; } = [];
    }
}
