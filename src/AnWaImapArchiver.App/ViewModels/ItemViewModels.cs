using System.Globalization;

using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;

using AnWaSoft.Design.Wpf.Status;

using MaterialDesignThemes.Wpf;

namespace AnWaImapArchiver.ViewModels;

/// <summary>Row of the account list: all accounts, a configured account, or one that only exists in the archive.</summary>
public sealed class AccountItem
{
    private AccountItem(string name, string detail, string? identity, MailAccount? account, PackIconKind icon, StatusKind state)
    {
        Name = name;
        Detail = detail;
        Identity = identity;
        Account = account;
        Icon = icon;
        State = state;
    }

    public string Name { get; }

    public string Detail { get; }

    /// <summary>Identity in the archive, or null for all accounts.</summary>
    public string? Identity { get; }

    public MailAccount? Account { get; }

    public PackIconKind Icon { get; }

    public StatusKind State { get; }

    public bool IsAll => Identity is null;

    public static AccountItem All(int count) =>
        new("Alle Konten", count == 1 ? "1 Konto eingerichtet" : $"{count} Konten eingerichtet", null, null, PackIconKind.EmailMultipleOutline, StatusKind.Neutral);

    public static AccountItem For(MailAccount account)
    {
        (StatusKind state, PackIconKind icon) = account.LastRunOk switch
        {
            true => (StatusKind.Ok, PackIconKind.CheckCircle),
            false => (StatusKind.Warning, PackIconKind.AlertOutline),
            null => (StatusKind.Neutral, PackIconKind.EmailOutline),
        };
        string detail = account.LastRun is { } time ? $"{time.ToLocalTime():dd.MM.yyyy HH:mm} – {account.LastRunText}" : "Noch nicht archiviert";
        return new AccountItem(account.Name, detail, account.Identity, account, icon, state);
    }

    public static AccountItem For(ArchivedAccount archived) =>
        new(archived.Name, "Nur im Archiv, kein Konto eingerichtet", archived.Identity, null, PackIconKind.ArchiveOutline, StatusKind.Neutral);

    public bool Matches(string filter) =>
        Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase) || Identity?.Contains(filter, StringComparison.CurrentCultureIgnoreCase) == true;
}

/// <summary>Entry of the folder filter; <c>Id</c> is null for all folders.</summary>
public sealed record FolderOption(long? Id, string Name);

/// <summary>Row of the result list.</summary>
public sealed class MessageItem(IndexedMessage message)
{
    public IndexedMessage Message { get; } = message;

    public string Subject => Message.Subject.Length == 0 ? "(ohne Betreff)" : Message.Subject;

    /// <summary>The sender's name, or the address when there is no name; the mail view shows both.</summary>
    public string Sender
    {
        get
        {
            int address = Message.Sender.IndexOf('<', StringComparison.Ordinal);
            string name = (address > 0 ? Message.Sender[..address] : Message.Sender).Trim(' ', '"');
            return name.Length == 0 ? "(unbekannter Absender)" : name;
        }
    }

    public string DateText => Message.Date.ToLocalTime().ToString("dd.MM.yyyy HH:mm", CultureInfo.CurrentCulture);

    public string FolderName => Message.FolderName;

    public bool HasAttachments => Message.HasAttachments;
}

/// <summary>Folder with a check box, in the account dialog and in the clean-up preview.</summary>
public sealed class CheckedFolder(string name, string detail, bool isChecked) : Observable
{
    private bool _isChecked = isChecked;

    public string Name { get; } = name;

    public string Detail { get; } = detail;

    public bool IsChecked
    {
        get => _isChecked;
        set => Set(ref _isChecked, value);
    }
}

/// <summary>Texts for sizes.</summary>
public static class Format
{
    public static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} Byte",
        < 1024 * 1024 => $"{bytes / 1024.0:N0} KB",
        < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024):N1} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):N2} GB",
    };

    public static string Mails(long count) => count == 1 ? "1 Mail" : $"{count:N0} Mails";
}
