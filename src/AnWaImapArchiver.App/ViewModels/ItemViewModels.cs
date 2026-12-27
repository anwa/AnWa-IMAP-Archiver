using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;

using AnWaSoft.Design.Wpf.Status;

using MaterialDesignThemes.Wpf;

namespace AnWaImapArchiver.ViewModels;

/// <summary>Row of the account list: all accounts, a configured account, or one that only exists in the archive.</summary>
public sealed class AccountItem : Observable
{
    private AccountItem(string name, string detail, string? identity, MailAccount? account, PackIconKind icon, StatusKind state)
    {
        Name = name;
        Detail = detail;
        Identity = identity;
        Account = account;
        Icon = icon;
        State = state;
        DetailText = Hint = detail;
    }

    public string Name { get; }

    /// <summary>Result of the last run, or what the row stands for.</summary>
    public string Detail { get; }

    /// <summary>Folders and mails of the mailbox, or why they are not known.</summary>
    public string MailboxText
    {
        get;
        private set => Set(ref field, value);
    } = string.Empty;

    public bool HasMailboxText => MailboxText.Length > 0;

    /// <summary>Size of the mailbox and <see cref="Detail"/>.</summary>
    public string DetailText
    {
        get;
        private set => Set(ref field, value);
    } = string.Empty;

    public string Hint
    {
        get;
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Identity in the archive, or null for all accounts.</summary>
    public string? Identity { get; }

    public MailAccount? Account { get; }

    public PackIconKind Icon { get; }

    public StatusKind State { get; }

    public bool IsAll => Identity is null;

    public static AccountItem All(int count) =>
        new("Alle Konten", count == 1 ? "1 Konto" : $"{count:N0} Konten", null, null, PackIconKind.EmailMultipleOutline, StatusKind.Neutral);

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

    /// <summary>Shows the size of the mailbox. <paramref name="missing"/> is shown while it is not known.</summary>
    public void ShowMailbox(MailboxTotals? totals, string missing, string note, string? problem)
    {
        MailboxText = totals is null ? missing : $"{totals.Folders:N0} Ordner, {Format.Mails(totals.Messages)}";
        DetailText = totals is null ? Detail : $"{Format.Size(totals.Bytes)} · {Detail}";
        Hint = (totals is null ? missing : $"Postfach auf dem Server: {MailboxText}, {Format.Size(totals.Bytes)} einschließlich Anhängen ({note})")
            + (problem is null ? string.Empty : $"{Environment.NewLine}Letzter Versuch: {problem}") + Environment.NewLine + Detail;
        Raise(nameof(HasMailboxText));
    }

    public bool Matches(string filter) =>
        Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase) || Identity?.Contains(filter, StringComparison.CurrentCultureIgnoreCase) == true;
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
public static partial class Format
{
    public static string Size(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} Byte",
        < 1024 * 1024 => $"{bytes / 1024.0:N0} KB",
        < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024):N1} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):N2} GB",
    };

    /// <summary>Names from an address list, or the address where there is no name; the mail view shows both.</summary>
    public static string Names(string addresses) =>
        string.Join(", ", NamePattern().Matches(addresses).Select(m => (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Trim(' ', '"')).Where(n => n.Length > 0));

    [System.Text.RegularExpressions.GeneratedRegex("""(?:("[^"]*"|[^",<>]+?)\s*<[^>]*>|<?([^\s",<>]+)>?)""")]
    private static partial System.Text.RegularExpressions.Regex NamePattern();

    public static string Mails(long count) => count == 1 ? "1 Mail" : $"{count:N0} Mails";
}
