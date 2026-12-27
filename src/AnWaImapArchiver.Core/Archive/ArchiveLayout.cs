using System.Text.Json;

using AnWaImapArchiver.Core.Mail;
using AnWaImapArchiver.Core.Services;

namespace AnWaImapArchiver.Core.Archive;

/// <summary>Contents of <c>_account.json</c> in the archive folder of an account.</summary>
public sealed record ArchivedAccount(string Identity, string Name);

/// <summary>Contents of <c>_folder.json</c> in the archive folder of a mail folder.</summary>
public sealed record ArchivedFolder(string FullName);

/// <summary>A server message whose archived mail was moved to another folder of the archive.</summary>
public sealed record MovedMessage(uint UidValidity, uint Uid, string Sha256);

/// <summary>The archive folder cannot be used. The message is a German text for the user.</summary>
public sealed class ArchiveException(string message, Exception? innerException = null) : Exception(message, innerException);

/// <summary>
/// Maps accounts and mail folders to folders of the archive. Small JSON files in the archive hold the original names,
/// so that the archive describes itself and does not depend on the settings of this computer.
/// </summary>
public sealed class ArchiveLayout
{
    public const string AccountFile = "_account.json";
    public const string FolderFile = "_folder.json";
    public const string MovedFile = "_moved.json";

    public ArchiveLayout(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.GetFullPath(root);
    }

    public string Root { get; }

    /// <summary>Throws when the archive folder is missing, for example because a network drive is not connected.</summary>
    public void EnsureAvailable()
    {
        if (!Directory.Exists(Root))
        {
            throw new ArchiveException($"Der Archivordner „{Root}“ ist nicht erreichbar.");
        }
    }

    public string FullPath(string relativePath) => Path.Combine(Root, relativePath);

    public string RelativePath(string fullPath) => Path.GetRelativePath(Root, fullPath);

    /// <summary>All accounts in the archive with their folder.</summary>
    public IEnumerable<(ArchivedAccount Account, string Directory)> GetAccounts()
    {
        EnsureAvailable();
        foreach (string directory in Directory.EnumerateDirectories(Root).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (ReadIfExists<ArchivedAccount>(Path.Combine(directory, AccountFile)) is { } account)
            {
                yield return (account, directory);
            }
        }
    }

    /// <summary>All mail folders of an account with their folder in the archive.</summary>
    public static IEnumerable<(ArchivedFolder Folder, string Directory)> GetFolders(string accountDirectory)
    {
        foreach (string file in Directory.EnumerateFiles(accountDirectory, FolderFile, SearchOption.AllDirectories))
        {
            if (ReadIfExists<ArchivedFolder>(file) is { } folder)
            {
                yield return (folder, Path.GetDirectoryName(file)!);
            }
        }
    }

    /// <summary>The archive folder of an account; created when the account is new to the archive.</summary>
    public string GetAccountDirectory(MailAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return GetAccountDirectory(new ArchivedAccount(account.Identity, account.Name));
    }

    /// <inheritdoc cref="GetAccountDirectory(MailAccount)"/>
    public string GetAccountDirectory(ArchivedAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        foreach ((ArchivedAccount archived, string directory) in GetAccounts())
        {
            if (archived.Identity == account.Identity)
            {
                return directory;
            }
        }

        string path = Path.Combine(Root, ArchiveNames.Folder(account.Name));
        return Claim(path, AccountFile, account, a => a.Identity == account.Identity);
    }

    /// <summary>The archive folder of a mail folder below the account's folder; created when it is new.</summary>
    public static string GetFolderDirectory(string accountDirectory, MailFolder folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        string path = Path.Combine([accountDirectory, .. folder.Path.Select(ArchiveNames.Folder)]);
        return Claim(path, FolderFile, new ArchivedFolder(folder.FullName), f => f.FullName == folder.FullName);
    }

    /// <summary>The server messages of an archive folder whose mails were moved to another one.</summary>
    public static IReadOnlyList<MovedMessage> GetMoved(string folderDirectory) => ReadIfExists<List<MovedMessage>>(Path.Combine(folderDirectory, MovedFile)) ?? [];

    /// <summary>Adds server messages whose mails leave an archive folder.</summary>
    public static void AddMoved(string folderDirectory, IEnumerable<MovedMessage> messages)
    {
        IReadOnlyList<MovedMessage> known = GetMoved(folderDirectory);
        MovedMessage[] all = [.. known.Union(messages)];
        if (all.Length > known.Count)
        {
            JsonFile.WriteAtomically(Path.Combine(folderDirectory, MovedFile), all);
        }
    }

    /// <summary>
    /// Uses <paramref name="path"/> when it is free or already belongs to the owner. Names that differ only in case or
    /// in characters Windows does not allow get a number.
    /// </summary>
    private static string Claim<T>(string path, string fileName, T owner, Func<T, bool> isOwner)
        where T : class
    {
        for (int number = 1; ; number++)
        {
            string candidate = number == 1 ? path : $"{path} ({number})";
            string file = Path.Combine(candidate, fileName);
            if (ReadIfExists<T>(file) is not { } existing)
            {
                JsonFile.WriteAtomically(file, owner);
                return candidate;
            }

            if (isOwner(existing))
            {
                return candidate;
            }
        }
    }

    private static T? ReadIfExists<T>(string file)
        where T : class
    {
        if (!File.Exists(file))
        {
            return null;
        }

        try
        {
            return JsonFile.Read<T>(file) ?? throw new JsonException("The file is empty.");
        }
        catch (JsonException ex)
        {
            throw new ArchiveException($"Die Datei „{file}“ im Archiv ist beschädigt.", ex);
        }
    }
}
