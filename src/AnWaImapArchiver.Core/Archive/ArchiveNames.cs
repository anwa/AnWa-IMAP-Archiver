using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AnWaImapArchiver.Core.Archive;

/// <summary>Origin of an archived message that is part of its file name.</summary>
public sealed record MessageOrigin(uint UidValidity, uint Uid, string HashPrefix);

/// <summary>
/// File and folder names of the archive. A message file is named
/// <c>yyyy-MM-dd_HHmmss_subject_uidvalidity-uid_hash.eml</c>; the last two parts let the index be rebuilt from the
/// files alone and reveal files that were changed since.
/// </summary>
public static partial class ArchiveNames
{
    public const int HashPrefixLength = 12;
    private const int MaxSubjectLength = 60;
    private const int MaxFolderLength = 60;

    private static readonly HashSet<char> s_invalid = [.. Path.GetInvalidFileNameChars()];

    public static string MessageFile(DateTimeOffset date, string subject, uint uidValidity, uint uid, string sha256)
    {
        ArgumentNullException.ThrowIfNull(sha256);
        string time = date.ToLocalTime().ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture);
        string name = Clean(subject, MaxSubjectLength);
        return string.Create(CultureInfo.InvariantCulture, $"{time}_{(name.Length == 0 ? "ohne Betreff" : name)}_{uidValidity}-{uid}_{sha256[..HashPrefixLength]}.eml");
    }

    /// <summary>Reads the origin from a file name; null for a file that was not named by the archiver.</summary>
    public static MessageOrigin? ParseMessageFile(string fileName)
    {
        Match match = MessageFilePattern().Match(fileName);
        return match.Success
            && uint.TryParse(match.Groups[1].ValueSpan, CultureInfo.InvariantCulture, out uint validity)
            && uint.TryParse(match.Groups[2].ValueSpan, CultureInfo.InvariantCulture, out uint uid)
            ? new MessageOrigin(validity, uid, match.Groups[3].Value)
            : null;
    }

    /// <summary>
    /// The name of a file after a move to another folder. Its number belongs to the old folder and is replaced by zeros,
    /// which no server uses. A <paramref name="number"/> above 1 makes the name unique.
    /// </summary>
    public static string MovedFile(string fileName, int number)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        string suffix = number > 1 ? $" ({number})" : string.Empty;
        Match match = MessageFilePattern().Match(fileName);
        return match.Success
            ? $"{fileName[..match.Index]}{suffix}_0-0_{match.Groups[3].Value}.eml"
            : Path.GetFileNameWithoutExtension(fileName) + suffix + Path.GetExtension(fileName);
    }

    /// <summary>A name of a server folder or account as a valid Windows folder name.</summary>
    public static string Folder(string name)
    {
        string clean = Clean(name, MaxFolderLength);
        return clean.Length == 0 ? "_" : ReservedName().IsMatch(clean) ? "_" + clean : clean;
    }

    private static string Clean(string text, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(text);
        var result = new StringBuilder(Math.Min(text.Length, maxLength));
        foreach (Rune rune in text.EnumerateRunes())
        {
            if (result.Length + rune.Utf16SequenceLength > maxLength)
            {
                break;
            }

            // Control and format characters (for example text direction marks) would make a name misleading.
            UnicodeCategory category = Rune.GetUnicodeCategory(rune);
            if (Rune.IsWhiteSpace(rune))
            {
                if (result.Length > 0 && result[^1] != ' ')
                {
                    result.Append(' ');
                }
            }
            else if (category is UnicodeCategory.Control or UnicodeCategory.Format)
            {
                continue;
            }
            else if (rune.IsBmp && s_invalid.Contains((char)rune.Value))
            {
                result.Append('_');
            }
            else
            {
                result.Append(rune);
            }
        }

        // Windows drops trailing dots and spaces.
        return result.ToString().Trim().TrimEnd('.', ' ');
    }

    [GeneratedRegex(@"_(\d+)-(\d+)_([0-9a-f]{12})\.eml$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex MessageFilePattern();

    [GeneratedRegex(@"^(con|prn|aux|nul|com[0-9]|lpt[0-9])(\..*)?$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ReservedName();
}
