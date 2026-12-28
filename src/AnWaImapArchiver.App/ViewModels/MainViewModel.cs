using System.Collections.ObjectModel;
using System.ComponentModel;

using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;
using AnWaImapArchiver.Core.Rules;
using AnWaImapArchiver.Core.Services;
using AnWaImapArchiver.Core.Thunderbird;
using AnWaImapArchiver.Services;
using AnWaImapArchiver.Windows;

using AnWaSoft.Design.Wpf.Status;

using MaterialDesignThemes.Wpf;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace AnWaImapArchiver.ViewModels;

/// <summary>
/// State of the main window. Work on the server, the archive and the index runs on worker threads, one operation at a
/// time; the properties are changed on the UI thread only.
/// </summary>
public sealed class MainViewModel(ISettingsService settings, AccountStore accountStore, ICredentialStore credentials, IUserDataLocation userData,
    IMailConnector connector, ArchiveRunner runner, ArchiveMaintenance maintenance, ServerDeletion deletion, ServerMove move, ArchiveMove archiveMove, RulePlanner rulePlanner, RuleRunner ruleRunner, ThunderbirdCache thunderbird, BrowserViewModel browser, ILogger<MainViewModel> logger) : Observable
{
    private List<MailAccount> _accounts = [];
    private List<ArchivedAccount> _archivedAccounts = [];
    private CancellationTokenSource? _operation;
    private bool _refreshing;
    private readonly CancellationTokenSource _reading = new();
    private readonly List<Guid> _toRead = [];
    private readonly Dictionary<Guid, string> _unreadable = [];
    private Guid? _readingNow;
    private bool _readsMailboxes;

    /// <summary>The opened archive, or null while there is none.</summary>
    public MailArchive? Archive { get; private set; }

    public IReadOnlyList<MailAccount> Accounts => _accounts;

    public ObservableCollection<AccountItem> AccountItems { get; } = [];

    /// <summary>Folders and mails of the selected account.</summary>
    public BrowserViewModel Browser { get; } = browser;

    /// <summary>The running operation, for closing the window; completed when nothing runs.</summary>
    public Task Running { get; private set; } = Task.CompletedTask;

    public string AccountFilter
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                RefreshAccounts();
            }
        }
    } = string.Empty;

    public AccountItem? SelectedAccount
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(HasAccount));
                Raise(nameof(CanArchive));
                Raise(nameof(CanCleanUp));
                Raise(nameof(CanEditAccount));
                Raise(nameof(ArchiveButtonText));
                if (!_refreshing)
                {
                    _ = ShowAccountAsync();
                }
            }
        }
    }

    public string StatusLine
    {
        get;
        private set => Set(ref field, value);
    } = string.Empty;

    public bool HasArchive => Archive is not null;

    public bool IsBusy
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(IsIdle));
                Raise(nameof(CanArchive));
                Raise(nameof(CanCleanUp));
                Raise(nameof(CanEditAccount));
            }
        }
    }

    public bool IsIdle => !IsBusy;

    public bool HasAccount => SelectedAccount?.Account is not null;

    public bool CanEditAccount => IsIdle && HasAccount;

    public bool CanArchive => IsIdle && HasArchive && (SelectedAccount is { IsAll: true } ? _accounts.Count > 0 : HasAccount);

    public bool CanCleanUp => IsIdle && HasArchive && HasAccount;

    public string ArchiveButtonText => SelectedAccount is { IsAll: false } ? "Konto archivieren" : "Alle archivieren";

    #region Banner

    public bool HasBanner
    {
        get;
        private set => Set(ref field, value);
    }

    public StatusKind BannerKind
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(BannerIcon));
            }
        }
    }

    public PackIconKind BannerIcon => MessageIcon(BannerKind);

    public string BannerTitle
    {
        get;
        private set => Set(ref field, value);
    } = string.Empty;

    public string BannerText
    {
        get;
        private set => Set(ref field, value);
    } = string.Empty;

    public double ProgressValue
    {
        get;
        private set => Set(ref field, value);
    }

    public bool ProgressUnknown
    {
        get;
        private set => Set(ref field, value);
    } = true;

    public void ShowBanner(StatusKind kind, string title, string text)
    {
        BannerKind = kind;
        BannerTitle = title;
        BannerText = text;
        HasBanner = true;
    }

    public void HideBanner() => HasBanner = false;

    private static PackIconKind MessageIcon(StatusKind kind) => AnWaSoft.Design.Wpf.Controls.MessageDialog.IconFor(kind).Icon;

    #endregion

    #region Archive

    /// <summary>Loads the accounts and opens the archive of the settings.</summary>
    public async Task InitializeAsync()
    {
        string? problem;
        try
        {
            _accounts = [.. accountStore.Load(out problem)];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Without the list, saving would overwrite the accounts; the user has to solve the problem first.
            logger.LogError(ex, "The accounts could not be read.");
            ShowBanner(StatusKind.Error, "Die Konten konnten nicht gelesen werden", ex.Message);
            RefreshAccounts();
            return;
        }

        RefreshAccounts();
        await OpenArchiveAsync(settings.Load().ArchiveDirectory);
        if (problem is not null)
        {
            ShowBanner(StatusKind.Error, "Kontendatei beschädigt", problem);
        }

        Browser.MailboxRead += SaveMailbox;
        ReadMailboxes(_accounts);
    }

    /// <summary>Saves another archive folder and opens it.</summary>
    public async Task ChangeArchiveAsync(string directory)
    {
        AppSettings current = settings.Load();
        current.ArchiveDirectory = directory;
        if (!settings.Save(current))
        {
            ShowBanner(StatusKind.Error, "Der Archivordner konnte nicht gespeichert werden", "Einzelheiten stehen im Protokoll.");
            return;
        }

        await OpenArchiveAsync(directory);
    }

    public string? ArchiveDirectory => settings.Load().ArchiveDirectory;

    public async Task OpenArchiveAsync(string? directory)
    {
        SetArchive(null);
        if (string.IsNullOrWhiteSpace(directory))
        {
            ShowBanner(StatusKind.Warning, "Noch kein Archivordner gewählt", "Bitte über das Ordnersymbol in der Titelleiste festlegen, wo die Mails gespeichert werden, zum Beispiel auf einem NAS.");
            await ReloadAsync();
            return;
        }

        await RunAsync("Archiv wird geöffnet", async cancellation =>
        {
            MailArchive archive = MailArchive.Open(directory, Path.Combine(userData.DirectoryPath, "Index"));
            RebuildResult? rebuilt = archive.Index.NeedsRebuild ? await maintenance.RebuildAsync(archive, MaintenanceProgress(), cancellation) : null;
            return () =>
            {
                SetArchive(archive);
                HideBanner();
                if (rebuilt is { Messages: > 0 })
                {
                    ShowRebuilt(rebuilt);
                }
            };
        });
        await ReloadAsync();
    }

    /// <summary>Accounts that <see cref="ArchiveAsync"/> works on: the selected one or all.</summary>
    public IReadOnlyList<MailAccount> AccountsToArchive => SelectedAccount?.Account is { } single ? [single] : _accounts;

    /// <summary>Archives the selected account or all accounts, one after the other.</summary>
    public async Task ArchiveAsync(ArchiveRequest request)
    {
        if (Archive is not { } archive || !CanArchive)
        {
            return;
        }

        MailAccount[] accounts = [.. AccountsToArchive];
        await RunAsync(request.DeleteOnServer ? "Mails werden ins Archiv verschoben" : "Mails werden ins Archiv kopiert", async cancellation =>
        {
            int added = 0, failed = 0, deleted = 0, folders = 0;
            long bytes = 0, saved = 0;
            var problems = new List<string>();
            for (int i = 0; i < accounts.Length; i++)
            {
                MailAccount account = accounts[i];
                string prefix = accounts.Length == 1 ? account.Name : $"{account.Name} ({i + 1} von {accounts.Length})";
                var progress = new Progress<ArchiveProgress>(p => ShowProgress(
                    $"{prefix} – Ordner {p.FolderNumber} von {p.FolderCount}: {p.Folder}" + (p.Total == 0 ? string.Empty : p.Deleting ? $" – {p.Done:N0} von {p.Total:N0} Mails geprüft und vom Server gelöscht" : $" – {p.Done:N0} von {p.Total:N0} neuen Mails"), p.Done, p.Total));
                string text;
                bool ok = false;
                try
                {
                    // One account that fails never stops the others.
                    string password = credentials.Read(account.Id) ?? throw new MailException("Für das Konto ist kein Passwort gespeichert.");
                    ArchiveRunResult result = await runner.RunAsync(archive, account, password, request, progress, cancellation);
                    deleted += result.Deleted;
                    saved += result.DeletedBytes;
                    folders += result.FoldersDeleted;
                    added += result.Added;
                    bytes += result.Bytes;
                    ok = result.IsComplete;
                    text = Format.Saved(result.DeletedBytes) + (result.Added == 0 && ok ? "keine neuen Mails" : $"{Format.Mails(result.Added)} neu") + (result.Deleted > 0 ? $", {result.Deleted:N0} vom Server gelöscht" : string.Empty) + (ok ? string.Empty : ", unvollständig");
                    problems.AddRange(result.Problems.Select(p => $"{account.Name}: {p}"));
                }
                catch (Exception ex) when (ex is MailException or Win32Exception)
                {
                    logger.LogError(ex, "Account {Account} could not be archived.", account.Id);
                    text = "Fehler";
                    problems.Add($"{account.Name}: {ex.Message}");
                }

                failed += ok ? 0 : 1;
                Post(() => SaveRun(account.Id, ok, text));
            }

            return () => ShowBanner(problems.Count == 0 ? StatusKind.Ok : StatusKind.Warning,
                (added == 0 ? "Keine neuen Mails" : $"{Format.Mails(added)} archiviert ({Format.Size(bytes)})") + (failed == 0 ? string.Empty : $" – {failed} von {accounts.Length} Konten mit Problemen"),
                (!request.DeleteOnServer ? "Auf dem Server wurde nichts geändert."
                    : $"{Format.Mails(deleted)} nach Prüfung der vollständigen Kopie vom Server gelöscht" + (saved > 0 ? $", {Format.Size(saved)} eingespart" : string.Empty) + (folders > 0 ? $", dazu {folders:N0} leere Ordner." : "; die Ordner blieben stehen."))
                + string.Concat(problems.Select(p => Environment.NewLine + p)));
        });
        ForgetServer(accounts);
        await ReloadAsync();
        if (request.DeleteOnServer)
        {
            ReadMailboxes(accounts);
        }
    }

    /// <summary>The folders of an account as they are on the server now, in the order of the folder list.</summary>
    public Task<IReadOnlyList<MailFolder>> GetFoldersAsync(MailAccount account, CancellationToken cancellation) => Task.Run<IReadOnlyList<MailFolder>>(async () =>
    {
        string password = credentials.Read(account.Id) ?? throw new MailException("Für das Konto ist kein Passwort gespeichert.");
        await using IMailConnection connection = await connector.ConnectAsync(account, password, cancellation);
        return FolderTree.Sort(await connection.GetFoldersAsync(cancellation));
    }, cancellation);

    /// <summary>Moves the selected mails on the server to another folder or account.</summary>
    public async Task MoveOnServerAsync(IReadOnlyList<MailSelection> selection, MailAccount target, string? folder, string? newFolder, bool keepFolders)
    {
        if (SelectedAccount?.Account is not { } account)
        {
            return;
        }

        await RunAsync("Mails werden verschoben", async cancellation =>
        {
            const string missing = "Für das Konto „{0}“ ist kein Passwort gespeichert.";
            string password = credentials.Read(account.Id) ?? throw new MailException(string.Format(null, missing, account.Name));
            string targetPassword = credentials.Read(target.Id) ?? throw new MailException(string.Format(null, missing, target.Name));
            bool same = account.Identity == target.Identity;
            var progress = new Progress<ArchiveProgress>(p => ShowProgress($"Ordner {p.FolderNumber} von {p.FolderCount}: {p.Folder} – {p.Done:N0} von {p.Total:N0} Mails", p.Done, p.Total));
            MoveResult result = await move.MoveAsync(account, password, selection, new MoveTarget(target, targetPassword, folder, newFolder), keepFolders, progress, cancellation);
            string where = same ? string.Empty : $" nach „{target.Name}“";
            if (result.Moved + result.FoldersMoved > 0)
            {
                Post(() => SaveChange(account.Id, (same ? string.Empty : Format.Saved(result.Bytes)) + $"{MovedText(result)}{where} verschoben", result.IsComplete));
            }

            return () => ShowMoved(result, where, same || result.Bytes == 0 ? string.Empty : $"In „{account.Name}“ {Format.Size(result.Bytes)} eingespart.");
        });
        MailAccount[] changed = [.. new[] { account, target }.DistinctBy(a => a.Id)];
        ForgetServer(changed);
        await ReloadAsync();
        ReadMailboxes(changed);
    }

    /// <summary>The folders of a mailbox on the server, or in the archive when <paramref name="account"/> has none, with the empty ones of the planned structure.</summary>
    public Task<IReadOnlyList<MailFolder>> GetFoldersAsync(MoveAccount account, IReadOnlyList<PlannedFolder> planned, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(account);
        return account.Account is { } server ? GetFoldersAsync(server, cancellation) : Task.Run(() =>
        {
            OpenedArchive.Layout.EnsureAvailable();
            return ArchiveMove.GetTargets(OpenedArchive, account.Identity, planned);
        }, cancellation);
    }

    /// <summary>Creates missing planned folders on the server, or in the archive when <paramref name="account"/> has none.</summary>
    public Task<FolderCreation> CreateFoldersAsync(MoveAccount account, IReadOnlyList<PlannedFolder> planned, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(account);
        return Task.Run(async () => account.Account is { } server
            ? await move.CreateFoldersAsync(server, credentials.Read(server.Id) ?? throw new MailException("Für das Konto ist kein Passwort gespeichert."), planned, cancellation)
            : archiveMove.CreateFolders(OpenedArchive, new ArchivedAccount(account.Identity, account.ArchiveName ?? account.Name), planned, cancellation), cancellation);
    }

    /// <summary>Shows the folders again after the structure window or the rules; <paramref name="changed"/> are the accounts that are different on the server.</summary>
    public async Task RefreshAfterChangesAsync(IReadOnlyList<MailAccount> changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        if (changed.Count > 0)
        {
            ForgetServer(changed);
            ReadMailboxes(changed);
        }

        if (changed.Count > 0 || !Browser.IsServer)
        {
            await ReloadAsync();
        }
    }

    #region Rules

    /// <summary>The mailboxes that a rule can name; those that are only in the archive say so.</summary>
    public IReadOnlyList<MoveAccount> RuleTargets =>
        [.. ArchiveAccounts.Select(a => (Archived: a, Account: _accounts.FirstOrDefault(s => s.Identity == a.Identity))).Select(a => new MoveAccount(a.Account is null ? $"{a.Archived.Name} (nur Archiv)" : a.Archived.Name, a.Archived.Identity, a.Account))];

    /// <summary>Folder names to choose from in a rule: the planned ones, those of the archive and those that rules already name.</summary>
    public IReadOnlyList<string> GetRuleFolders(IEnumerable<Rule> rules, IReadOnlyList<PlannedFolder> structure)
    {
        IEnumerable<string> archived = Archive?.Index.GetFolders().Select(f => string.Join(FolderStructure.Separator, f.Path)) ?? [];
        IEnumerable<string> used = rules.SelectMany(r => RuleGraph.AllSteps(r).OfType<RuleAction>().Select(a => a.Folder).OfType<string>());
        return [.. structure.Select(f => f.Folder), .. archived.Concat(used).Distinct(StringComparer.CurrentCultureIgnoreCase).Where(f => !structure.Any(s => FolderStructure.IsSame(s.Folder, f))).Order(StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>The dry run for a mailbox, or for all when <paramref name="identity"/> is null. It changes nothing.</summary>
    public Task<RulePlan> PlanRulesAsync(IEnumerable<Rule> rules, RulePlace place, string? identity, IReadOnlyList<PlannedFolder> structure, IProgress<ArchiveProgress> progress, CancellationToken cancellation)
    {
        // The window can change the rules while the dry run works.
        List<Rule> copy = RuleStore.Copy(rules);
        RuleAccounts context = RuleContext(structure);
        MailArchive? archive = Archive;
        ArchivedAccount[] archived = [.. ArchiveAccounts.Where(a => identity is null || a.Identity == identity)];
        return Task.Run(() => place == RulePlace.Server
            ? rulePlanner.PlanServerAsync(archive, copy, [.. context.All.Where(a => identity is null || a.Identity == identity)], context, progress, cancellation)
            : Task.FromResult(rulePlanner.PlanArchive(archive ?? throw new ArchiveException("Es ist kein Archiv geöffnet."), copy, archived, context, progress, cancellation)), cancellation);
    }

    /// <summary>Carries out mails of a dry run and keeps the result for the account list.</summary>
    public async Task<RuleRunResult> RunRulesAsync(RulePlace place, IReadOnlyList<PlannedMail> mails, IReadOnlyList<PlannedFolder> structure, IProgress<string> progress, CancellationToken cancellation)
    {
        RuleAccounts context = RuleContext(structure);
        IReadOnlyList<ArchivedAccount> archived = ArchiveAccounts;
        MailArchive? archive = Archive;
        RuleRunResult result = await Task.Run(() => place == RulePlace.Server
            ? ruleRunner.RunServerAsync(archive, mails, context, progress, cancellation)
            : Task.FromResult(ruleRunner.RunArchive(archive ?? throw new ArchiveException("Es ist kein Archiv geöffnet."), mails, archived, progress, cancellation)), cancellation);
        foreach (RuleAccountResult account in place == RulePlace.Server ? result.Accounts : [])
        {
            if (account.Changed > 0 && _accounts.FirstOrDefault(a => a.Identity == account.Identity) is { } own)
            {
                SaveChange(own.Id, $"{Format.Saved(account.SavedBytes)}Regeln: {Describe(account)}", account.Problems.Count == 0);
            }
        }

        return result;
    }

    /// <summary>What a run has done in a mailbox, as a German text.</summary>
    public static string Describe(RuleAccountResult account)
    {
        ArgumentNullException.ThrowIfNull(account);
        string[] parts = [.. new[] { (account.Moved, "verschoben"), (account.Archived, "archiviert"), (account.Trashed, "in den Papierkorb gelegt"), (account.Copied, "kopiert"), (account.Flagged, "markiert oder als gelesen gekennzeichnet") }
            .Where(p => p.Item1 > 0).Select(p => $"{p.Item1:N0} {p.Item2}")];
        return parts.Length == 0 ? "nichts geändert" : string.Join(", ", parts);
    }

    private RuleAccounts RuleContext(IReadOnlyList<PlannedFolder> structure) =>
        new([.. _accounts], a => credentials.Read(a.Id) ?? throw new MailException($"Für das Konto „{a.Name}“ ist kein Passwort gespeichert.")) { Structure = structure };

    #endregion

    private MailArchive OpenedArchive => Archive ?? throw new ArchiveException("Es ist kein Archiv geöffnet.");

    /// <summary>The mailboxes of the archive and the configured accounts, which can become part of it.</summary>
    public IReadOnlyList<ArchivedAccount> ArchiveAccounts =>
        [.. _accounts.Select(a => new ArchivedAccount(a.Identity, a.Name)).Concat(_archivedAccounts).DistinctBy(a => a.Identity).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>Moves the selected mails in the archive to another folder or account.</summary>
    public async Task MoveInArchiveAsync(IReadOnlyList<ArchiveSelection> selection, ArchiveTarget target, bool keepFolders)
    {
        if (Archive is not { } archive)
        {
            return;
        }

        await RunAsync("Mails werden im Archiv verschoben", cancellation =>
        {
            MoveResult result = archiveMove.Move(archive, selection, target, keepFolders, MaintenanceProgress(), cancellation);
            return Task.FromResult<Action>(() => ShowMoved(result, " im Archiv", string.Empty));
        });
        await ReloadAsync();
    }

    private void ShowMoved(MoveResult result, string where, string detail) => ShowBanner(result.IsComplete ? StatusKind.Ok : StatusKind.Warning,
        $"{MovedText(result)}{where} verschoben" + (result.Cancelled ? " – abgebrochen" : string.Empty),
        string.Join(Environment.NewLine, new[] { detail, result.Kept > 0 ? $"{Format.Mails(result.Kept)} blieben am alten Platz." : string.Empty }.Concat(result.Problems).Where(l => l.Length > 0)));

    private static string MovedText(MoveResult result)
    {
        string folders = result.FoldersMoved switch { 0 => string.Empty, 1 => "1 Ordner", _ => $"{result.FoldersMoved:N0} Ordner" };
        return result.Moved == 0 && folders.Length > 0 ? folders : Format.Mails(result.Moved) + (folders.Length > 0 ? $" und {folders}" : string.Empty);
    }

    /// <summary>Permanently deletes the selected mails on the server.</summary>
    public async Task DeleteOnServerAsync(IReadOnlyList<MailSelection> selection, bool deleteFolders)
    {
        if (SelectedAccount?.Account is not { } account)
        {
            return;
        }

        await RunAsync("Mails werden endgültig gelöscht", async cancellation =>
        {
            string password = credentials.Read(account.Id) ?? throw new MailException("Für das Konto ist kein Passwort gespeichert.");
            var progress = new Progress<ArchiveProgress>(p => ShowProgress($"Ordner {p.FolderNumber} von {p.FolderCount}: {p.Folder} – {p.Done:N0} von {p.Total:N0} Mails", p.Done, p.Total));
            DeletionResult result = await deletion.DeletePermanentlyAsync(account, password, selection, deleteFolders, progress, cancellation);
            Post(() => SaveDeletion(account.Id, result.Deleted, result.Bytes, result.Problems.Count == 0));
            return () => ShowBanner(result.Problems.Count > 0 || result.Cancelled ? StatusKind.Warning : StatusKind.Ok,
                $"{Format.Mails(result.Deleted)} vom Server gelöscht" + (result.Bytes > 0 ? $", {Format.Size(result.Bytes)} eingespart" : string.Empty) + (result.FoldersDeleted > 0 ? $", {result.FoldersDeleted:N0} leere Ordner gelöscht" : string.Empty) + (result.Cancelled ? " – abgebrochen" : string.Empty),
                string.Join(Environment.NewLine, result.Problems));
        });
        ForgetServer([account]);
        await ReloadAsync();
        ReadMailboxes([account]);
    }

    /// <summary>Permanently deletes the selected mails from the archive.</summary>
    public async Task DeleteFromArchiveAsync(IReadOnlyList<long> messages)
    {
        if (Archive is not { } archive)
        {
            return;
        }

        await RunAsync("Mails werden aus dem Archiv gelöscht", cancellation =>
        {
            int deleted = maintenance.Delete(archive, messages, MaintenanceProgress(), cancellation);
            return Task.FromResult<Action>(() => ShowBanner(StatusKind.Ok, $"{Format.Mails(deleted)} aus dem Archiv gelöscht", string.Empty));
        });
        ForgetServer(_accounts);
        await ReloadAsync();
    }

    /// <summary>Shows the server again as it is now, after a clean-up or a move.</summary>
    public async Task RefreshServerAsync()
    {
        if (SelectedAccount?.Account is { } account)
        {
            Browser.Forget(account.Id);
            await ShowAccountAsync();
            ReadMailboxes([account]);
        }
    }

    private void ForgetServer(IEnumerable<MailAccount> accounts)
    {
        foreach (MailAccount account in accounts)
        {
            Browser.Forget(account.Id);
        }
    }

    public async Task VerifyAsync()
    {
        if (Archive is not { } archive)
        {
            return;
        }

        await RunAsync("Archiv wird geprüft", async cancellation =>
        {
            VerifyResult result = await maintenance.VerifyAsync(archive, MaintenanceProgress(), cancellation);
            return () =>
            {
                if (result.Missing.Count + result.Changed.Count == 0)
                {
                    ShowBanner(StatusKind.Ok, "Das Archiv ist in Ordnung", $"{Format.Mails(result.Intact)} geprüft, alle Dateien sind unverändert.");
                    return;
                }

                ShowBanner(StatusKind.Error, $"{result.Missing.Count} Dateien fehlen, {result.Changed.Count} Dateien sind verändert",
                    "Der nächste Lauf lädt sie neu, soweit sie noch auf dem Server liegen." + Environment.NewLine + FileList([.. result.Missing, .. result.Changed]));
            };
        });
        await ReloadAsync();
    }

    public void Cancel() => _operation?.Cancel();

    private void ShowRebuilt(RebuildResult result) => ShowBanner(result.Changed.Count == 0 ? StatusKind.Ok : StatusKind.Warning,
        $"Suchindex neu aufgebaut: {Format.Mails(result.Messages)}",
        result.Changed.Count == 0 ? "Das vorhandene Archiv wurde eingelesen." : $"{result.Changed.Count} Dateien sind gegenüber dem Original verändert:{Environment.NewLine}{FileList(result.Changed)}");

    private static string FileList(IReadOnlyList<string> files)
    {
        const int shown = 5;
        return string.Join(Environment.NewLine, files.Take(shown)) + (files.Count > shown ? $"{Environment.NewLine}… und {files.Count - shown} weitere" : string.Empty);
    }

    private void SetArchive(MailArchive? archive)
    {
        Archive = archive;
        Raise(nameof(HasArchive));
        Raise(nameof(CanArchive));
        Raise(nameof(CanCleanUp));
    }

    private Progress<MaintenanceProgress> MaintenanceProgress() =>
        new(p => ShowProgress(p.Total > 0 ? $"{p.Done:N0} von {p.Total:N0} Mails" : Format.Mails(p.Done), p.Done, p.Total));

    private void ShowProgress(string text, int done, int total)
    {
        // Progress reports are posted; one that arrives after the end must not overwrite the result.
        if (!IsBusy)
        {
            return;
        }

        BannerText = text;
        ProgressUnknown = total == 0;
        ProgressValue = total == 0 ? 0 : 100.0 * done / total;
    }

    /// <summary>
    /// Runs work on a worker thread and then the returned action on the UI thread. Expected failures end in the banner.
    /// </summary>
    private async Task RunAsync(string title, Func<CancellationToken, Task<Action>> work)
    {
        if (IsBusy)
        {
            return;
        }

        var finished = new TaskCompletionSource();
        Running = finished.Task;
        using var operation = new CancellationTokenSource();
        _operation = operation;
        ProgressUnknown = true;
        ShowBanner(StatusKind.Neutral, title, string.Empty);
        IsBusy = true;
        try
        {
            Action complete = await Task.Run(() => work(operation.Token));
            IsBusy = false;
            complete();
        }
        catch (OperationCanceledException)
        {
            IsBusy = false;
            ShowBanner(StatusKind.Neutral, "Abgebrochen", "Was bis dahin archiviert oder gelöscht wurde, bleibt so. Der nächste Lauf macht dort weiter.");
        }
        catch (Exception ex) when (ex is ArchiveException or MailException or IOException or UnauthorizedAccessException or SqliteException or Win32Exception)
        {
            logger.LogError(ex, "An operation failed.");
            IsBusy = false;
            ShowBanner(StatusKind.Error, "Der Vorgang ist fehlgeschlagen", ex.Message);
        }
        finally
        {
            IsBusy = false;
            _operation = null;
            finished.SetResult();
        }
    }

    private static void Post(Action action) => System.Windows.Application.Current.Dispatcher.Invoke(action);

    #endregion

    #region Thunderbird

    public bool IsThunderbirdOpen => thunderbird.IsInUse();

    /// <summary>The IMAP accounts of Thunderbird with the size of their local copy.</summary>
    public Task<IReadOnlyList<ThunderbirdItem>> GetThunderbirdAccountsAsync()
    {
        List<MailAccount> accounts = _accounts;
        return Task.Run<IReadOnlyList<ThunderbirdItem>>(() =>
            [.. thunderbird.GetAccounts().Select(t => new ThunderbirdItem(t, ThunderbirdCache.GetSize(t), accounts.FirstOrDefault(a => a.Identity == t.Identity)))]);
    }

    /// <summary>
    /// Closes Thunderbird when it is open, removes the subscriptions of missing folders on the server, moves the local
    /// copies aside and starts Thunderbird again.
    /// </summary>
    public Task CleanThunderbirdAsync(IReadOnlyList<ThunderbirdItem> items, bool removeSubscriptions, bool resetCache) => RunAsync("Thunderbird wird aufgeräumt", async cancellation =>
    {
        string? program = null;
        var lines = new List<string>();
        bool ok = true;
        try
        {
            if (thunderbird.IsInUse())
            {
                Post(() => ShowProgress("Thunderbird wird geschlossen. Bitte dort offene Fragen beantworten, zum Beispiel zu einem Entwurf.", 0, 0));
                program = await ThunderbirdProcess.CloseAsync(cancellation);
            }

            foreach (MailAccount account in items.Select(i => i.Match).OfType<MailAccount>().Where(_ => removeSubscriptions))
            {
                Post(() => ShowProgress($"{account.Name}: Gelöschte Ordner werden abgemeldet", 0, 0));
                try
                {
                    string password = credentials.Read(account.Id) ?? throw new MailException("Für das Konto ist kein Passwort gespeichert.");
                    int count = await deletion.RemoveStaleSubscriptionsAsync(account, password, cancellation);
                    lines.Add($"{account.Name}: " + (count switch { 0 => "keine gelöschten Ordner zum Abmelden gefunden", 1 => "1 gelöschter Ordner abgemeldet", _ => $"{count:N0} gelöschte Ordner abgemeldet" }) + ".");
                }
                catch (Exception ex) when (ex is MailException or Win32Exception)
                {
                    logger.LogError(ex, "Missing folders of account {Account} could not be unsubscribed.", account.Id);
                    ok = false;
                    lines.Add($"{account.Name}: Graue Ordner konnten nicht entfernt werden. {ex.Message}");
                }
            }

            cancellation.ThrowIfCancellationRequested();
            if (resetCache)
            {
                IReadOnlyList<string> backups = ThunderbirdCache.Reset([.. items.Select(i => i.Account)], DateTime.Now);
                logger.LogInformation("Moved the local copy of {Count} Thunderbird accounts aside.", items.Count);
                lines.Add("Thunderbird lädt die Mails jetzt neu vom Server. Das kann dauern.");
                lines.AddRange(backups.Select(b => $"Sicherung der bisherigen Kopie: {b}"));
            }
        }
        finally
        {
            if (program is not null && !ThunderbirdProcess.Start(program))
            {
                logger.LogWarning("Thunderbird could not be started again.");
                lines.Add("Thunderbird konnte nicht wieder gestartet werden. Bitte selbst starten.");
            }
        }

        return () => ShowBanner(ok ? StatusKind.Ok : StatusKind.Warning, ok ? "Thunderbird ist aufgeräumt" : "Thunderbird ist nur teilweise aufgeräumt", string.Join(Environment.NewLine, lines));
    });

    #endregion

    #region Accounts

    /// <summary>Adds or replaces an account; the password is only changed when one is given.</summary>
    public bool SaveAccount(MailAccount account, string? password)
    {
        // The dialog may have been open while the mailbox was read; the size of another mailbox does not apply.
        MailAccount? current = _accounts.FirstOrDefault(a => a.Id == account.Id);
        account = account with { Mailbox = current?.Identity == account.Identity ? current.Mailbox : null };
        List<MailAccount> changed = [.. _accounts.Where(a => a.Id != account.Id), account];
        try
        {
            if (!string.IsNullOrEmpty(password))
            {
                credentials.Write(account.Id, account.UserName, password);
            }

            StoreAccounts(changed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            logger.LogError(ex, "An account could not be saved.");
            ShowBanner(StatusKind.Error, "Das Konto konnte nicht gespeichert werden", ex.Message);
            return false;
        }

        // Server, password or folders may be different now.
        Browser.Forget(account.Id);
        bool same = SelectedAccount?.Identity == account.Identity;
        RefreshAccounts(account.Identity);
        if (same)
        {
            _ = ShowAccountAsync();
        }

        ReadMailboxes([account]);
        return true;
    }

    /// <summary>Removes an account and its password; the archived mails stay.</summary>
    public void RemoveAccount(MailAccount account)
    {
        try
        {
            StoreAccounts([.. _accounts.Where(a => a.Id != account.Id)]);
            credentials.Delete(account.Id);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception)
        {
            logger.LogError(ex, "An account could not be removed completely.");
            ShowBanner(StatusKind.Error, "Das Konto konnte nicht vollständig entfernt werden", ex.Message);
        }

        RefreshAccounts();
    }

    public string? ReadPassword(MailAccount account)
    {
        try
        {
            return credentials.Read(account.Id);
        }
        catch (Win32Exception ex)
        {
            logger.LogError(ex, "A password could not be read.");
            return null;
        }
    }

    /// <summary>
    /// Keeps the result of a deletion or clean-up on the server for the account list. An account that was never archived
    /// stays marked as such by its icon.
    /// </summary>
    public void SaveDeletion(Guid id, int deleted, long bytes, bool ok)
    {
        if (deleted > 0)
        {
            SaveChange(id, $"{Format.Saved(bytes)}{Format.Mails(deleted)} vom Server gelöscht", ok);
        }
    }

    private void SaveChange(Guid id, string text, bool ok)
    {
        bool? before = _accounts.FirstOrDefault(a => a.Id == id)?.LastRunOk;
        SaveRun(id, !ok ? false : before is null ? null : true, text + (ok ? string.Empty : ", unvollständig"));
    }

    private void SaveRun(Guid id, bool? ok, string text)
    {
        if (_accounts.FirstOrDefault(a => a.Id == id) is not { } account)
        {
            return;
        }

        try
        {
            StoreAccounts([.. _accounts.Where(a => a.Id != id), account with { LastRun = DateTimeOffset.Now, LastRunOk = ok, LastRunText = text }]);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "The result of a run could not be saved.");
        }

        RefreshAccounts();
    }

    private void StoreAccounts(List<MailAccount> accounts)
    {
        accounts.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        accountStore.Save(accounts);
        _accounts = accounts;
    }

    /// <summary>Fills the account list again and keeps the selection, or selects <paramref name="select"/>.</summary>
    private void RefreshAccounts(string? select = null)
    {
        string? previous = SelectedAccount?.Identity;
        string? wanted = select ?? previous;
        string filter = AccountFilter.Trim();
        HashSet<string> configured = [.. _accounts.Select(a => a.Identity)];
        IEnumerable<AccountItem> items = _accounts.Select(AccountItem.For)
            .Concat(_archivedAccounts.Where(a => !configured.Contains(a.Identity)).Select(AccountItem.For))
            .Where(a => filter.Length == 0 || a.Matches(filter) || a.Identity == select);

        // The list is also filled as a part of ReloadAsync, which shows the account itself.
        bool outer = _refreshing;
        _refreshing = true;
        AccountItems.Clear();
        AccountItems.Add(AccountItem.All(_accounts.Count));
        foreach (AccountItem item in items)
        {
            AccountItems.Add(item);
        }

        UpdateMailboxTexts();
        SelectedAccount = AccountItems.FirstOrDefault(a => a.Identity == wanted) ?? AccountItems[0];
        _refreshing = outer;
        if (!outer && SelectedAccount.Identity != previous)
        {
            _ = ShowAccountAsync();
        }
    }

    #endregion

    #region Size of the mailboxes

    /// <summary>
    /// Reads the size of mailboxes for the account list, one after the other in the background. The account that the
    /// browser shows from the server is left out, because the browser reads it anyway.
    /// </summary>
    public void ReadMailboxes(IEnumerable<MailAccount> accounts)
    {
        Guid? shown = Browser.IsServer ? SelectedAccount?.Account?.Id : null;
        _toRead.AddRange(accounts.Select(a => a.Id).Where(id => id != shown && !_toRead.Contains(id)));
        UpdateMailboxTexts();
        if (!_readsMailboxes)
        {
            _ = ReadMailboxesAsync();
        }
    }

    public void StopReadingMailboxes() => _reading.Cancel();

    private async Task ReadMailboxesAsync()
    {
        _readsMailboxes = true;
        try
        {
            while (_toRead.Count > 0)
            {
                Guid id = _toRead[0];
                _toRead.RemoveAt(0);
                _readingNow = id;
                UpdateMailboxTexts();
                if (_accounts.FirstOrDefault(a => a.Id == id) is not { } account)
                {
                    continue;
                }

                try
                {
                    MailboxTotals totals = await Task.Run(async () =>
                    {
                        string password = credentials.Read(account.Id) ?? throw new MailException("Für das Konto ist kein Passwort gespeichert.");
                        await using var session = new MailboxSession(connector, account, password);
                        return await session.GetTotalsAsync(_reading.Token);
                    }, _reading.Token);

                    // The account may have been changed to another mailbox in the meantime.
                    if (_accounts.Any(a => a.Id == id && a.Identity == account.Identity))
                    {
                        SaveMailbox(id, totals);
                    }
                }
                catch (Exception ex) when (ex is MailException or Win32Exception)
                {
                    logger.LogWarning(ex, "The size of the mailbox of account {Account} could not be read.", id);
                    _unreadable[id] = ex.Message;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The window was closed.
        }
        finally
        {
            _readsMailboxes = false;
            _readingNow = null;
            UpdateMailboxTexts();
        }
    }

    private void SaveMailbox(Guid id, MailboxTotals totals)
    {
        _unreadable.Remove(id);
        _toRead.Remove(id);
        if (_accounts.FirstOrDefault(a => a.Id == id) is { } account)
        {
            try
            {
                StoreAccounts([.. _accounts.Where(a => a.Id != id), account with { Mailbox = totals }]);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogError(ex, "The size of a mailbox could not be saved.");
            }
        }

        UpdateMailboxTexts();
    }

    /// <summary>Changes the rows in place, so that the list keeps its scroll position while mailboxes are read.</summary>
    private void UpdateMailboxTexts()
    {
        foreach (AccountItem item in AccountItems)
        {
            if (item.IsAll)
            {
                MailboxTotals[] known = [.. _accounts.Select(a => a.Mailbox).OfType<MailboxTotals>()];
                item.ShowMailbox(known.Length == 0 ? null : new MailboxTotals(known.Sum(k => k.Folders), known.Sum(k => k.Messages), known.Sum(k => k.Bytes), known.Min(k => k.ReadAt)),
                    string.Empty, $"{known.Length:N0} von {_accounts.Count:N0} Konten gelesen", null);
            }
            else if (_accounts.FirstOrDefault(a => a.Id == item.Account?.Id) is { } account)
            {
                string? problem = _unreadable.GetValueOrDefault(account.Id);
                item.ShowMailbox(account.Mailbox,
                    _readingNow == account.Id || _toRead.Contains(account.Id) ? "Postfach wird gelesen …" : problem is null ? "Postfach noch nicht gelesen" : "Postfach nicht lesbar",
                    $"Stand {account.Mailbox?.ReadAt.ToLocalTime():dd.MM.yyyy HH:mm}", problem);
            }
        }
    }

    #endregion

    /// <summary>Shows the current content of the archive after an operation.</summary>
    private async Task ReloadAsync()
    {
        if (Archive is { } archive)
        {
            try
            {
                (ArchiveTotals totals, List<ArchivedAccount> accounts) = await Task.Run(() => (archive.Index.GetTotals(), archive.Layout.GetAccounts().Select(a => a.Account).ToList()));
                _archivedAccounts = accounts;
                StatusLine = $"Archiv: {archive.Layout.Root} – {Format.Mails(totals.Messages)}, {Format.Size(totals.Bytes)}";
            }
            catch (Exception ex) when (ex is ArchiveException or IOException or UnauthorizedAccessException or SqliteException)
            {
                logger.LogError(ex, "The archive could not be read.");
                StatusLine = ex.Message;
            }
        }
        else
        {
            StatusLine = string.Empty;
            _archivedAccounts = [];
        }

        _refreshing = true;
        RefreshAccounts();
        _refreshing = false;
        await ShowAccountAsync();
    }

    private Task ShowAccountAsync()
    {
        var names = new Dictionary<string, string>();
        foreach (ArchivedAccount archived in _archivedAccounts)
        {
            names[archived.Identity] = archived.Name;
        }

        foreach (MailAccount account in _accounts)
        {
            names[account.Identity] = account.Name;
        }

        return Browser.ShowAsync(SelectedAccount, Archive, names);
    }
}
