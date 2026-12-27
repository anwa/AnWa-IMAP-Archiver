using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Services;

namespace AnWaImapArchiver.Services;

/// <summary>
/// Temporary copies of attachments that the user opens. Only document and picture types can be opened directly; anything
/// that could run code can only be saved. The copies are removed when the application starts and ends.
/// </summary>
public sealed class AttachmentFiles(IUserDataLocation location)
{
    private static readonly HashSet<string> s_openable = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".txt", ".csv",
        ".docx", ".xlsx", ".pptx", ".odt", ".ods", ".odp",
    };

    private readonly string _directory = Path.Combine(location.DirectoryPath, "Attachments");

    public static bool CanOpen(string fileName) => s_openable.Contains(Path.GetExtension(SafeName(fileName)));

    /// <summary>File name without characters that Windows does not allow, and without a trailing dot or space.</summary>
    public static string SafeName(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        string name = string.Join('_', fileName.Split(Path.GetInvalidFileNameChars())).TrimEnd('.', ' ');
        return name.Length == 0 ? "Anhang" : name;
    }

    /// <summary>Writes a read-only copy and returns its path.</summary>
    public string Extract(byte[] raw, MessageAttachment attachment)
    {
        ArgumentNullException.ThrowIfNull(attachment);
        string folder = Path.Combine(_directory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, SafeName(attachment.FileName));
        MessageContent.SaveAttachment(raw, attachment.Index, path);
        File.SetAttributes(path, FileAttributes.ReadOnly);
        return path;
    }

    /// <summary>Removes the copies; files that another program still uses stay until the next time.</summary>
    public void Clear()
    {
        if (!Directory.Exists(_directory))
        {
            return;
        }

        foreach (string folder in Directory.GetDirectories(_directory))
        {
            try
            {
                foreach (string file in Directory.GetFiles(folder))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                    File.Delete(file);
                }

                Directory.Delete(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Still open in another program.
            }
        }
    }
}
