namespace AnWaImapArchiver.Core.Mail;

/// <summary>Order of the folders in a tree: the inbox with its subfolders first, and every folder right below its parent.</summary>
public static class FolderTree
{
    public static IComparer<IReadOnlyList<string>> PathOrder { get; } = Comparer<IReadOnlyList<string>>.Create(Compare);

    public static IReadOnlyList<MailFolder> Sort(IEnumerable<MailFolder> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        return [.. folders.OrderByDescending(f => f.Path[0].Equals("INBOX", StringComparison.OrdinalIgnoreCase)).ThenBy(f => f.Path, PathOrder)];
    }

    /// <summary>True when the full name of a folder contains every word of a filter; an empty filter shows all folders.</summary>
    public static bool Matches(string fullName, string filter)
    {
        ArgumentNullException.ThrowIfNull(fullName);
        ArgumentNullException.ThrowIfNull(filter);
        return filter.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word => fullName.Contains(word, StringComparison.CurrentCultureIgnoreCase));
    }

    /// <summary>True for a folder itself and for everything below it.</summary>
    public static bool StartsWith(IReadOnlyList<string> path, IReadOnlyList<string> start)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(start);
        return path.Count >= start.Count && path.Take(start.Count).SequenceEqual(start);
    }

    /// <summary>
    /// Splits a full name into <paramref name="depth"/> names. The archive does not store the separator of the server;
    /// it is the character that gives this number of names.
    /// </summary>
    public static IReadOnlyList<string> Split(string fullName, int depth)
    {
        ArgumentNullException.ThrowIfNull(fullName);
        return depth <= 1 ? [fullName]
            : fullName.Where(c => !char.IsLetterOrDigit(c)).Distinct().OrderByDescending(c => c == '/').ThenByDescending(c => c == '.')
                .Select(c => fullName.Split(c, StringSplitOptions.RemoveEmptyEntries)).FirstOrDefault(p => p.Length == depth) ?? [fullName];
    }

    private static int Compare(IReadOnlyList<string> first, IReadOnlyList<string> second)
    {
        for (int i = 0; i < Math.Min(first.Count, second.Count); i++)
        {
            int order = string.Compare(first[i], second[i], StringComparison.CurrentCultureIgnoreCase);
            order = order != 0 ? order : string.CompareOrdinal(first[i], second[i]);
            if (order != 0)
            {
                return order;
            }
        }

        return first.Count.CompareTo(second.Count);
    }
}
