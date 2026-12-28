using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Data;

using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;
using AnWaImapArchiver.Core.Rules;
using AnWaImapArchiver.Core.Services;

using MaterialDesignThemes.Wpf;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace AnWaImapArchiver.ViewModels;

/// <summary>Folder of the open mailbox or archive; the first row stands for all folders.</summary>
public sealed class FolderItem : Observable
{
    private readonly Action _changed;
    private readonly int _depth;

    public FolderItem(string name, int depth, PackIconKind icon, FolderContents contents, bool canCheck, Action changed)
    {
        Name = name;
        _depth = depth;
        Icon = icon;
        Contents = contents;
        CanCheck = canCheck;
        _changed = changed;
    }

    public string Name { get; }

    /// <summary>Last part of the path, shown in the tree.</summary>
    public string? TreeName { get; init; }

    /// <summary>Names from the root to the folder, in the archive with the mailbox first; empty for all folders.</summary>
    public IReadOnlyList<string> Path { get; init; } = [];

    /// <summary>True in a list that is not sorted as a tree; it shows full names.</summary>
    public bool IsFlat { get; set; }

    public string Label => IsFlat ? Name : TreeName ?? Name;

    public System.Windows.Thickness Indent => new(IsFlat ? 0 : _depth * 16, 0, 0, 0);

    public PackIconKind Icon { get; }

    public FolderContents Contents { get; }

    public bool CanCheck { get; }

    /// <summary>The folders this row stands for; the row itself for a single folder.</summary>
    public IReadOnlyList<FolderItem> Parts { get; init; } = [];

    public bool IsAll => Parts.Count > 0;

    public ServerFolder? Server { get; init; }

    /// <summary>Server messages that are archived.</summary>
    public IReadOnlySet<uint> Archived { get; init; } = new HashSet<uint>();

    /// <summary>The folder in the archive, or null for one on the server.</summary>
    public IndexedFolder? Indexed { get; init; }

    public long? ArchiveId => Indexed?.Id;

    /// <summary>Loaded mails of a server folder.</summary>
    public IReadOnlyList<MailRow>? Rows { get; set; }

    public int Count => IsAll ? Parts.Sum(p => p.Count) : Contents.Count;

    public long Size => IsAll ? Parts.Sum(p => p.Size) : Contents.Size;

    public string CountText => Count.ToString("N0", System.Globalization.CultureInfo.CurrentCulture);

    public string SizeText => Format.Size(Size);

    public string Hint => $"{Name}: {Format.Mails(Count)}, {SizeText} einschließlich Anhängen"
        + (Server is not null ? $", davon {Archived.Count:N0} im Archiv" : string.Empty);

    /// <summary>Null when only a part is selected. A click always selects everything or nothing.</summary>
    public bool? IsChecked
    {
        get
        {
            if (!IsAll)
            {
                return Contents.State;
            }

            FolderItem[] parts = [.. Parts.Where(p => p.CanCheck)];
            return parts.Length > 0 && parts.All(p => p.IsChecked == true) ? true : parts.All(p => p.IsChecked == false) ? false : null;
        }
        set
        {
            foreach (FolderItem part in IsAll ? Parts.Where(p => p.CanCheck) : [this])
            {
                part.Contents.SelectAll(value == true);
            }

            _changed();
        }
    }

    public void Refresh() => Raise(nameof(IsChecked));
}

/// <summary>Row of the mail list, from the server or the archive.</summary>
public sealed class MailRow(FolderItem folder, long key, string subject, string sender, string recipients, DateTimeOffset? date, long size,
    bool hasAttachments, bool isUnread, bool isFlagged, bool isArchived, Action changed) : Observable
{
    public FolderItem Folder { get; } = folder;

    /// <summary>UID on the server, or the number in the index.</summary>
    public long Key { get; } = key;

    public string Subject { get; } = subject.Length == 0 ? "(ohne Betreff)" : subject;

    public string Sender { get; } = Format.Names(sender);

    public string Recipients { get; } = Format.Names(recipients);

    /// <summary>Names and addresses for the filter.</summary>
    public string SearchText { get; } = $"{subject}\n{sender}\n{recipients}";

    public DateTime? Date { get; } = date?.LocalDateTime;

    public long Size { get; } = size;

    public string SizeText => Format.Size(Size);

    public bool HasAttachments { get; } = hasAttachments;

    public bool IsUnread { get; } = isUnread;

    public bool IsFlagged { get; } = isFlagged;

    public bool IsArchived { get; } = isArchived;

    public string FolderName => Folder.Name;

    public string? ArchivePath => Source.ArchivePath;

    /// <summary>What an advanced filter tests.</summary>
    public required FilterMail Source { get; init; }

    public bool IsChecked
    {
        get => Folder.Contents.Contains(Key);
        set
        {
            Folder.Contents.Select(Key, value);
            changed();
        }
    }

    public void Refresh() => Raise(nameof(IsChecked));
}

/// <summary>Collection that is replaced as a whole, so that a long list raises one event only.</summary>
public sealed class RowCollection : ObservableCollection<MailRow>
{
    public void Replace(IEnumerable<MailRow> rows)
    {
        Items.Clear();
        foreach (MailRow row in rows)
        {
            Items.Add(row);
        }

        OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
        OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
        OnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }
}

/// <summary>
/// Entry of the advanced filters: a filter, a rule that stands for one, or none when <c>Filter</c> and <c>Id</c> are null. An
/// incomplete one has no <c>Filter</c> and cannot be chosen.
/// </summary>
public sealed class FilterChoice(string? id, string name, Rule? filter)
{
    public string? Id { get; } = id;

    public string Name { get; } = name;

    public Rule? Filter { get; } = filter;

    public bool CanChoose => Id is null || Filter is not null;

    public override string ToString() => Name;
}

/// <summary>Entry of the size filter.</summary>
public sealed record SizeOption(string Name, long Minimum);

/// <summary>
/// Shows the folders and mails of the selected account, on the server or in the archive: loading, search, filters,
/// selection and the opened mail.
/// </summary>
public sealed class BrowserViewModel : Observable
{
    /// <summary>More rows make sorting slow; the search narrows larger archives down.</summary>
    private const int MaxArchiveRows = 50_000;

    private readonly IMailConnector _connector;
    private readonly ICredentialStore _credentials;
    private readonly ILogger<BrowserViewModel> _logger;
    private readonly Dictionary<Guid, List<FolderItem>> _serverFolders = [];
    private List<FolderItem> _allFolders = [];
    private AccountItem? _account;
    private MailArchive? _archive;
    private IReadOnlyDictionary<string, string> _accountNames = new Dictionary<string, string>();
    private MailboxSession? _session;
    private Guid? _sessionAccount;
    private CancellationTokenSource _loading = new();
    private CancellationTokenSource _reading = new();
    private int _loadNumber;
    private HashSet<(FolderItem Folder, long Uid)>? _serverMatches;
    private bool _updating;

    private readonly StructureStore _structure;

    public BrowserViewModel(IMailConnector connector, ICredentialStore credentials, StructureStore structure, ILogger<BrowserViewModel> logger)
    {
        _structure = structure;
        _connector = connector;
        _credentials = credentials;
        _logger = logger;
        View = (ListCollectionView)CollectionViewSource.GetDefaultView(Rows);
        View.SortDescriptions.Add(new SortDescription(nameof(MailRow.Date), ListSortDirection.Descending));
        View.Filter = row => Matches((MailRow)row);
    }

    /// <summary>All folders of an account were read from the server.</summary>
    public event Action<Guid, MailboxTotals>? MailboxRead;

    /// <summary>The folders that the filter shows, below a row for all of them.</summary>
    public ObservableCollection<FolderItem> Folders { get; } = [];

    public RowCollection Rows { get; } = [];

    public ListCollectionView View { get; }

    #region Source and folders

    /// <summary>True for the mailbox on the server, false for the archive.</summary>
    public bool ShowServer
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                RaiseSource();
                _ = LoadAsync();
            }
        }
    } = true;

    public bool ShowArchive
    {
        get => !IsServer;
        set => ShowServer = !value;
    }

    /// <summary>The mailbox can only be shown for a configured account.</summary>
    public bool CanShowServer => _account?.Account is not null;

    public bool IsServer => ShowServer && CanShowServer;

    public bool SortFoldersBySize
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                ShowFolders(_allFolders, SelectedFolder);
            }
        }
    }

    /// <summary>Words that the shown folders have in their full name. Selected mails in hidden folders stay selected.</summary>
    public string FolderFilter
    {
        get;
        set
        {
            // Folders that are still loading are filtered when they are there.
            if (Set(ref field, value) && _allFolders.Count > 0)
            {
                FolderItem? previous = SelectedFolder;
                ShowFolders(_allFolders, previous);
                if (SelectedFolder != previous)
                {
                    _serverMatches = null;
                    _ = LoadRowsAsync(delay: true);
                }
            }
        }
    } = string.Empty;

    private bool IsFiltered => !string.IsNullOrWhiteSpace(FolderFilter);

    /// <summary>True when the filter hides every folder.</summary>
    public bool HasNoMatch
    {
        get;
        private set => Set(ref field, value);
    }

    public FolderItem? SelectedFolder
    {
        get;
        set
        {
            if (Set(ref field, value) && !_updating)
            {
                _serverMatches = null;
                _ = LoadRowsAsync();
            }
        }
    }

    /// <summary>Shows another account, or the same one again after an operation.</summary>
    public async Task ShowAsync(AccountItem? account, MailArchive? archive, IReadOnlyDictionary<string, string> accountNames)
    {
        _account = account;
        if (_archive != archive && _filter is not null)
        {
            // Results are remembered by the file, which is another one in another archive.
            _filter = new MailFilter(_chosen.Filter!, _logger);
        }

        _archive = archive;
        _accountNames = accountNames;
        RaiseSource();
        await LoadAsync();
    }

    /// <summary>Forgets what was loaded from the server, for one account or all.</summary>
    public void Forget(Guid? account = null)
    {
        if (account is { } id)
        {
            _serverFolders.Remove(id);
        }
        else
        {
            _serverFolders.Clear();
        }
    }

    /// <summary>Loads the shown account again from the server.</summary>
    public async Task ReloadAsync()
    {
        if (_account?.Account is { } account)
        {
            Forget(account.Id);
        }

        await LoadAsync();
    }

    public async Task CloseAsync()
    {
        await _loading.CancelAsync();
        await _reading.CancelAsync();
        if (_session is { } session)
        {
            _session = null;
            await session.DisposeAsync();
        }
    }

    private void RaiseSource()
    {
        Raise(nameof(ShowServer));
        Raise(nameof(ShowArchive));
        Raise(nameof(CanShowServer));
        Raise(nameof(IsServer));
    }

    private async Task LoadAsync()
    {
        CancellationToken cancellation = Restart(ref _loading);
        int number = ++_loadNumber;
        string? previous = SelectedFolder?.Name;
        _serverMatches = null;
        ShowFolders([], null);
        Rows.Replace([]);
        Selected = null;
        LoadError = null;
        try
        {
            List<FolderItem> folders;
            if (!IsServer)
            {
                IsLoading = true;
                LoadText = "Archiv wird gelesen …";
                folders = _archive is { } archive ? await Task.Run(() => ReadArchiveFolders(archive, _account?.Identity), cancellation) : [];
            }
            else if (!_serverFolders.TryGetValue(_account!.Account!.Id, out folders!))
            {
                IsLoading = true;
                folders = await ReadServerFoldersAsync(_account.Account, cancellation);
                _serverFolders[_account.Account.Id] = folders;
                MailboxRead?.Invoke(_account.Account.Id, new MailboxTotals(folders.Count, folders.Sum(f => (long)f.Count), folders.Sum(f => f.Size), DateTimeOffset.Now));
            }

            if (number != _loadNumber)
            {
                return;
            }

            // On the server the inbox opens first, because loading all mails can take a while.
            FolderItem? select = folders.FirstOrDefault(f => f.Name == previous) ?? (IsServer ? folders.FirstOrDefault(f => f.CanCheck) : null);
            ShowFolders(folders, select);
            await LoadRowsAsync();
        }
        catch (OperationCanceledException)
        {
            // Another account was selected, or the user stopped loading.
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            _logger.LogError(ex, "The folders could not be loaded.");
            if (number == _loadNumber)
            {
                LoadError = ex.Message;
            }
        }
        finally
        {
            if (number == _loadNumber)
            {
                IsLoading = false;
            }
        }
    }

    private void ShowFolders(List<FolderItem> folders, FolderItem? select)
    {
        _updating = true;
        _allFolders = folders;
        FolderItem[] shown = [.. folders.Where(f => FolderTree.Matches(f.Name, FolderFilter))];
        Folders.Clear();
        if (shown.Length > 0)
        {
            Folders.Add(new FolderItem(IsFiltered ? "Gefilterte Ordner" : "Alle Ordner", 0, PackIconKind.EmailMultipleOutline, new FolderContents(new Dictionary<long, long>()), true, SelectionChanged) { Parts = shown });
            foreach (FolderItem folder in SortFoldersBySize ? shown.OrderByDescending(f => f.Size) : shown.AsEnumerable())
            {
                folder.IsFlat = SortFoldersBySize || IsFiltered;
                Folders.Add(folder);
            }
        }

        // On the server one folder opens instead of a hidden one, because loading all mails can take a while.
        SelectedFolder = select is { IsAll: false } && Folders.Contains(select) ? select
            : (IsServer && select is not { IsAll: true } ? shown.FirstOrDefault(f => f.CanCheck) : null) ?? Folders.FirstOrDefault();
        HasNoMatch = folders.Count > 0 && shown.Length == 0;
        _updating = false;
        UpdateSelection();
    }

    private List<FolderItem> ReadArchiveFolders(MailArchive archive, string? identity)
    {
        IReadOnlyDictionary<long, Dictionary<long, long>> sizes = archive.Index.GetSizesByFolder(identity);

        // Empty folders are remains of moved or deleted mails; only those of the planned structure are shown.
        IReadOnlyList<IndexedFolder> empty = identity is null ? [] : ArchiveMove.GetEmptyPlanned(archive, identity, _structure.LoadOrEmpty());
        return [.. archive.Index.GetFolders().Where(f => identity is null || f.AccountIdentity == identity).Where(f => sizes.ContainsKey(f.Id)).Concat(empty)
            .OrderBy(f => identity is null ? f.AccountIdentity : string.Empty).ThenByDescending(f => f.FullName == "INBOX").ThenBy(f => f.FullName, StringComparer.CurrentCultureIgnoreCase)
            .Select(f => new FolderItem(identity is null ? $"{_accountNames.GetValueOrDefault(f.AccountIdentity, f.AccountIdentity)} › {f.FullName}" : f.FullName,
                0, f.FullName == "INBOX" ? PackIconKind.InboxOutline : PackIconKind.FolderOutline, new FolderContents(sizes.GetValueOrDefault(f.Id) ?? []), sizes.ContainsKey(f.Id), SelectionChanged) { Indexed = f, Path = [f.AccountIdentity, .. f.Path] })];
    }

    private async Task<List<FolderItem>> ReadServerFoldersAsync(MailAccount account, CancellationToken cancellation)
    {
        LoadText = "Verbindung zum Server …";
        ProgressUnknown = true;
        if (_sessionAccount != account.Id || _session is null)
        {
            if (_session is { } old)
            {
                _session = null;
                _ = Task.Run(async () => await old.DisposeAsync(), CancellationToken.None);
            }

            string password = _credentials.Read(account.Id) ?? throw new MailException("Für das Konto ist kein Passwort gespeichert.");
            _session = new MailboxSession(_connector, account, password);
            _sessionAccount = account.Id;
        }

        MailboxSession session = _session;
        IReadOnlyList<MailFolder> all = await Task.Run(() => session.GetFoldersAsync(cancellation), cancellation);
        IReadOnlyList<MailFolder> folders = FolderTree.Sort(all);
        MailArchive? archive = _archive;
        var result = new List<FolderItem>();
        for (int i = 0; i < folders.Count; i++)
        {
            MailFolder folder = folders[i];
            LoadText = $"Ordner {i + 1} von {folders.Count}: {folder.FullName}";
            ProgressUnknown = false;
            ProgressValue = 100.0 * i / folders.Count;
            int depth = folder.Path.Count - 1;
            string name = folder.FullName;
            if (!folder.CanOpen)
            {
                result.Add(new FolderItem(name, depth, PackIconKind.FolderOutline, new FolderContents(new Dictionary<long, long>()), false, SelectionChanged) { TreeName = folder.Path[^1], Path = folder.Path });
                continue;
            }

            (ServerFolder contents, HashSet<uint> archived) = await Task.Run(async () =>
            {
                ServerFolder loaded = await session.GetContentsAsync(folder, cancellation);
                IndexedFolder? indexed = archive?.Index.GetFolders().FirstOrDefault(f => f.AccountIdentity == account.Identity && f.FullName == folder.FullName);
                HashSet<uint> known = indexed is null ? [] : [.. archive!.Index.GetArchivedUids(indexed.Id, loaded.UidValidity).Keys.Where(loaded.Sizes.ContainsKey)];
                return (loaded, known);
            }, cancellation);
            result.Add(new FolderItem(name, depth, IconFor(folder.Role), new FolderContents(contents.Sizes.ToDictionary(s => (long)s.Key, s => s.Value)), true, SelectionChanged)
            {
                TreeName = folder.Path[^1],
                Path = folder.Path,
                Server = contents,
                Archived = archived,
            });
        }

        return result;
    }

    public static PackIconKind IconFor(FolderRole role) => role switch
    {
        FolderRole.Inbox => PackIconKind.InboxOutline,
        FolderRole.Junk => PackIconKind.EmailAlertOutline,
        FolderRole.Trash => PackIconKind.TrashCanOutline,
        FolderRole.Drafts => PackIconKind.FileEditOutline,
        FolderRole.Sent => PackIconKind.SendOutline,
        FolderRole.All => PackIconKind.EmailMultipleOutline,
        _ => PackIconKind.FolderOutline,
    };

    #endregion

    #region Mails

    public bool IsLoading
    {
        get;
        private set => Set(ref field, value);
    }

    public string LoadText
    {
        get;
        private set => Set(ref field, value);
    } = string.Empty;

    public bool ProgressUnknown
    {
        get;
        private set => Set(ref field, value);
    } = true;

    public double ProgressValue
    {
        get;
        private set => Set(ref field, value);
    }

    public string? LoadError
    {
        get;
        private set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(HasLoadError));
            }
        }
    }

    public bool HasLoadError => LoadError is not null;

    public string ResultText
    {
        get;
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>Stops loading; what is already shown stays.</summary>
    public void StopLoading()
    {
        _loadNumber++;
        _loading.Cancel();
        IsLoading = false;
        LoadError = "Das Laden wurde abgebrochen.";
        if (ActiveFilter is not null)
        {
            // Shows what the filter has found so far.
            RefreshFilter();
        }
    }

    /// <summary>Loads the mails of the selected folder.</summary>
    private async Task LoadRowsAsync(bool delay = false)
    {
        CancellationToken cancellation = Restart(ref _loading);
        int number = ++_loadNumber;
        LoadError = null;
        try
        {
            if (delay)
            {
                await Task.Delay(250, cancellation);
            }

            FolderItem? folder = SelectedFolder;
            IReadOnlyList<MailRow> rows = [];
            int total = 0;
            if (folder is not null)
            {
                IsLoading = true;
                ProgressUnknown = true;
                LoadText = "Mails werden geladen …";
                (rows, total) = IsServer ? await ReadServerRowsAsync(folder, cancellation) : await ReadArchiveRowsAsync(folder, cancellation);
            }

            if (ActiveFilter is { } filter && number == _loadNumber)
            {
                await ApplyFilterAsync(filter, rows, cancellation);
            }

            if (number != _loadNumber)
            {
                return;
            }

            _limited = total > rows.Count ? total : null;
            // Replacing the rows clears the selection of the list.
            MailRow? selected = Selected;
            Rows.Replace(rows);
            Selected = selected is null ? null : rows.FirstOrDefault(r => r.Key == selected.Key && r.Folder == selected.Folder);
            UpdateResult();
        }
        catch (OperationCanceledException)
        {
            // Another folder was selected, or the user stopped loading.
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            _logger.LogError(ex, "The mails could not be loaded.");
            if (number == _loadNumber)
            {
                Rows.Replace([]);
                UpdateResult();
                LoadError = ex.Message;
            }
        }
        finally
        {
            if (number == _loadNumber)
            {
                IsLoading = false;
            }
        }
    }

    private int? _limited;

    private async Task<(IReadOnlyList<MailRow> Rows, int Total)> ReadServerRowsAsync(FolderItem folder, CancellationToken cancellation)
    {
        FolderItem[] parts = [.. (folder.IsAll ? folder.Parts : [folder]).Where(f => f.Server is not null)];
        MailboxSession session = await SessionAsync();
        string identity = _account!.Identity!;
        int total = parts.Sum(p => p.Count);
        int before = 0;
        foreach (FolderItem part in parts)
        {
            if (part.Rows is null)
            {
                int offset = before;
                var progress = new Progress<int>(count =>
                {
                    if (!cancellation.IsCancellationRequested)
                    {
                        LoadText = $"{part.Name}: {count:N0} von {part.Count:N0} Mails";
                        ProgressUnknown = false;
                        ProgressValue = 100.0 * (offset + count) / Math.Max(total, 1);
                    }
                });
                IReadOnlyList<ServerMessage> messages = await Task.Run(() => session.GetMessagesAsync(part.Server!, progress, cancellation), cancellation);
                part.Rows = [.. messages.Select(m => new MailRow(part, m.Uid, m.Subject, m.Sender, m.Recipients, m.ReceivedAt, m.Size, m.HasAttachments, !m.IsSeen, m.IsFlagged, part.Archived.Contains(m.Uid), SelectionChanged)
                {
                    Source = new FilterMail
                    {
                        Identity = identity,
                        Folder = part.Server,
                        Uid = m.Uid,
                        Facts = new MailFacts { Subject = m.Subject, Sender = m.Sender, Recipients = m.Recipients, Size = m.Size, Date = m.ReceivedAt, HasAttachments = m.HasAttachments, IsUnread = !m.IsSeen, IsFlagged = m.IsFlagged, IsArchived = _archive is null ? null : part.Archived.Contains(m.Uid) },
                    },
                })];
            }

            before += part.Count;
        }

        MailRow[] rows = [.. parts.SelectMany(p => p.Rows!)];
        return (rows, rows.Length);
    }

    private async Task<(IReadOnlyList<MailRow> Rows, int Total)> ReadArchiveRowsAsync(FolderItem folder, CancellationToken cancellation)
    {
        if (_archive is not { } archive)
        {
            return ([], 0);
        }

        Dictionary<long, FolderItem> parts = (folder.IsAll ? folder.Parts : [folder]).ToDictionary(f => f.ArchiveId!.Value);
        var request = new SearchRequest(SearchText, _account?.Identity, folder.ArchiveId, false, MaxArchiveRows, folder.IsAll && IsFiltered ? parts.Keys : null);
        return await Task.Run<(IReadOnlyList<MailRow>, int)>(() =>
        {
            SearchResult result = archive.Index.Search(request);
            return ([.. result.Messages.Where(m => parts.ContainsKey(m.FolderId)).Select(m => new MailRow(parts[m.FolderId], m.Id, m.Subject, m.Sender, m.Recipients, m.Date, m.Size, m.HasAttachments, false, false, true, SelectionChanged)
                {
                    Source = new FilterMail
                    {
                        Identity = parts[m.FolderId].Indexed!.AccountIdentity,
                        ArchivePath = m.Path,
                        Facts = new MailFacts { Subject = m.Subject, Sender = m.Sender, Recipients = m.Recipients, Size = m.Size, Date = m.Date, HasAttachments = m.HasAttachments, IsArchived = true },
                    },
                })],
                result.TotalCount);
        }, cancellation);
    }

    private Task<MailboxSession> SessionAsync()
    {
        MailAccount account = _account!.Account!;
        if (_session is null || _sessionAccount != account.Id)
        {
            _session = new MailboxSession(_connector, account, _credentials.Read(account.Id) ?? throw new MailException("Für das Konto ist kein Passwort gespeichert."));
            _sessionAccount = account.Id;
        }

        return Task.FromResult(_session);
    }

    #endregion

    #region Search and filters

    public IReadOnlyList<SizeOption> SizeOptions { get; } =
    [
        new("Jede Größe", 0), new("ab 100 KB", 100 * 1024), new("ab 1 MB", 1024 * 1024), new("ab 5 MB", 5 * 1024 * 1024),
        new("ab 10 MB", 10 * 1024 * 1024), new("ab 25 MB", 25 * 1024 * 1024),
    ];

    /// <summary>The archive searches the full text at once; on the server this filters subject and names, see <see cref="SearchServerAsync"/>.</summary>
    public string SearchText
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                _serverMatches = null;
                if (IsServer)
                {
                    RefreshFilter();
                }
                else
                {
                    _ = LoadRowsAsync(delay: true);
                }
            }
        }
    } = string.Empty;

    public SizeOption MinimumSize
    {
        get => field ??= SizeOptions[0];
        set => SetFilter(ref field, value ?? SizeOptions[0]);
    }

    public DateTime? From
    {
        get;
        set => SetFilter(ref field, value);
    }

    public DateTime? To
    {
        get;
        set => SetFilter(ref field, value);
    }

    public bool OnlyWithAttachments
    {
        get;
        set => SetFilter(ref field, value);
    }

    public bool OnlyUnread
    {
        get;
        set => SetFilter(ref field, value);
    }

    public bool OnlyNotArchived
    {
        get;
        set => SetFilter(ref field, value);
    }

    private static readonly FilterChoice s_noFilter = new(null, "Kein Filter, alle Mails", null);
    private FilterChoice _chosen = s_noFilter;
    private MailFilter? _filter;

    /// <summary>The advanced filter while its head is shown.</summary>
    private MailFilter? ActiveFilter => UsesAdvancedFilter ? _filter : null;

    /// <summary>
    /// Switches between the simple filters and the advanced one. Only the ones that are shown have an effect; the others keep
    /// their values for later.
    /// </summary>
    public bool UsesAdvancedFilter
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                Raise(nameof(UsesSimpleFilters));
                ShowFiltered(_filter is not null);
            }
        }
    }

    public bool UsesSimpleFilters => !UsesAdvancedFilter;

    /// <summary>Until a mail is tested it is hidden, so that nobody selects one that does not match.</summary>
    private void ShowFiltered(bool testAgain)
    {
        RefreshFilter();
        if (testAgain && _allFolders.Count > 0)
        {
            // Folders that are still loading apply the filter when they are there.
            _ = LoadRowsAsync();
        }
    }

    /// <summary>The advanced filters and the rules that can stand for one.</summary>
    public IReadOnlyList<FilterChoice> FilterChoices
    {
        get;
        private set => Set(ref field, value);
    } = [s_noFilter];

    public FilterChoice ChosenFilter
    {
        get => _chosen;
        set
        {
            // The list loses its selection for a moment when its entries are replaced.
            if (value is null || value == _chosen || !value.CanChoose)
            {
                return;
            }

            bool isSame = value.Id == _chosen.Id && value.Filter is not null && _chosen.Filter is not null && RuleCode.Write(value.Filter) == RuleCode.Write(_chosen.Filter);
            _chosen = value;
            Raise(nameof(ChosenFilter));
            if (!isSame)
            {
                _filter = value.Filter is { } filter ? new MailFilter(filter, _logger) : null;
                ShowFiltered(UsesAdvancedFilter);
            }
        }
    }

    /// <summary>
    /// Shows changed filters and rules for the choice. The chosen one stays with its new content; one that is gone or
    /// incomplete is no longer applied. <paramref name="apply"/> is the ID of a filter to choose.
    /// </summary>
    public void SetFilters(IEnumerable<Rule> filters, IEnumerable<Rule> rules, string? apply = null)
    {
        string? id = apply is null ? _chosen.Id : FilterId(apply);
        FilterChoices = [s_noFilter, .. filters.Select(f => Create(FilterId(f.Id), f.Name, f)), .. rules.Select(r => Create("Regel:" + r.Id, "Regel: " + r.Name, MailFilter.FromRule(r)))];
        ChosenFilter = FilterChoices.FirstOrDefault(c => c.Id == id && c.CanChoose) ?? s_noFilter;
        Raise(nameof(ChosenFilter));

        static FilterChoice Create(string id, string name, Rule filter) => MailFilter.IsUsable(filter) ? new(id, name, filter) : new(id, $"{name} (unvollständig)", null);
    }

    /// <summary>The ID of the entry for a filter; a rule can have the same number.</summary>
    public static string FilterId(string id) => "Filter:" + id;

    /// <summary>Tests the mails with the advanced filter, which may load headers or texts for it.</summary>
    private async Task ApplyFilterAsync(MailFilter filter, IReadOnlyList<MailRow> rows, CancellationToken cancellation)
    {
        LoadText = $"Filter „{filter.Name}“ prüft {Format.Mails(rows.Count)} …";
        ProgressUnknown = true;
        var progress = new Progress<int>(done =>
        {
            if (!cancellation.IsCancellationRequested)
            {
                LoadText = $"Filter „{filter.Name}“: {done:N0} von {rows.Count:N0} Mails geprüft";
                ProgressUnknown = false;
                ProgressValue = 100.0 * done / Math.Max(rows.Count, 1);
            }
        });
        var sources = new FilterSources(_archive, IsServer ? await SessionAsync() : null, [.. _allFolders.Select(f => f.Server).OfType<ServerFolder>().Where(f => f.Folder.Role == FolderRole.Sent)]);
        await Task.Run(() => filter.ApplyAsync([.. rows.Select(r => r.Source)], sources, progress, cancellation), cancellation);
    }

    public void ClearFilters()
    {
        ChosenFilter = s_noFilter;
        SearchText = string.Empty;
        MinimumSize = SizeOptions[0];
        From = null;
        To = null;
        OnlyWithAttachments = false;
        OnlyUnread = false;
        OnlyNotArchived = false;
    }

    /// <summary>Lets the server search the full text of the shown folders.</summary>
    public async Task SearchServerAsync()
    {
        string text = SearchText.Trim();
        if (!IsServer || text.Length == 0 || SelectedFolder is not { } folder)
        {
            return;
        }

        // The mails of the folders have to be there before the matches can be shown.
        await LoadRowsAsync();
        CancellationToken cancellation = Restart(ref _loading);
        int number = ++_loadNumber;
        IsLoading = true;
        LoadError = null;
        ProgressUnknown = true;
        try
        {
            MailboxSession session = await SessionAsync();
            var matches = new HashSet<(FolderItem, long)>();
            foreach (FolderItem part in (folder.IsAll ? folder.Parts : [folder]).Where(f => f.Server is { Sizes.Count: > 0 }))
            {
                LoadText = $"Volltextsuche auf dem Server: {part.Name}";
                IReadOnlyList<uint> uids = await Task.Run(() => session.SearchTextAsync(part.Server!, text, cancellation), cancellation);
                matches.UnionWith(uids.Select(u => (part, (long)u)));
            }

            if (number == _loadNumber)
            {
                _serverMatches = matches;
                RefreshFilter();
            }
        }
        catch (OperationCanceledException)
        {
            // Another folder was selected, or the user stopped the search.
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            _logger.LogError(ex, "The search on the server failed.");
            if (number == _loadNumber)
            {
                LoadError = ex.Message;
            }
        }
        finally
        {
            if (number == _loadNumber)
            {
                IsLoading = false;
            }
        }
    }

    private void SetFilter<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (Set(ref field, value, name))
        {
            RefreshFilter();
        }
    }

    private void RefreshFilter()
    {
        View.Refresh();
        UpdateResult();
    }

    private bool Matches(MailRow row) =>
        (UsesAdvancedFilter ? ActiveFilter is not { } filter || (filter.TryGet(row.Source, out bool? isShown) && isShown == true) : MatchesSimple(row))
        && (!IsServer || (_serverMatches is { } matches ? matches.Contains((row.Folder, row.Key)) : MatchesText(row)));

    private bool MatchesSimple(MailRow row) =>
        row.Size >= MinimumSize.Minimum
        && (!OnlyWithAttachments || row.HasAttachments)
        && (!OnlyUnread || !IsServer || row.IsUnread)
        && (!OnlyNotArchived || !IsServer || !row.IsArchived)
        && (From is null || row.Date >= From.Value.Date)
        && (To is null || row.Date < To.Value.Date.AddDays(1));

    private bool MatchesText(MailRow row) =>
        SearchText.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(word => row.SearchText.Contains(word, StringComparison.CurrentCultureIgnoreCase));

    private void UpdateResult()
    {
        long size = View.Cast<MailRow>().Sum(r => r.Size);
        ResultText = $"{Format.Mails(View.Count)}, {Format.Size(size)}"
            + (_limited is { } total ? $" – die neuesten {MaxArchiveRows:N0} von {total:N0}" : View.Count < Rows.Count ? $" (von {Rows.Count:N0})" : string.Empty)
            + (_serverMatches is not null ? " – Volltextsuche" : string.Empty)
            + DescribeFilter();
        Raise(nameof(VisibleChecked));
    }

    /// <summary>Mails that the advanced filter hides without a clear answer must not go unnoticed.</summary>
    private string DescribeFilter()
    {
        if (ActiveFilter is not { } filter)
        {
            return string.Empty;
        }

        int open = 0, unclear = 0;
        foreach (MailRow row in Rows)
        {
            if (!filter.TryGet(row.Source, out bool? isShown))
            {
                open++;
            }
            else if (isShown is null)
            {
                unclear++;
            }
        }

        return $" – Filter „{filter.Name}“" + (open > 0 ? $", {open:N0} noch nicht geprüft" : string.Empty) + (unclear > 0 ? $", {unclear:N0} unklar und ausgeblendet" : string.Empty);
    }

    #endregion

    #region Selection

    public string SelectionText
    {
        get;
        private set => Set(ref field, value);
    } = string.Empty;

    /// <summary>True when mails or whole folders are selected.</summary>
    public bool HasSelection
    {
        get;
        private set => Set(ref field, value);
    }

    /// <summary>State of the check box above the list, for all mails that the filters show.</summary>
    public bool? VisibleChecked
    {
        get
        {
            int selected = View.Cast<MailRow>().Count(r => r.IsChecked);
            return selected == 0 ? false : selected == View.Count ? true : null;
        }
        set => SelectRows(View.Cast<MailRow>(), value == true);
    }

    /// <summary>All folders, also those that the filter hides.</summary>
    private IEnumerable<FolderItem> Parts => _allFolders;

    public void SelectRows(IEnumerable<MailRow> rows, bool selected)
    {
        foreach (MailRow row in rows)
        {
            row.Folder.Contents.Select(row.Key, selected);
        }

        SelectionChanged();
    }

    /// <summary>Selects or deselects folders, on request with everything below them.</summary>
    public void SelectFolders(IReadOnlyList<FolderItem> folders, bool selected, bool withSubfolders = false)
    {
        IEnumerable<FolderItem> chosen = folders.FirstOrDefault(f => f.IsAll) is { } all ? all.Parts
            : Parts.Where(p => folders.Contains(p) || (withSubfolders && folders.Any(f => f.Path.Count > 0 && f.Path.Count < p.Path.Count && p.Path.Take(f.Path.Count).SequenceEqual(f.Path))));
        foreach (FolderItem folder in chosen.Where(f => f.CanCheck))
        {
            folder.Contents.SelectAll(selected);
        }

        SelectionChanged();
    }

    /// <summary>True when folders themselves are selected, not only their mails.</summary>
    public bool HasWholeFolders => Parts.Any(f => f.Contents.IsWhole);

    public void ClearSelection()
    {
        foreach (FolderItem folder in Parts)
        {
            folder.Contents.SelectAll(false);
        }

        SelectionChanged();
    }

    /// <summary>The selected mails by server folder.</summary>
    public IReadOnlyList<MailSelection> GetServerSelection() =>
        [.. Parts.Where(f => f.Server is not null && f.Contents.State != false)
            .Select(f => new MailSelection(f.Server!.Folder, f.Server.UidValidity, f.Contents.Selected.Select(k => (uint)k).ToHashSet(), f.Contents.State == true))];

    /// <summary>The selected mails in the archive.</summary>
    public IReadOnlyList<long> GetArchiveSelection() => [.. Parts.Where(f => f.ArchiveId is not null).SelectMany(f => f.Contents.Selected)];

    /// <summary>The selected mails in the archive by folder.</summary>
    public IReadOnlyList<ArchiveSelection> GetArchiveFolders() =>
        [.. Parts.Where(f => f.Indexed is not null && f.Contents.State != false).Select(f => new ArchiveSelection(f.Indexed!, [.. f.Contents.Selected], f.Contents.State == true))];

    /// <summary>Number and size of the selected mails, and how many of them are not archived.</summary>
    public (int Mails, long Size, int NotArchived, int Folders) GetSelectionTotals()
    {
        FolderItem[] folders = [.. Parts.Where(f => f.Contents.State != false)];
        return (folders.Sum(f => f.Contents.Selected.Count), folders.Sum(f => f.Contents.SelectedSize),
            folders.Where(f => f.Server is not null).Sum(f => f.Contents.Selected.Count(k => !f.Archived.Contains((uint)k))), folders.Length);
    }

    private void SelectionChanged()
    {
        foreach (MailRow row in Rows)
        {
            row.Refresh();
        }

        UpdateSelection();
    }

    private void UpdateSelection()
    {
        foreach (FolderItem folder in Folders)
        {
            folder.Refresh();
        }

        (int mails, long size, _, int folders) = GetSelectionTotals();
        HasSelection = folders > 0;
        long total = Parts.Sum(f => f.Size);
        SelectionText = folders == 0 ? "Nichts ausgewählt"
            : !IsServer || size == 0 ? $"{Format.Mails(mails)} ausgewählt, {Format.Size(size)}"
            : $"{Format.Mails(mails)} ausgewählt – spart {Format.Size(size)} auf dem Server ({Format.Share(size, total)} des Postfachs)";
        int hidden = Parts.Where(f => f.Contents.State != false && !Folders.Contains(f)).Sum(f => f.Contents.Selected.Count);
        if (hidden > 0)
        {
            SelectionText += $", davon {Format.Mails(hidden)} in ausgeblendeten Ordnern";
        }

        Raise(nameof(VisibleChecked));
    }

    #endregion

    #region Opened mail

    public MailRow? Selected
    {
        get;
        set
        {
            if (Set(ref field, value))
            {
                _ = ReadAsync(value);
            }
        }
    }

    /// <summary>File of the selected mail in the archive.</summary>
    public string? SelectedFile => Selected?.ArchivePath is { } path && _archive is { } archive ? archive.Layout.FullPath(path) : null;

    public MailDocument? Document
    {
        get;
        private set => Set(ref field, value);
    }

    public string DocumentHint
    {
        get;
        private set => Set(ref field, value);
    } = "Eine Mail auswählen, um sie zu lesen.";

    private async Task ReadAsync(MailRow? row)
    {
        CancellationToken cancellation = Restart(ref _reading);
        Document = null;
        if (row is null)
        {
            DocumentHint = "Eine Mail auswählen, um sie zu lesen.";
            return;
        }

        DocumentHint = "Mail wird geladen …";
        try
        {
            MailDocument? document;
            if (row.Folder.Server is { } folder)
            {
                // Moving through the list with the arrow keys must not load every mail on the way.
                await Task.Delay(150, cancellation);
                MailboxSession session = await SessionAsync();
                document = await Task.Run(async () => await session.DownloadAsync(folder, (uint)row.Key, cancellation) is { } raw ? MailDocument.Load(raw) : null, cancellation);
            }
            else
            {
                string path = _archive!.Layout.FullPath(row.ArchivePath!);
                document = await Task.Run(async () => MailDocument.Load(await File.ReadAllBytesAsync(path, cancellation)), cancellation);
            }

            if (!cancellation.IsCancellationRequested)
            {
                Document = document;
                DocumentHint = document is null ? "Die Mail ist auf dem Server nicht mehr vorhanden." : string.Empty;
            }
        }
        catch (OperationCanceledException)
        {
            // Another mail was selected.
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            _logger.LogError(ex, "A mail could not be read.");
            if (!cancellation.IsCancellationRequested)
            {
                DocumentHint = ex is MailException ? ex.Message : "Die Datei dieser Mail kann nicht gelesen werden. Ist der Archivordner erreichbar?";
            }
        }
    }

    #endregion

    private static CancellationToken Restart(ref CancellationTokenSource source)
    {
        source.Cancel();
        source = new CancellationTokenSource();
        return source.Token;
    }

    private static bool IsExpected(Exception ex) => ex is MailException or ArchiveException or IOException or UnauthorizedAccessException or SqliteException or Win32Exception;
}
