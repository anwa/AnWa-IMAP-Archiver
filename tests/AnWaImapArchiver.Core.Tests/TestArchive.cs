using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace AnWaImapArchiver.Core.Tests;

/// <summary>A server, an account and an archive in a temporary folder.</summary>
public sealed class TestArchive : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "AnWaImapArchiver.Tests", Guid.NewGuid().ToString("N"));

    public TestArchive(bool uidPlus = true)
    {
        Server = new FakeImapServer { SupportsUidPlus = uidPlus };
        Inbox = Server.Add("INBOX");
        Account = AccountFor(Server);
        Root = Path.Combine(_folder, "Archiv");
        Directory.CreateDirectory(Root);
        Archive = Open();
    }

    public FakeImapServer Server { get; }

    public FakeFolder Inbox { get; }

    public MailAccount Account { get; set; }

    public string Root { get; }

    public MailArchive Archive { get; private set; }

    public ServerCleanup Cleanup { get; } = new(new ImapConnector(), new ServerDeletion(new ImapConnector(), NullLogger<ServerDeletion>.Instance), NullLogger<ServerCleanup>.Instance);

    public ServerDeletion Deletion { get; } = new(new ImapConnector(), NullLogger<ServerDeletion>.Instance);

    public ServerMove Move { get; } = new(new ImapConnector(), new ServerDeletion(new ImapConnector(), NullLogger<ServerDeletion>.Instance), NullLogger<ServerMove>.Instance);

    public ArchiveMaintenance Maintenance { get; } = new(NullLogger<ArchiveMaintenance>.Instance);

    public ArchiveMove ArchiveMove { get; } = new(NullLogger<ArchiveMove>.Instance);

    public string[] Files => Directory.GetFiles(Root, "*.eml", SearchOption.AllDirectories);

    public static MailAccount AccountFor(FakeImapServer server) => new()
    {
        Name = "Privat",
        Host = "127.0.0.1",
        Port = server.Port,
        Security = ConnectionSecurity.None,
        UserName = server.User,
    };

    public MailArchive Open(string index = "Index") => Archive = MailArchive.Open(Root, Path.Combine(_folder, index));

    public Task<ArchiveRunResult> RunAsync(CancellationToken? cancellationToken = null, IProgress<ArchiveProgress>? progress = null, ArchiveRequest? request = null) =>
        new ArchiveRunner(new ImapConnector(), Deletion, NullLogger<ArchiveRunner>.Instance)
            .RunAsync(Archive, Account, FakeImapServer.Password, request ?? new ArchiveRequest(), progress, cancellationToken ?? TestContext.Current.CancellationToken);

    public void Dispose()
    {
        Server.Dispose();
        if (Directory.Exists(_folder))
        {
            // Only the connections of this test: clearing all pools disturbs the tests that run at the same time.
            foreach (string index in Directory.GetFiles(_folder, "*.db", SearchOption.AllDirectories))
            {
                using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = index, ForeignKeys = true, DefaultTimeout = 30 }.ToString());
                SqliteConnection.ClearPool(connection);
            }

            // SQLite keeps a file open until the statements of collected commands are finalized.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Directory.Delete(_folder, recursive: true);
        }
    }
}
