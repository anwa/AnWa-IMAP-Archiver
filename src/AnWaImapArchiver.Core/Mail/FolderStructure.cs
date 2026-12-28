using System.Text;
using System.Text.Json.Serialization;

namespace AnWaImapArchiver.Core.Mail;

/// <summary>A folder that the user wants to have in the mailboxes. <c>Folder</c> holds the names from the root, separated by "/".</summary>
public sealed record PlannedFolder(string Folder, string Description = "")
{
    [JsonIgnore]
    public IReadOnlyList<string> Path => Folder.Split(FolderStructure.Separator);

    [JsonIgnore]
    public string? Parent => Folder.LastIndexOf(FolderStructure.Separator) is var end and > 0 ? Folder[..end] : null;
}

/// <summary>A planned folder and the folder of a mailbox that stands for it, or null when it is missing.</summary>
public sealed record FolderMatch(PlannedFolder Planned, MailFolder? Existing);

/// <summary>A mailbox compared with the planned structure. <c>Extra</c> are its other folders without inbox and special folders.</summary>
public sealed record StructureComparison(IReadOnlyList<FolderMatch> Folders, IReadOnlyList<MailFolder> Extra);

/// <summary>Result of creating folders; <c>Problems</c> are German texts.</summary>
public sealed record FolderCreation(int Created, IReadOnlyList<string> Problems);

/// <summary>A change of the structure is not possible. The message is a German text for the user.</summary>
public sealed class StructureException(string message) : Exception(message);

/// <summary>
/// The planned folder structure: a sorted list in which every folder comes after its parent. All changes return a new list.
/// </summary>
public static class FolderStructure
{
    public const char Separator = '/';

    /// <summary>Sorts the folders, adds missing parents and joins folders with the same name.</summary>
    public static IReadOnlyList<PlannedFolder> Normalize(IEnumerable<PlannedFolder> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        var result = new Dictionary<string, PlannedFolder>(StringComparer.Ordinal);
        foreach (PlannedFolder folder in folders)
        {
            string? parent = null;
            foreach (string name in folder.Path.Select(CheckName))
            {
                string full = Join(parent, name);
                CheckInbox(full);
                if (!result.TryGetValue(Key(full), out PlannedFolder? known))
                {
                    known = new PlannedFolder(full);
                    result.Add(Key(full), known);
                }

                parent = known.Folder;
            }

            PlannedFolder last = result[Key(parent!)];
            if (last.Description.Length == 0)
            {
                result[Key(parent!)] = last with { Description = folder.Description?.Trim() ?? string.Empty };
            }
        }

        return [.. result.Values.OrderBy(f => f.Path, FolderTree.PathOrder)];
    }

    public static IReadOnlyList<PlannedFolder> Add(IReadOnlyList<PlannedFolder> folders, string? parent, string name, out string added)
    {
        string full = added = Join(parent, CheckName(name));
        CheckFree(folders, full, null);
        return Normalize([.. folders, new PlannedFolder(full)]);
    }

    /// <summary>Renames a folder; its subfolders stay in it.</summary>
    public static IReadOnlyList<PlannedFolder> Rename(IReadOnlyList<PlannedFolder> folders, string folder, string name, out string renamed)
    {
        string full = renamed = Join(new PlannedFolder(folder).Parent, CheckName(name));
        CheckFree(folders, full, folder);
        return Normalize(folders.Select(f => IsInside(f.Folder, folder) ? f with { Folder = full + f.Folder[folder.Length..] } : f));
    }

    public static IReadOnlyList<PlannedFolder> Describe(IReadOnlyList<PlannedFolder> folders, string folder, string description)
    {
        ArgumentNullException.ThrowIfNull(description);
        return [.. folders.Select(f => f.Folder == folder ? f with { Description = description.Trim() } : f)];
    }

    /// <summary>Removes a folder and its subfolders from the structure; mailboxes are not touched.</summary>
    public static IReadOnlyList<PlannedFolder> Remove(IReadOnlyList<PlannedFolder> folders, string folder) => [.. folders.Where(f => !IsInside(f.Folder, folder))];

    /// <summary>True for a folder itself and for everything below it.</summary>
    public static bool IsInside(string folder, string above)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return folder == above || folder.StartsWith(above + Separator, StringComparison.Ordinal);
    }

    /// <summary>
    /// Finds the planned folders in a mailbox. Case does not matter, so that no second folder is created that differs
    /// only in that. A folder of the top level may also lie in the inbox, where some servers keep all folders.
    /// </summary>
    public static StructureComparison Compare(IReadOnlyList<PlannedFolder> planned, IReadOnlyList<MailFolder> existing)
    {
        ArgumentNullException.ThrowIfNull(planned);
        ArgumentNullException.ThrowIfNull(existing);
        var found = new Dictionary<string, MailFolder>(StringComparer.Ordinal);
        var matches = new List<FolderMatch>();
        foreach (PlannedFolder folder in planned)
        {
            string name = folder.Path[^1];
            MailFolder? match = folder.Parent is not { } parent ? Find([], name) ?? existing.Where(f => f.Role == FolderRole.Inbox).Select(f => Find(f.Path, name)).FirstOrDefault(f => f is not null)
                : found.TryGetValue(parent, out MailFolder? above) ? Find(above.Path, name) : null;
            if (match is not null)
            {
                found[folder.Folder] = match;
            }

            matches.Add(new FolderMatch(folder, match));
        }

        HashSet<string> known = [.. found.Values.Select(f => f.FullName)];
        return new StructureComparison(matches, [.. existing.Where(f => f.CanOpen && f.Role == FolderRole.None && !known.Contains(f.FullName))]);

        MailFolder? Find(IReadOnlyList<string> above, string name) => existing
            .Where(f => f.Path.Count == above.Count + 1 && FolderTree.StartsWith(f.Path, above) && f.Role != FolderRole.Inbox && Key(f.Path[^1]) == Key(name))
            .OrderByDescending(f => f.Path[^1] == name).FirstOrDefault();
    }

    /// <summary>True for two names that the comparison takes for the same folder.</summary>
    public static bool IsSame(string first, string second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);
        return Key(first) == Key(second);
    }

    /// <summary>
    /// The folder of a mailbox for a name separated by "/", or null. It is found like in <see cref="Compare"/>; the
    /// inbox has the name "INBOX".
    /// </summary>
    public static MailFolder? Find(IReadOnlyList<MailFolder> existing, string folder)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(folder);
        return Best(folder) ?? existing.Where(f => f.Role == FolderRole.Inbox).Select(f => Best(string.Join(Separator, f.Path) + Separator + folder)).FirstOrDefault(f => f is not null);

        MailFolder? Best(string name) => existing.Where(f => IsSame(string.Join(Separator, f.Path), name)).OrderByDescending(f => string.Join(Separator, f.Path) == name).FirstOrDefault();
    }

    private static string Join(string? parent, string name) => parent is null ? name : parent + Separator + name;

    private static void CheckInbox(string folder)
    {
        if (folder.Equals("INBOX", StringComparison.OrdinalIgnoreCase) || folder.StartsWith("INBOX/", StringComparison.OrdinalIgnoreCase))
        {
            throw new StructureException("Der Posteingang ist in jedem Konto vorhanden und gehört nicht in die Struktur.");
        }
    }

    private static string CheckName(string name)
    {
        name = name?.Trim() ?? string.Empty;
        return name.Length == 0 ? throw new StructureException("Ein Ordner braucht einen Namen.")
            : name.Any(c => c is '/' or '\\' || char.IsControl(c)) ? throw new StructureException("Ein Ordnername darf kein „/“ und kein „\\“ enthalten.")
            : name;
    }

    private static void CheckFree(IReadOnlyList<PlannedFolder> folders, string folder, string? except)
    {
        CheckInbox(folder);
        if (folders.Any(f => f.Folder != except && Key(f.Folder) == Key(folder)))
        {
            throw new StructureException($"Den Ordner „{folder}“ gibt es in der Struktur schon.");
        }
    }

    /// <summary>
    /// Names that count as the same. A server and the archive replace their separator in a name by "_", so that
    /// "Dr. Beispiel" can come back as "Dr_ Beispiel".
    /// </summary>
    private static string Key(string name) => name.Normalize(NormalizationForm.FormC).Replace('.', '_').Replace('\\', '_').ToUpperInvariant();
}
