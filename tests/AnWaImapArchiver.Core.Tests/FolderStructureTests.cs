using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;
using AnWaImapArchiver.Core.Services;

using Microsoft.Extensions.Logging.Abstractions;

namespace AnWaImapArchiver.Core.Tests;

public sealed class FolderStructureTests
{
    public static IReadOnlyList<PlannedFolder> Plan { get; } = FolderStructure.Normalize([new("Finanzen/Rechnungen", "Belege"), new("Finanzen/Bank"), new("Einkäufe")]);

    [Fact]
    public void A_structure_is_sorted_complete_and_without_doubles()
    {
        IReadOnlyList<PlannedFolder> folders = FolderStructure.Normalize([new("B/ Zwei "), new("a"), new("b/Eins", "Text"), new("B/eins", "Anderer")]);

        Assert.Equal([new("a"), new("B"), new("B/Eins", "Text"), new("B/Zwei")], folders);
    }

    [Fact]
    public void Folders_are_added_renamed_described_and_removed()
    {
        IReadOnlyList<PlannedFolder> folders = FolderStructure.Add(Plan, "Finanzen", " Steuer ", out string added);
        Assert.Equal("Finanzen/Steuer", added);

        folders = FolderStructure.Describe(folders, added, " Bescheide ");
        folders = FolderStructure.Rename(folders, "Finanzen", "Geld", out string renamed);
        Assert.Equal("Geld", renamed);
        Assert.Equal(["Einkäufe", "Geld", "Geld/Bank", "Geld/Rechnungen", "Geld/Steuer"], folders.Select(f => f.Folder));
        Assert.Equal("Bescheide", folders[^1].Description);
        Assert.Equal("Belege", folders[^2].Description);

        // Only the case changes.
        Assert.Contains(FolderStructure.Rename(folders, "Geld", "GELD", out _), f => f.Folder == "GELD/Bank");
        Assert.Equal(["Einkäufe"], FolderStructure.Remove(folders, "Geld").Select(f => f.Folder));
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData(null, "A/B")]
    [InlineData(null, "A\\B")]
    [InlineData(null, "Inbox")]
    [InlineData(null, "finanzen")]
    [InlineData("Finanzen", "BANK")]
    public void Names_that_do_not_work_are_refused(string? parent, string name) =>
        Assert.Throws<StructureException>(() => FolderStructure.Add(Plan, parent, name, out _));

    [Fact]
    public void A_mailbox_is_compared_with_the_structure()
    {
        MailFolder[] mailbox =
        [
            Folder("INBOX", FolderRole.Inbox), Folder("finanzen"), Folder("finanzen/Bank"), Folder("INBOX/Einkäufe"), Folder("Alt"),
            Folder("Trash", FolderRole.Trash), new("Nur Ordner", ["Nur Ordner"], FolderRole.None, false),
        ];

        StructureComparison comparison = FolderStructure.Compare(Plan, mailbox);

        Assert.Equal(["INBOX/Einkäufe", "finanzen", "finanzen/Bank", null], comparison.Folders.Select(f => f.Existing?.FullName));
        Assert.Equal(["Alt"], comparison.Extra.Select(f => f.FullName));
    }

    private static MailFolder Folder(string name, FolderRole role = FolderRole.None) => new(name, name.Split('/'), role, true);
}

public sealed class FolderCreationTests : IDisposable
{
    private readonly TestArchive _test = new();

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private static IReadOnlyList<PlannedFolder> Plan => FolderStructureTests.Plan;

    public void Dispose() => _test.Dispose();

    [Fact]
    public async Task Only_missing_folders_are_created_on_the_server()
    {
        _test.Server.Add("finanzen");
        _test.Server.Add("Alt");

        FolderCreation result = await _test.Move.CreateFoldersAsync(_test.Account, FakeImapServer.Password, Plan, Cancellation);

        Assert.Equal(3, result.Created);
        Assert.Empty(result.Problems);
        Assert.Equal(["INBOX", "finanzen", "Alt"], _test.Server.Folders.Take(3).Select(f => f.Name));
        Assert.Equal(6, _test.Server.Folders.Count);
        Assert.Contains("finanzen/Bank", _test.Server.Folders.Select(f => f.Name));
        Assert.Contains("finanzen/Rechnungen", _test.Server.Subscriptions);
        Assert.DoesNotContain(_test.Server.Commands, c => c.StartsWith("DELETE", StringComparison.Ordinal) || c.StartsWith("SELECT", StringComparison.Ordinal));

        Assert.Equal(0, (await _test.Move.CreateFoldersAsync(_test.Account, FakeImapServer.Password, Plan, Cancellation)).Created);
        Assert.Equal(6, _test.Server.Folders.Count);
    }

    [Fact]
    public async Task A_refused_folder_does_not_stop_the_others()
    {
        _test.Server.RefusedFolder = "Finanzen";

        FolderCreation result = await _test.Move.CreateFoldersAsync(_test.Account, FakeImapServer.Password, Plan, Cancellation);

        Assert.Equal(1, result.Created);
        Assert.Contains("Finanzen", Assert.Single(result.Problems), StringComparison.Ordinal);
        Assert.Equal(2, _test.Server.Folders.Count);
    }

    [Fact]
    public async Task Folders_of_the_archive_are_created_and_take_mails()
    {
        _test.Inbox.Add("Eins");
        await _test.RunAsync();
        var account = new ArchivedAccount(_test.Account.Identity, _test.Account.Name);
        string[] files = _test.Files;

        Assert.Equal(4, _test.ArchiveMove.CreateFolders(_test.Archive, account, Plan, Cancellation).Created);
        Assert.Equal(0, _test.ArchiveMove.CreateFolders(_test.Archive, account, Plan, Cancellation).Created);
        Assert.Equal(files, _test.Files);
        Assert.Equal(["INBOX"], Names(null));
        Assert.Equal(["INBOX", "Einkäufe", "Finanzen", "Finanzen/Bank", "Finanzen/Rechnungen"], Names(Plan));

        // The archive describes itself: a new index knows the empty folders, too.
        MailArchive archive = _test.Open("Index2");
        await _test.Maintenance.RebuildAsync(archive, null, Cancellation);
        Assert.Equal(5, Names(Plan).Length);
        Assert.Equal(4, ArchiveMove.GetEmptyPlanned(archive, account.Identity, Plan).Count);

        IndexedFolder inbox = archive.Index.GetFolders().Single(f => f.FullName == "INBOX");
        MoveResult moved = _test.ArchiveMove.Move(archive, [new ArchiveSelection(inbox, [archive.Index.GetAll()[0].Id], false)], new ArchiveTarget(account, "Finanzen/Bank"), false, null, Cancellation);
        Assert.Equal(1, moved.Moved);
        Assert.Equal(["Finanzen", "Finanzen/Bank"], Names(null));
        Assert.Equal(["Einkäufe", "Finanzen", "Finanzen/Bank", "Finanzen/Rechnungen"], Names(Plan));

        string[] Names(IReadOnlyList<PlannedFolder>? planned) => [.. ArchiveMove.GetTargets(_test.Archive, account.Identity, planned).Select(f => f.FullName)];
    }

    [Fact]
    public void A_missing_archive_is_not_created()
    {
        string root = _test.Root;
        Directory.Delete(root, recursive: true);

        Assert.Throws<ArchiveException>(() => _test.ArchiveMove.CreateFolders(_test.Archive, new ArchivedAccount("a@b", "A"), Plan, Cancellation));
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public void A_structure_is_saved_exported_and_imported()
    {
        var store = new StructureStore(NullLogger<StructureStore>.Instance, new Location(_test.Root));
        Assert.Empty(store.Load(out string? problem));
        store.Save(Plan);
        Assert.Equal(Plan, store.Load(out problem));
        Assert.Null(problem);

        string exported = Path.Combine(_test.Root, "Export.json");
        StructureStore.Export(exported, Plan);
        Assert.Equal(Plan, StructureStore.Import(exported));

        foreach (string content in new[] { "kaputt", "[]", "{}", "{\"Folders\":[{\"Folder\":\"A\"}]}" })
        {
            File.WriteAllText(exported, content);
            Assert.Throws<StructureException>(() => StructureStore.Import(exported));
        }

        File.WriteAllText(Path.Combine(_test.Root, StructureStore.FileName), "kaputt");
        Assert.Empty(store.LoadOrEmpty());
        Assert.Empty(store.Load(out problem));
        Assert.NotNull(problem);
        Assert.Single(Directory.GetFiles(_test.Root, "*.defekt-*"));
    }

    private sealed record Location(string DirectoryPath) : IUserDataLocation;
}
