using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

using AnWaImapArchiver.Core.Archive;

using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;

using MimeKit;

namespace AnWaImapArchiver.Core.Mail;

/// <summary>IMAP access through MailKit.</summary>
public sealed class ImapConnector : IMailConnector
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromMinutes(2);

    public async Task<IMailConnection> ConnectAsync(MailAccount account, string password, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);
        var client = new ImapClient { Timeout = (int)s_timeout.TotalMilliseconds };
        try
        {
            // Like the web browsers and HttpClient, an unreachable revocation list does not block the connection.
            client.CheckCertificateRevocation = false;
            if (!account.VerifyCertificate)
            {
                client.ServerCertificateValidationCallback = (_, _, _, _) => true;
            }
            else if (account.CaCertificatePath is { Length: > 0 } caPath)
            {
                X509Certificate2 ca = LoadCertificate(caPath);
                client.ServerCertificateValidationCallback = (_, certificate, _, errors) => IsTrusted(certificate, errors, ca);
            }

            SecureSocketOptions options = account.Security switch
            {
                ConnectionSecurity.StartTls => SecureSocketOptions.StartTls,
                ConnectionSecurity.None => SecureSocketOptions.None,
                _ => SecureSocketOptions.SslOnConnect,
            };
            await client.ConnectAsync(account.Host.Trim(), account.Port, options, cancellationToken).ConfigureAwait(false);
            await client.AuthenticateAsync(account.UserName.Trim(), password, cancellationToken).ConfigureAwait(false);
            return new ImapConnection(client);
        }
        catch (Exception ex)
        {
            client.Dispose();
            if (Translate(ex) is { } translated)
            {
                throw translated;
            }

            throw;
        }
    }

    /// <summary>Accepts a certificate that the system trusts or that was issued by <paramref name="ca"/> for the right host name.</summary>
    internal static bool IsTrusted(X509Certificate? certificate, SslPolicyErrors errors, X509Certificate2 ca)
    {
        if (errors == SslPolicyErrors.None)
        {
            return true;
        }

        // The private CA only replaces the missing trust; a wrong host name or a missing certificate stays an error.
        if (errors != SslPolicyErrors.RemoteCertificateChainErrors || certificate is null)
        {
            return false;
        }

        using var server = new X509Certificate2(certificate);
        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(ca);
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        return chain.Build(server);
    }

    private static X509Certificate2 LoadCertificate(string path)
    {
        try
        {
            return X509CertificateLoader.LoadCertificateFromFile(path);
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            throw new MailException("Das CA-Zertifikat konnte nicht gelesen werden.", innerException: ex);
        }
    }

    /// <summary>German message for an expected failure, or null when the exception is not one of the mail server.</summary>
    internal static MailException? Translate(Exception exception) => exception switch
    {
        MailException mail => mail,
        AuthenticationException =>
            new MailException("Die Anmeldung wurde abgelehnt. Bitte Benutzername und Passwort prüfen; manche Anbieter verlangen ein App-Passwort oder die Freischaltung von IMAP.", true, exception),
        SslHandshakeException =>
            new MailException("Die sichere Verbindung ist fehlgeschlagen. Das Zertifikat des Servers ist nicht vertrauenswürdig oder Port und Verschlüsselung passen nicht zusammen.", true, exception),
        ImapCommandException command =>
            new MailException($"Der Server hat den Befehl abgelehnt: {command.ResponseText}", false, exception),
        FolderNotFoundException =>
            new MailException("Der Ordner ist auf dem Server nicht mehr vorhanden.", false, exception),
        SocketException =>
            new MailException("Der Server ist nicht erreichbar. Bitte Servername, Port und Internetverbindung prüfen.", true, exception),
        ImapProtocolException or ServiceNotConnectedException or ServiceNotAuthenticatedException or IOException or TimeoutException =>
            new MailException("Die Verbindung zum Server wurde unterbrochen.", true, exception),
        NotSupportedException =>
            new MailException("Der Server unterstützt die gewählte Verschlüsselung nicht.", true, exception),
        _ => null,
    };

    private sealed class ImapConnection(ImapClient client) : IMailConnection
    {
        private readonly Dictionary<string, IMailFolder> _folders = new(StringComparer.Ordinal);
        private IMailFolder? _open;

        public bool CanDeleteSingleMessages => client.Capabilities.Contains(ImapCapability.UidPlus);

        public bool CanMove => client.Capabilities.Contains(ImapCapability.Move);

        private IMailFolder Open => _open ?? throw new InvalidOperationException("No folder is open.");

        public Task<IReadOnlyList<MailFolder>> GetFoldersAsync(CancellationToken cancellationToken) => Run<IReadOnlyList<MailFolder>>(async () =>
        {
            _folders.Clear();
            List<IMailFolder> all = await ListAsync(subscribedOnly: false, cancellationToken).ConfigureAwait(false);

            // A namespace such as "INBOX." does not list the inbox itself.
            if (client.Inbox is { } inbox)
            {
                all.Insert(0, inbox);
            }

            var result = new List<MailFolder>();
            foreach (IMailFolder folder in all.Where(f => f.FullName.Length > 0))
            {
                if (_folders.TryAdd(folder.FullName, folder))
                {
                    result.Add(new MailFolder(folder.FullName, PathOf(folder), RoleOf(folder), CanOpen(folder)));
                }
            }

            return result;
        });

        public Task<uint> OpenFolderAsync(string fullName, bool writable, CancellationToken cancellationToken) => Run(async () =>
        {
            IMailFolder folder = await FindAsync(fullName, cancellationToken).ConfigureAwait(false);
            _open = null;
            await folder.OpenAsync(writable ? FolderAccess.ReadWrite : FolderAccess.ReadOnly, cancellationToken).ConfigureAwait(false);
            _open = folder;
            return folder.UidValidity;
        });

        public Task<IReadOnlyList<uint>> GetUidsAsync(CancellationToken cancellationToken) => Run<IReadOnlyList<uint>>(async () =>
        {
            IList<UniqueId> uids = await Open.SearchAsync(SearchQuery.All, cancellationToken).ConfigureAwait(false);
            return [.. uids.Select(u => u.Id).Order()];
        });

        public Task<IReadOnlyList<ServerMessage>> GetMessagesAsync(IReadOnlyList<uint> uids, bool withStructure, CancellationToken cancellationToken) => Run<IReadOnlyList<ServerMessage>>(async () =>
        {
            if (uids.Count == 0)
            {
                return [];
            }

            MessageSummaryItems items = MessageSummaryItems.UniqueId | MessageSummaryItems.InternalDate | MessageSummaryItems.Envelope
                | MessageSummaryItems.Flags | MessageSummaryItems.Size | (withStructure ? MessageSummaryItems.BodyStructure : MessageSummaryItems.None);
            IList<IMessageSummary> summaries = await Open.FetchAsync(ToUniqueIds(uids), items, cancellationToken).ConfigureAwait(false);
            return [.. summaries.Select(s => new ServerMessage(
                s.UniqueId.Id,
                s.InternalDate,
                s.Envelope?.MessageId,
                s.Envelope?.Subject ?? string.Empty,
                s.Envelope?.From?.ToString() ?? string.Empty,
                s.Size ?? 0,
                s.Flags?.HasFlag(MessageFlags.Flagged) == true,
                s.Flags?.HasFlag(MessageFlags.Seen) == true,
                string.Join(", ", new[] { s.Envelope?.To, s.Envelope?.Cc }.Where(l => l?.Count > 0)),
                withStructure && s.Attachments?.Any() == true,
                s.Flags?.HasFlag(MessageFlags.Answered) == true,
                s.Flags?.HasFlag(MessageFlags.Draft) == true,
                [.. s.Keywords ?? Enumerable.Empty<string>()]))];
        });

        public Task<IReadOnlyDictionary<uint, long>> GetSizesAsync(IReadOnlyList<uint> uids, CancellationToken cancellationToken) => Run<IReadOnlyDictionary<uint, long>>(async () =>
        {
            if (uids.Count == 0)
            {
                return new Dictionary<uint, long>();
            }

            IList<IMessageSummary> summaries = await Open.FetchAsync(ToUniqueIds(uids), MessageSummaryItems.UniqueId | MessageSummaryItems.Size, cancellationToken).ConfigureAwait(false);
            return summaries.DistinctBy(s => s.UniqueId.Id).ToDictionary(s => s.UniqueId.Id, s => (long)(s.Size ?? 0));
        });

        public Task<IReadOnlyDictionary<uint, IReadOnlyDictionary<string, string?>>> GetHeadersAsync(IReadOnlyList<uint> uids, IReadOnlyCollection<string> names, CancellationToken cancellationToken) =>
            Run<IReadOnlyDictionary<uint, IReadOnlyDictionary<string, string?>>>(async () =>
            {
                if (uids.Count == 0)
                {
                    return new Dictionary<uint, IReadOnlyDictionary<string, string?>>();
                }

                IList<IMessageSummary> summaries = await Open.FetchAsync(ToUniqueIds(uids), new FetchRequest(MessageSummaryItems.UniqueId, names), cancellationToken).ConfigureAwait(false);
                return summaries.Where(s => s.Headers is not null).DistinctBy(s => s.UniqueId.Id).ToDictionary(s => s.UniqueId.Id, s => MessageContent.HeadersOf(s.Headers!, names));
            });

        public Task AddFlagsAsync(IReadOnlyList<uint> uids, bool flagged, bool seen, CancellationToken cancellationToken) => Run(async () =>
        {
            MessageFlags flags = (flagged ? MessageFlags.Flagged : 0) | (seen ? MessageFlags.Seen : 0);
            if (flags != 0 && uids.Count > 0)
            {
                await Open.AddFlagsAsync(ToUniqueIds(uids), flags, true, cancellationToken).ConfigureAwait(false);
            }

            return true;
        });

        public Task<IReadOnlyList<uint>> SearchTextAsync(string text, CancellationToken cancellationToken) => Run<IReadOnlyList<uint>>(async () =>
        {
            IList<UniqueId> uids = await Open.SearchAsync(SearchQuery.MessageContains(text), cancellationToken).ConfigureAwait(false);
            return [.. uids.Select(u => u.Id)];
        });

        public async Task<bool> DownloadAsync(uint uid, Stream target, CancellationToken cancellationToken)
        {
            Stream? source = await Run<Stream?>(async () =>
            {
                try
                {
                    return await Open.GetStreamAsync(new UniqueId(uid), cancellationToken).ConfigureAwait(false);
                }
                catch (MessageNotFoundException)
                {
                    return null;
                }
            }).ConfigureAwait(false);
            if (source is null)
            {
                return false;
            }

            // The content is complete here; an IOException below comes from the archive folder, not from the server.
            await using (source.ConfigureAwait(false))
            {
                await source.CopyToAsync(target, cancellationToken).ConfigureAwait(false);
            }

            return true;
        }

        public Task DeleteAsync(IReadOnlyList<uint> uids, CancellationToken cancellationToken) => Run(async () =>
        {
            if (!CanDeleteSingleMessages)
            {
                throw new InvalidOperationException("The server does not support UIDPLUS.");
            }

            IList<UniqueId> ids = ToUniqueIds(uids);
            await Open.AddFlagsAsync(ids, MessageFlags.Deleted, true, cancellationToken).ConfigureAwait(false);
            await Open.ExpungeAsync(ids, cancellationToken).ConfigureAwait(false);
            return true;
        });

        public Task MoveAsync(IReadOnlyList<uint> uids, string folder, CancellationToken cancellationToken) => Run(async () =>
        {
            if (!CanMove)
            {
                throw new InvalidOperationException("The server does not support MOVE.");
            }

            await Open.MoveToAsync(ToUniqueIds(uids), await FindAsync(folder, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
            return true;
        });

        public Task<MessageCopies> CopyAsync(IReadOnlyList<uint> uids, string folder, CancellationToken cancellationToken) => Run(async () =>
        {
            UniqueIdMap map = await Open.CopyToAsync(ToUniqueIds(uids), await FindAsync(folder, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
            return new MessageCopies(map.Destination.Count > 0 ? map.Destination[0].Validity : 0,
                map.Source.Zip(map.Destination).ToDictionary(p => p.First.Id, p => p.Second.Id));
        });

        public Task<MessageLocation> AppendAsync(string folder, byte[] content, ServerMessage state, CancellationToken cancellationToken) => Run(async () =>
        {
            IMailFolder target = await FindAsync(folder, cancellationToken).ConfigureAwait(false);
            MessageFlags flags = (state.IsSeen ? MessageFlags.Seen : 0) | (state.IsFlagged ? MessageFlags.Flagged : 0)
                | (state.IsAnswered ? MessageFlags.Answered : 0) | (state.IsDraft ? MessageFlags.Draft : 0);
            using MimeMessage message = Parse(content);
            var request = new AppendRequest(message, flags, state.Keywords ?? [], state.ReceivedAt ?? DateTimeOffset.Now);
            UniqueId? uid = await target.AppendAsync(FormatOptions.Default, request, cancellationToken).ConfigureAwait(false);
            return uid is { } id ? new MessageLocation(id.Validity, id.Id) : throw new MailException("Der Zielserver hat die Kopie nicht bestätigt.");
        });

        public Task<string> GetOrCreateFolderAsync(string? parent, string name, CancellationToken cancellationToken) => Run(async () =>
        {
            IMailFolder above = parent is null ? client.GetFolder(client.PersonalNamespaces[0]) : await FindAsync(parent, cancellationToken).ConfigureAwait(false);
            char separator = above.DirectorySeparator;
            name = name.Trim();
            if (separator != '\0')
            {
                name = name.Replace(separator, '_');
            }

            string fullName = above.FullName.Length == 0 ? name : above.FullName + separator + name;
            if (_folders.ContainsKey(fullName))
            {
                return fullName;
            }

            IMailFolder folder;
            try
            {
                folder = await above.CreateAsync(name, true, cancellationToken).ConfigureAwait(false)
                    ?? throw new MailException($"Der Ordner „{name}“ konnte nicht angelegt werden.");
            }
            catch (ArgumentException ex)
            {
                throw new MailException($"„{name}“ ist kein gültiger Ordnername.", innerException: ex);
            }

            _folders[folder.FullName] = folder;
            try
            {
                // Mail programs often show subscribed folders only.
                await folder.SubscribeAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (ImapCommandException)
            {
                // The folder exists; that is what counts.
            }

            return folder.FullName;
        });

        private static MimeMessage Parse(byte[] content)
        {
            try
            {
                return MimeMessage.Load(new MemoryStream(content));
            }
            catch (FormatException ex)
            {
                throw new MailException("Die Mail ist beschädigt und kann nicht kopiert werden.", innerException: ex);
            }
        }

        private async Task<IMailFolder> FindAsync(string fullName, CancellationToken cancellationToken)
        {
            if (!_folders.TryGetValue(fullName, out IMailFolder? folder))
            {
                folder = await client.GetFolderAsync(fullName, cancellationToken).ConfigureAwait(false);
                _folders[fullName] = folder;
            }

            return folder;
        }

        public Task DeleteFolderAsync(string fullName, CancellationToken cancellationToken) => Run(async () =>
        {
            if (_open is { IsOpen: true })
            {
                // Without expunge: closing must never remove messages that another client has marked as deleted.
                await _open.CloseAsync(false, cancellationToken).ConfigureAwait(false);
            }

            _open = null;
            IMailFolder folder = _folders.TryGetValue(fullName, out IMailFolder? known) ? known : await client.GetFolderAsync(fullName, cancellationToken).ConfigureAwait(false);
            await folder.DeleteAsync(cancellationToken).ConfigureAwait(false);
            _folders.Remove(fullName);
            try
            {
                // A server keeps the subscription of a deleted folder (RFC 3501, 6.3.6); mail programs would go on showing it.
                await folder.UnsubscribeAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (ImapCommandException)
            {
                // The folder is deleted; some servers refuse this because the subscription went with it.
            }

            return true;
        });

        public Task<int> UnsubscribeMissingFoldersAsync(CancellationToken cancellationToken) => Run(async () =>
        {
            HashSet<string> existing = [.. (await ListAsync(subscribedOnly: false, cancellationToken).ConfigureAwait(false))
                .Where(f => !f.Attributes.HasFlag(FolderAttributes.NonExistent)).Select(f => f.FullName)];
            if (existing.Count == 0)
            {
                // A mailbox always has folders; without a list nothing can be called missing.
                return 0;
            }

            int count = 0;
            foreach (IMailFolder folder in await ListAsync(subscribedOnly: true, cancellationToken).ConfigureAwait(false))
            {
                if (folder.FullName.Length > 0 && !existing.Contains(folder.FullName) && !folder.FullName.Equals("INBOX", StringComparison.OrdinalIgnoreCase))
                {
                    await folder.UnsubscribeAsync(cancellationToken).ConfigureAwait(false);
                    count++;
                }
            }

            return count;
        });

        private async Task<List<IMailFolder>> ListAsync(bool subscribedOnly, CancellationToken cancellationToken)
        {
            var all = new List<IMailFolder>();
            foreach (FolderNamespace personal in client.PersonalNamespaces)
            {
                all.AddRange(await client.GetFoldersAsync(personal, StatusItems.None, subscribedOnly, cancellationToken).ConfigureAwait(false));
            }

            return all;
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (client.IsConnected)
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    await client.DisconnectAsync(true, timeout.Token).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException || Translate(ex) is not null)
            {
                // The work is done; a failed logout changes nothing.
            }

            client.Dispose();
        }

        private static async Task<T> Run<T>(Func<Task<T>> action)
        {
            try
            {
                return await action().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not (MailException or OperationCanceledException) && Translate(ex) is not null)
            {
                throw Translate(ex)!;
            }
        }

        private static List<UniqueId> ToUniqueIds(IReadOnlyList<uint> uids) => [.. uids.Order().Select(u => new UniqueId(u))];

        private static bool CanOpen(IMailFolder folder) => (folder.Attributes & (FolderAttributes.NoSelect | FolderAttributes.NonExistent)) == 0;

        private static string[] PathOf(IMailFolder folder) => folder.DirectorySeparator == '\0'
            ? [folder.FullName]
            : folder.FullName.Split(folder.DirectorySeparator, StringSplitOptions.RemoveEmptyEntries);

        private static FolderRole RoleOf(IMailFolder folder)
        {
            FolderAttributes attributes = folder.Attributes;
            return attributes.HasFlag(FolderAttributes.Inbox) || folder.FullName.Equals("INBOX", StringComparison.OrdinalIgnoreCase) ? FolderRole.Inbox
                : attributes.HasFlag(FolderAttributes.Junk) ? FolderRole.Junk
                : attributes.HasFlag(FolderAttributes.Trash) ? FolderRole.Trash
                : attributes.HasFlag(FolderAttributes.Drafts) ? FolderRole.Drafts
                : attributes.HasFlag(FolderAttributes.Sent) ? FolderRole.Sent
                : attributes.HasFlag(FolderAttributes.All) ? FolderRole.All
                : FolderSelection.RoleFromName(folder.Name);
        }
    }
}
