using System.Text.Json.Serialization;

namespace AnWaImapArchiver.Core.Mail;

/// <summary>How the connection to the IMAP server is protected.</summary>
public enum ConnectionSecurity
{
    /// <summary>TLS from the first byte (port 993).</summary>
    Tls,

    /// <summary>Plain connection that must switch to TLS before the login (port 143).</summary>
    StartTls,

    /// <summary>No encryption; the password is sent in plain text.</summary>
    None,
}

/// <summary>Connection settings of one IMAP account. The password is not part of it, see <see cref="ICredentialStore"/>.</summary>
public sealed record MailAccount
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public string Name { get; init; } = string.Empty;

    public string Host { get; init; } = string.Empty;

    public int Port { get; init; } = 993;

    public ConnectionSecurity Security { get; init; } = ConnectionSecurity.Tls;

    public string UserName { get; init; } = string.Empty;

    /// <summary>Verifies the server certificate; only switched off deliberately, and the GUI warns about it.</summary>
    public bool VerifyCertificate { get; init; } = true;

    /// <summary>Optional file with a private CA certificate that is trusted for this account only.</summary>
    public string? CaCertificatePath { get; init; }

    /// <summary>
    /// Full names of the folders that are not archived, or null when the user has not chosen yet; then
    /// <see cref="FolderSelection"/> leaves out junk and trash.
    /// </summary>
    public IReadOnlyList<string>? ExcludedFolders { get; init; }

    /// <summary>Time of the last archiving run or deletion that reached the server.</summary>
    public DateTimeOffset? LastRun { get; init; }

    /// <summary>False when the last run or deletion failed or left mails behind; null before the first archiving run.</summary>
    public bool? LastRunOk { get; init; }

    /// <summary>Result of the last run, for the account list.</summary>
    public string? LastRunText { get; init; }

    /// <summary>Size of the mailbox when it was last read, for the account list; null before that.</summary>
    public MailboxTotals? Mailbox { get; init; }

    /// <summary>
    /// Identifies the mailbox in the archive. It consists of user and server, so that an account whose server or user
    /// is changed never continues with the message numbers of another mailbox.
    /// </summary>
    [JsonIgnore]
    public string Identity => $"{UserName.Trim()}@{Host.Trim()}".ToLowerInvariant();

    /// <summary>The first problem of the settings as a German text, or null when they are complete.</summary>
    public string? Validate() =>
        string.IsNullOrWhiteSpace(Name) ? "Bitte einen Namen für das Konto eingeben."
        : string.IsNullOrWhiteSpace(Host) ? "Bitte den IMAP-Server eingeben."
        : Port is < 1 or > 65535 ? "Der Port muss zwischen 1 und 65535 liegen."
        : string.IsNullOrWhiteSpace(UserName) ? "Bitte den Benutzernamen eingeben."
        : CaCertificatePath is { Length: > 0 } ca && !File.Exists(ca) ? "Die Datei mit dem CA-Zertifikat wurde nicht gefunden."
        : null;
}
