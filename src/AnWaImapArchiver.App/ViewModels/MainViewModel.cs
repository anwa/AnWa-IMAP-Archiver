using System.Collections.ObjectModel;
using System.ComponentModel;

using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;
using AnWaImapArchiver.Core.Services;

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
    ArchiveRunner runner, ArchiveMaintenance maintenance, ILogger<MainViewModel> logger) : Observable
{
    private List<MailAccount> _accounts = [];
    private List<ArchivedAccount> _archivedAccounts = [];
    private CancellationTokenSource? _operation;
    private int _searchNumber;
    private bool _refreshing;

    /// <summary>The opened archive, or null while there is none.</summary>
    public MailArchive? Archive { get; private set; }

    public IReadOnlyList<MailAccount> Accounts => _accounts;

    public ObservableCollection<AccountItem> AccountItems { get; } = [];

    public ObservableCollection<FolderOption> Folders { get; } = [];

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
                    RefreshFolders();
                    _ = SearchAsync();
                }
            }
        }
    }

    public FolderOption? SelectedFolder
    {
        get;
        set
        {
            if (Set(ref field, value) && !_refreshing)
            {
                _ = SearchAsync();
            }
        }
    }

    public string SearchText
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                _ = SearchAsync(delay: true);
            }
        }
    } = string.Empty;

    public bool OnlyWithAttachments
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                _ = SearchAsync();
            }
        }
    }

    public IReadOnlyList<MessageItem> Messages
    {
        get;
        private set => Set(ref field, value);
    } = [];

    public string ResultText
    {
        get;
        private set => Set(ref field, value);
    } = string.Empty;

    public MessageItem? SelectedMessage
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                _ = LoadContentAsync(value);
            }
        }
    }

    public MessageContent? Content
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(HasContent));
                Raise(nameof(ContentHint));
            }
        }
    }

    public bool HasContent => Content is not null;

    public string ContentHint
    {
        get => Content is not null ? string.Empty : field;
        private set => Set(ref field, value);
    } = "Eine Mail auswählen, um sie anzuzeigen.";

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
            await SearchAsync();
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

    /// <summary>Archives the selected account or all accounts, one after the other.</summary>
    public async Task ArchiveAsync()
    {
        if (Archive is not { } archive || !CanArchive)
        {
            return;
        }

        MailAccount[] accounts = SelectedAccount?.Account is { } single ? [single] : [.. _accounts];
        await RunAsync("Mails werden archiviert", async cancellation =>
        {
            int added = 0, failed = 0;
            long bytes = 0;
            var problems = new List<string>();
            for (int i = 0; i < accounts.Length; i++)
            {
                MailAccount account = accounts[i];
                string prefix = accounts.Length == 1 ? account.Name : $"{account.Name} ({i + 1} von {accounts.Length})";
                var progress = new Progress<ArchiveProgress>(p => ShowProgress(
                    $"{prefix} – Ordner {p.FolderNumber} von {p.FolderCount}: {p.Folder}" + (p.Total > 0 ? $" – {p.Done:N0} von {p.Total:N0} neuen Mails" : string.Empty), p.Done, p.Total));
                string text;
                bool ok = false;
                try
                {
                    // One account that fails never stops the others.
                    string password = credentials.Read(account.Id) ?? throw new MailException("Für das Konto ist kein Passwort gespeichert.");
                    ArchiveRunResult result = await runner.RunAsync(archive, account, password, progress, cancellation);
                    added += result.Added;
                    bytes += result.Bytes;
                    ok = result.IsComplete;
                    text = result.Added == 0 && ok ? "keine neuen Mails" : $"{Format.Mails(result.Added)} neu" + (ok ? string.Empty : ", unvollständig");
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
                problems.Count == 0 ? "Alle ausgewählten Mails des Servers sind im Archiv." : string.Join(Environment.NewLine, problems));
        });
        await ReloadAsync();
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
            ShowBanner(StatusKind.Neutral, "Abgebrochen", "Bereits archivierte Mails bleiben erhalten; der nächste Lauf macht dort weiter.");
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

    #region Accounts

    /// <summary>Adds or replaces an account; the password is only changed when one is given.</summary>
    public bool SaveAccount(MailAccount account, string? password)
    {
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

        RefreshAccounts(account.Identity);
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

    private void SaveRun(Guid id, bool ok, string text)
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

        _refreshing = true;
        AccountItems.Clear();
        AccountItems.Add(AccountItem.All(_accounts.Count));
        foreach (AccountItem item in items)
        {
            AccountItems.Add(item);
        }

        SelectedAccount = AccountItems.FirstOrDefault(a => a.Identity == wanted) ?? AccountItems[0];
        _refreshing = false;
        if (SelectedAccount.Identity != previous)
        {
            RefreshFolders();
            _ = SearchAsync();
        }
    }

    #endregion

    #region Search

    /// <summary>Shows the current content of the archive after an operation.</summary>
    private async Task ReloadAsync()
    {
        if (Archive is { } archive)
        {
            try
            {
                (ArchiveTotals totals, List<ArchivedAccount> accounts) = await Task.Run(() => (archive.Index.GetTotals(), archive.Layout.GetAccounts().Select(a => a.Account).ToList()));
                _archivedAccounts = accounts;
                StatusLine = $"{archive.Layout.Root} – {Format.Mails(totals.Messages)}, {Format.Size(totals.Bytes)}";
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

        RefreshAccounts();
        RefreshFolders();
        await SearchAsync();
    }

    private void RefreshFolders()
    {
        long? previous = SelectedFolder?.Id;
        _refreshing = true;
        Folders.Clear();
        Folders.Add(new FolderOption(null, "Alle Ordner"));
        if (Archive is { } archive && SelectedAccount?.Identity is { } identity)
        {
            foreach (IndexedFolder folder in archive.Index.GetFolders().Where(f => f.AccountIdentity == identity))
            {
                Folders.Add(new FolderOption(folder.Id, folder.FullName));
            }
        }

        SelectedFolder = Folders.FirstOrDefault(f => f.Id == previous) ?? Folders[0];
        _refreshing = false;
    }

    private async Task SearchAsync(bool delay = false)
    {
        int number = ++_searchNumber;
        if (delay)
        {
            await Task.Delay(250);
        }

        // Only the latest search counts while the user types.
        if (number != _searchNumber)
        {
            return;
        }

        if (Archive is not { } archive)
        {
            Messages = [];
            ResultText = string.Empty;
            return;
        }

        var request = new SearchRequest(SearchText, SelectedAccount?.Identity, SelectedFolder?.Id, OnlyWithAttachments);
        try
        {
            SearchResult result = await Task.Run(() => archive.Index.Search(request));
            if (number != _searchNumber)
            {
                return;
            }

            long? selected = SelectedMessage?.Message.Id;
            Messages = [.. result.Messages.Select(m => new MessageItem(m))];
            SelectedMessage = Messages.FirstOrDefault(m => m.Message.Id == selected);
            ResultText = result.TotalCount > result.Messages.Count ? $"{Format.Mails(result.TotalCount)}, die neuesten {result.Messages.Count} werden angezeigt" : Format.Mails(result.TotalCount);
        }
        catch (SqliteException ex)
        {
            logger.LogError(ex, "The search failed.");
            ResultText = "Die Suche ist fehlgeschlagen.";
        }
    }

    private async Task LoadContentAsync(MessageItem? item)
    {
        Content = null;
        ContentHint = "Eine Mail auswählen, um sie anzuzeigen.";
        if (item is null || Archive is not { } archive)
        {
            return;
        }

        try
        {
            MessageContent content = await Task.Run(() => MessageContent.Read(archive.Layout.FullPath(item.Message.Path)));
            if (ReferenceEquals(item, SelectedMessage))
            {
                Content = content;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogError(ex, "A message file could not be read.");
            if (ReferenceEquals(item, SelectedMessage))
            {
                ContentHint = "Die Datei dieser Mail kann nicht gelesen werden. Ist der Archivordner erreichbar?";
            }
        }
    }

    #endregion
}
