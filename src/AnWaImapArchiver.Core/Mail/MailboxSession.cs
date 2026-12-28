namespace AnWaImapArchiver.Core.Mail;

/// <summary>A server folder with the numbers and sizes of its messages.</summary>
public sealed record ServerFolder(MailFolder Folder, uint UidValidity, IReadOnlyDictionary<uint, long> Sizes);

/// <summary>Folders, messages and size of a whole mailbox at a point in time.</summary>
public sealed record MailboxTotals(int Folders, long Messages, long Bytes, DateTimeOffset ReadAt);

/// <summary>
/// Reads a mailbox while the user browses it. One connection serves all requests one after the other and is opened
/// again when the server has closed it. Folders are opened read-only, so browsing never marks a mail as read.
/// </summary>
public sealed class MailboxSession(IMailConnector connector, MailAccount account, string password) : IAsyncDisposable
{
    private const int BatchSize = 250;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private IMailConnection? _connection;

    public Task<IReadOnlyList<MailFolder>> GetFoldersAsync(CancellationToken cancellationToken) =>
        RunAsync(connection => connection.GetFoldersAsync(cancellationToken), cancellationToken);

    /// <summary>Numbers and sizes of all messages of a folder.</summary>
    public Task<ServerFolder> GetContentsAsync(MailFolder folder, CancellationToken cancellationToken) => RunAsync(async connection =>
    {
        uint validity = await connection.OpenFolderAsync(folder.FullName, writable: false, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<uint> uids = await connection.GetUidsAsync(cancellationToken).ConfigureAwait(false);
        return new ServerFolder(folder, validity, await connection.GetSizesAsync(uids, cancellationToken).ConfigureAwait(false));
    }, cancellationToken);

    /// <summary>Number of folders and messages of the mailbox and their size.</summary>
    public async Task<MailboxTotals> GetTotalsAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<MailFolder> folders = await GetFoldersAsync(cancellationToken).ConfigureAwait(false);
        long messages = 0, bytes = 0;
        foreach (MailFolder folder in folders.Where(f => f.CanOpen))
        {
            ServerFolder contents = await GetContentsAsync(folder, cancellationToken).ConfigureAwait(false);
            messages += contents.Sizes.Count;
            bytes += contents.Sizes.Values.Sum();
        }

        return new MailboxTotals(folders.Count, messages, bytes, DateTimeOffset.Now);
    }

    /// <summary>
    /// State of all messages of a folder, newest first. <paramref name="progress"/> gets the number of loaded messages. The
    /// attachments are only known with <paramref name="withStructure"/>.
    /// </summary>
    public async Task<IReadOnlyList<ServerMessage>> GetMessagesAsync(ServerFolder folder, IProgress<int>? progress, CancellationToken cancellationToken, bool withStructure = true)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var result = new List<ServerMessage>(folder.Sizes.Count);

        // One request per batch, so that opening a mail does not have to wait for a large folder.
        foreach (uint[] batch in folder.Sizes.Keys.OrderDescending().Chunk(BatchSize))
        {
            result.AddRange(await RunAsync(async connection =>
            {
                await OpenAsync(connection, folder, cancellationToken).ConfigureAwait(false);
                return await connection.GetMessagesAsync(batch, withStructure, cancellationToken).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false));
            progress?.Report(result.Count);
        }

        return result;
    }

    /// <summary>Full-text search by the server in header and body.</summary>
    public Task<IReadOnlyList<uint>> SearchTextAsync(ServerFolder folder, string text, CancellationToken cancellationToken) => RunAsync(async connection =>
    {
        await OpenAsync(connection, folder, cancellationToken).ConfigureAwait(false);
        return await connection.SearchTextAsync(text, cancellationToken).ConfigureAwait(false);
    }, cancellationToken);

    /// <summary>Some headers of messages; the value is null when a message does not have the header.</summary>
    public Task<IReadOnlyDictionary<uint, IReadOnlyDictionary<string, string?>>> GetHeadersAsync(ServerFolder folder, IReadOnlyList<uint> uids, IReadOnlyCollection<string> names, CancellationToken cancellationToken) => RunAsync(async connection =>
    {
        await OpenAsync(connection, folder, cancellationToken).ConfigureAwait(false);
        return await connection.GetHeadersAsync(uids, names, cancellationToken).ConfigureAwait(false);
    }, cancellationToken);

    /// <summary>The original message, or null when it no longer exists.</summary>
    public Task<byte[]?> DownloadAsync(ServerFolder folder, uint uid, CancellationToken cancellationToken) => RunAsync(async connection =>
    {
        await OpenAsync(connection, folder, cancellationToken).ConfigureAwait(false);
        using var content = new MemoryStream();
        return await connection.DownloadAsync(uid, content, cancellationToken).ConfigureAwait(false) ? content.ToArray() : null;
    }, cancellationToken);

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        await CloseAsync().ConfigureAwait(false);
    }

    private static async Task OpenAsync(IMailConnection connection, ServerFolder folder, CancellationToken cancellationToken)
    {
        if (await connection.OpenFolderAsync(folder.Folder.FullName, writable: false, cancellationToken).ConfigureAwait(false) != folder.UidValidity)
        {
            throw new MailException("Der Ordner hat sich auf dem Server geändert. Bitte neu laden.");
        }
    }

    private async Task<T> RunAsync<T>(Func<IMailConnection, Task<T>> action, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            bool wasOpen = _connection is not null;
            try
            {
                return await action(await ConnectAsync(cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
            }
            catch (MailException ex) when (ex.ConnectionLost && wasOpen)
            {
                // Servers close idle connections; one new attempt with a fresh one.
                await CloseAsync().ConfigureAwait(false);
                return await action(await ConnectAsync(cancellationToken).ConfigureAwait(false)).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or MailException { ConnectionLost: true })
        {
            // After a cancelled command the state of the connection is unknown.
            await CloseAsync().ConfigureAwait(false);
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<IMailConnection> ConnectAsync(CancellationToken cancellationToken) =>
        _connection ??= await connector.ConnectAsync(account, password, cancellationToken).ConfigureAwait(false);

    private async Task CloseAsync()
    {
        if (_connection is { } connection)
        {
            _connection = null;
            await connection.DisposeAsync().ConfigureAwait(false);
        }
    }
}
