using AnWaImapArchiver.Core.Mail;

using Microsoft.Extensions.Logging;

namespace AnWaImapArchiver.Core.Archive;

/// <summary>Flags mails on the server and marks them as read. It is the only code that changes the state of a mail, and it never removes a flag.</summary>
public sealed class ServerFlags(IMailConnector connector, ILogger<ServerFlags> logger)
{
    /// <summary>Throws <see cref="MailException"/> when a folder has changed or the server refuses.</summary>
    public async Task AddAsync(MailAccount account, string password, IReadOnlyList<MailSelection> selections, bool flagged, bool seen, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(selections);
        await using IMailConnection connection = await connector.ConnectAsync(account, password, cancellationToken).ConfigureAwait(false);
        int count = 0;
        foreach (MailSelection selection in selections)
        {
            if (selection.Uids is null || await connection.OpenFolderAsync(selection.Folder.FullName, writable: true, cancellationToken).ConfigureAwait(false) != selection.UidValidity)
            {
                throw new MailException($"Ordner „{selection.Folder.FullName}“ hat sich auf dem Server geändert.");
            }

            foreach (uint[] batch in selection.Uids.Order().Chunk(ServerDeletion.BatchSize))
            {
                await connection.AddFlagsAsync(batch, flagged, seen, cancellationToken).ConfigureAwait(false);
                count += batch.Length;
            }
        }

        logger.LogInformation("Changed the flags of {Count} messages of account {Account}.", count, account.Id);
    }
}
