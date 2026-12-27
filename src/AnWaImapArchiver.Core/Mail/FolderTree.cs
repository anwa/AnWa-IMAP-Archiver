namespace AnWaImapArchiver.Core.Mail;

/// <summary>Order of the folders in a tree: the inbox with its subfolders first, and every folder right below its parent.</summary>
public static class FolderTree
{
    public static IReadOnlyList<MailFolder> Sort(IEnumerable<MailFolder> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        return [.. folders.OrderByDescending(f => f.Path[0].Equals("INBOX", StringComparison.OrdinalIgnoreCase)).ThenBy(f => f.Path, Comparer<IReadOnlyList<string>>.Create(Compare))];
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
