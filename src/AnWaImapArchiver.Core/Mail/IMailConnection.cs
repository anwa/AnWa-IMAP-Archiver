namespace AnWaImapArchiver.Core.Mail;

/// <summary>Role of a folder that matters for the default selection.</summary>
public enum FolderRole
{
    None,
    Inbox,
    Junk,
    Trash,
    Drafts,
    Sent,

    /// <summary>A virtual folder with all mails, for example "Alle Nachrichten" of Gmail.</summary>
    All,
}

/// <summary>A folder of the server. <c>Path</c> holds the decoded names from the root to the folder.</summary>
public sealed record MailFolder(string FullName, IReadOnlyList<string> Path, FolderRole Role, bool CanOpen);

/// <summary>State of a message on the server, without its content.</summary>
public sealed record ServerMessage(
    uint Uid,
    DateTimeOffset? ReceivedAt,
    string? MessageId,
    string Subject,
    string Sender,
    long Size,
    bool IsFlagged,
    bool IsSeen,
    string Recipients = "",
    bool HasAttachments = false,
    bool IsAnswered = false,
    bool IsDraft = false,
    IReadOnlyList<string>? Keywords = null);

/// <summary>Place of a message in a folder.</summary>
public sealed record MessageLocation(uint UidValidity, uint Uid);

/// <summary>Copies of messages in another folder: the UIDVALIDITY there and the new UID of every original.</summary>
public sealed record MessageCopies(uint UidValidity, IReadOnlyDictionary<uint, uint> Uids);

/// <summary>Opens connections to IMAP servers.</summary>
public interface IMailConnector
{
    /// <summary>Connects and logs in; throws <see cref="MailException"/>.</summary>
    Task<IMailConnection> ConnectAsync(MailAccount account, string password, CancellationToken cancellationToken);
}

/// <summary>
/// An authenticated connection. All members throw <see cref="MailException"/> when the connection is lost or the
/// server refuses a command.
/// </summary>
public interface IMailConnection : IAsyncDisposable
{
    /// <summary>
    /// True when the server can remove single messages by UID (UIDPLUS). Without it an expunge would also remove
    /// messages that another client has marked as deleted.
    /// </summary>
    bool CanDeleteSingleMessages { get; }

    /// <summary>True when the server moves messages itself (MOVE), without a moment in which they are missing or doubled.</summary>
    bool CanMove { get; }

    Task<IReadOnlyList<MailFolder>> GetFoldersAsync(CancellationToken cancellationToken);

    /// <summary>Opens a folder, read-only unless <paramref name="writable"/>, and returns its UIDVALIDITY.</summary>
    Task<uint> OpenFolderAsync(string fullName, bool writable, CancellationToken cancellationToken);

    /// <summary>UIDs of all messages of the open folder in ascending order.</summary>
    Task<IReadOnlyList<uint>> GetUidsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// State of the given messages; messages that no longer exist are missing from the result. Whether a message has
    /// attachments is only known with <paramref name="withStructure"/>.
    /// </summary>
    Task<IReadOnlyList<ServerMessage>> GetMessagesAsync(IReadOnlyList<uint> uids, bool withStructure, CancellationToken cancellationToken);

    /// <summary>Sizes in bytes of the given messages, including their attachments.</summary>
    Task<IReadOnlyDictionary<uint, long>> GetSizesAsync(IReadOnlyList<uint> uids, CancellationToken cancellationToken);

    /// <summary>
    /// Headers of the given messages by name, decoded; several headers with the same name are joined, and a missing one
    /// is null. Messages that no longer exist are missing from the result.
    /// </summary>
    Task<IReadOnlyDictionary<uint, IReadOnlyDictionary<string, string?>>> GetHeadersAsync(IReadOnlyList<uint> uids, IReadOnlyCollection<string> names, CancellationToken cancellationToken);

    /// <summary>UIDs of the messages of the open folder that contain the text in the header or the body.</summary>
    Task<IReadOnlyList<uint>> SearchTextAsync(string text, CancellationToken cancellationToken);

    /// <summary>
    /// Writes the original message to a stream without marking it as read; false when it no longer exists.
    /// Failures of <paramref name="target"/> are passed on unchanged.
    /// </summary>
    Task<bool> DownloadAsync(uint uid, Stream target, CancellationToken cancellationToken);

    /// <summary>Flags messages of the open, writable folder or marks them as read; no flag is ever removed.</summary>
    Task AddFlagsAsync(IReadOnlyList<uint> uids, bool flagged, bool seen, CancellationToken cancellationToken);

    /// <summary>Permanently deletes messages of the open, writable folder.</summary>
    Task DeleteAsync(IReadOnlyList<uint> uids, CancellationToken cancellationToken);

    /// <summary>Moves messages of the open, writable folder to another folder; needs <see cref="CanMove"/>.</summary>
    Task MoveAsync(IReadOnlyList<uint> uids, string folder, CancellationToken cancellationToken);

    /// <summary>Copies messages of the open folder to another folder.</summary>
    Task<MessageCopies> CopyAsync(IReadOnlyList<uint> uids, string folder, CancellationToken cancellationToken);

    /// <summary>
    /// Stores a message in a folder with the date, flags and keywords of <paramref name="state"/>, and returns where it is.
    /// </summary>
    Task<MessageLocation> AppendAsync(string folder, byte[] content, ServerMessage state, CancellationToken cancellationToken);

    /// <summary>
    /// Full name of a folder below another one, or at the top level for null. A missing folder is created and
    /// subscribed. A separator in the name is replaced.
    /// </summary>
    Task<string> GetOrCreateFolderAsync(string? parent, string name, CancellationToken cancellationToken);

    /// <summary>Deletes a folder. The caller makes sure that it is empty and has no subfolders.</summary>
    Task DeleteFolderAsync(string fullName, CancellationToken cancellationToken);

    /// <summary>Unsubscribes folders that no longer exist on the server and returns their number.</summary>
    Task<int> UnsubscribeMissingFoldersAsync(CancellationToken cancellationToken);
}

/// <summary>A failure of the mail server or the connection. The message is a German text for the user.</summary>
public sealed class MailException : Exception
{
    public MailException(string message, bool connectionLost = false, Exception? innerException = null)
        : base(message, innerException) => ConnectionLost = connectionLost;

    /// <summary>True when the connection cannot be used any more; false when only one command failed.</summary>
    public bool ConnectionLost { get; }
}
