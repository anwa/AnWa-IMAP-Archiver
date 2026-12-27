using System.Security.Cryptography;
using System.Text;

namespace AnWaImapArchiver.Core.Archive;

/// <summary>An opened archive: the folder with the message files and its index.</summary>
public sealed class MailArchive
{
    private MailArchive(ArchiveLayout layout, ArchiveIndex index)
    {
        Layout = layout;
        Index = index;
    }

    public ArchiveLayout Layout { get; }

    public ArchiveIndex Index { get; }

    /// <summary>
    /// Opens the archive in <paramref name="root"/>. The index is a file in <paramref name="indexDirectory"/> whose
    /// name depends on the archive folder, so that two archives never share an index.
    /// </summary>
    public static MailArchive Open(string root, string indexDirectory)
    {
        var layout = new ArchiveLayout(root);
        layout.EnsureAvailable();
        string key = Path.TrimEndingDirectorySeparator(layout.Root).ToUpperInvariant();
        string name = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16];
        return new MailArchive(layout, new ArchiveIndex(Path.Combine(indexDirectory, name + ".db")));
    }
}
