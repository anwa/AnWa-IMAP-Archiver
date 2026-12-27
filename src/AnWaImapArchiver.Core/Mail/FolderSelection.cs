namespace AnWaImapArchiver.Core.Mail;

/// <summary>Decides which folders of an account are archived.</summary>
public static class FolderSelection
{
    public static bool IsArchived(MailAccount account, MailFolder folder)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(folder);
        return folder.CanOpen && (account.ExcludedFolders is { } excluded
            ? !excluded.Contains(folder.FullName, StringComparer.Ordinal)
            : folder.Role is not (FolderRole.Junk or FolderRole.Trash));
    }

    /// <summary>Role by folder name, for servers that do not announce special-use folders.</summary>
    public static FolderRole RoleFromName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.Trim().ToLowerInvariant() switch
        {
            "junk" or "junk-e-mail" or "junk e-mail" or "spam" or "spamverdacht" => FolderRole.Junk,
            "trash" or "papierkorb" or "gelöscht" or "gelöschte objekte" or "gelöschte elemente" or "deleted items" or "deleted messages" => FolderRole.Trash,
            "drafts" or "entwürfe" or "entwurf" => FolderRole.Drafts,
            "sent" or "sent items" or "sent messages" or "gesendet" or "gesendete objekte" or "gesendete elemente" => FolderRole.Sent,
            _ => FolderRole.None,
        };
    }
}
