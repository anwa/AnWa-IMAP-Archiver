using System.Globalization;
using System.Text.RegularExpressions;

namespace AnWaImapArchiver.Core.Thunderbird;

/// <summary>An IMAP account of Thunderbird with the folder of its local copy.</summary>
public sealed record ThunderbirdAccount(string ProfilePath, string Host, string UserName, string CachePath)
{
    /// <summary>Compares with <see cref="Mail.MailAccount.Identity"/>.</summary>
    public string Identity => $"{UserName.Trim()}@{Host.Trim()}".ToLowerInvariant();
}

/// <summary>
/// Lets Thunderbird rebuild its local copy of an IMAP account. The old copy is moved aside, nothing is deleted. Local
/// folders, account settings and passwords are not touched, and the message filters are kept.
/// </summary>
public sealed partial class ThunderbirdCache(string root)
{
    private const string FilterFile = "msgFilterRules.dat";
    private const string FolderCacheFile = "folderCache.json";

    public static string DefaultRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Thunderbird");

    /// <summary>The IMAP accounts of all profiles that have a local copy.</summary>
    public IReadOnlyList<ThunderbirdAccount> GetAccounts()
    {
        string profiles = Path.Combine(root, "Profiles");
        return Directory.Exists(profiles) ? [.. Directory.GetDirectories(profiles).Order(StringComparer.OrdinalIgnoreCase).SelectMany(ReadProfile)] : [];
    }

    /// <summary>Size of the local copy in bytes.</summary>
    public static long GetSize(ThunderbirdAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return new DirectoryInfo(account.CachePath).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
    }

    /// <summary>True while Thunderbird has a profile open; it holds the lock file without sharing it.</summary>
    public bool IsInUse()
    {
        string profiles = Path.Combine(root, "Profiles");
        return Directory.Exists(profiles) && Directory.GetDirectories(profiles).Any(IsInUse);
    }

    /// <summary>
    /// Moves the local copies aside and returns the backup folders. Throws <see cref="IOException"/> before any change
    /// when a profile is in use.
    /// </summary>
    public static IReadOnlyList<string> Reset(IReadOnlyList<ThunderbirdAccount> accounts, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(accounts);
        if (accounts.Any(a => IsInUse(a.ProfilePath)))
        {
            throw new IOException("Thunderbird ist noch geöffnet. An seinen Daten wurde nichts geändert.");
        }

        var backups = new List<string>();
        foreach (IGrouping<string, ThunderbirdAccount> profile in accounts.GroupBy(a => a.ProfilePath))
        {
            string backup = Path.Combine(profile.Key, $"ImapMail-Sicherung_{now.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture)}");
            Directory.CreateDirectory(backup);
            backups.Add(backup);
            foreach (ThunderbirdAccount account in profile)
            {
                string saved = Path.Combine(backup, Path.GetFileName(account.CachePath));

                // A rename on the same drive: it succeeds completely or changes nothing.
                Directory.Move(account.CachePath, saved);
                Directory.CreateDirectory(account.CachePath);
                string filters = Path.Combine(saved, FilterFile);
                if (File.Exists(filters))
                {
                    File.Copy(filters, Path.Combine(account.CachePath, FilterFile));
                }

                MoveInto(account.CachePath + ".msf", backup);
            }

            // Cached folder list of the profile; Thunderbird creates it again.
            MoveInto(Path.Combine(profile.Key, FolderCacheFile), backup);
        }

        return backups;
    }

    private static void MoveInto(string file, string directory)
    {
        if (File.Exists(file))
        {
            File.Move(file, Path.Combine(directory, Path.GetFileName(file)));
        }
    }

    private static bool IsInUse(string profile)
    {
        string file = Path.Combine(profile, "parent.lock");
        if (!File.Exists(file))
        {
            return false;
        }

        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static IEnumerable<ThunderbirdAccount> ReadProfile(string profile)
    {
        string prefs = Path.Combine(profile, "prefs.js");
        if (!File.Exists(prefs))
        {
            yield break;
        }

        var servers = new SortedDictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (string line in File.ReadLines(prefs))
        {
            if (ServerSetting().Match(line) is { Success: true } match)
            {
                if (!servers.TryGetValue(match.Groups[1].Value, out Dictionary<string, string>? values))
                {
                    servers[match.Groups[1].Value] = values = [];
                }

                values[match.Groups[2].Value] = Escaped().Replace(match.Groups[3].Value, "$1");
            }
        }

        foreach (Dictionary<string, string> server in servers.Values)
        {
            // Only a plain folder directly below ImapMail is accepted; everything else is not the usual layout.
            if (server.GetValueOrDefault("type") == "imap"
                && CacheFolder().Match(server.GetValueOrDefault("directory-rel", string.Empty)) is { Success: true } folder
                && folder.Groups[1].Value is not ("." or "..")
                && Path.Combine(profile, "ImapMail", folder.Groups[1].Value) is var cache && Directory.Exists(cache))
            {
                yield return new ThunderbirdAccount(profile, server.GetValueOrDefault("hostname", string.Empty), server.GetValueOrDefault("userName", string.Empty), cache);
            }
        }
    }

    [GeneratedRegex("""^user_pref\("mail\.server\.(server\d+)\.(type|directory-rel|hostname|userName)", "(.*)"\);$""")]
    private static partial Regex ServerSetting();

    [GeneratedRegex("""\\(["\\])""")]
    private static partial Regex Escaped();

    [GeneratedRegex(@"^\[ProfD\]ImapMail/([^/\\]+)$")]
    private static partial Regex CacheFolder();
}
