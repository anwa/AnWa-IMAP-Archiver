using System.Windows;

using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;
using AnWaImapArchiver.Core.Services;
using AnWaImapArchiver.ViewModels;

using AnWaSoft.Design.Wpf.Controls;

using MaterialDesignThemes.Wpf;

using Microsoft.Data.Sqlite;

namespace AnWaImapArchiver.Windows;

/// <summary>A target in the dialog: a folder of the server, or null for the top level.</summary>
public sealed class MoveFolderItem(MailFolder? folder)
{
    public MailFolder? Folder { get; } = folder;

    public string Name { get; } = folder?.Path[^1] ?? "Oberste Ebene";

    public PackIconKind Icon { get; } = folder is null ? PackIconKind.EmailMultipleOutline : BrowserViewModel.IconFor(folder.Role);

    public Thickness Indent { get; } = new(folder is null ? 0 : (folder.Path.Count - 1) * 16, 0, 0, 0);
}

/// <summary>An account that can take mails; <c>Account</c> is null for a mailbox of the archive.</summary>
public sealed record MoveAccount(string Name, string Identity, MailAccount? Account)
{
    /// <summary>Screen readers read this text.</summary>
    public override string ToString() => Name;
}

/// <summary>Selected mails of a folder and the mailbox they are in.</summary>
public sealed record MoveSource(string Identity, MailSelection Selection);

/// <summary>Asks for the account and the folder that take the selected mails, on the server or in the archive.</summary>
public partial class MoveWindow : ChromeWindow
{
    private readonly bool _archive;
    private readonly IReadOnlyList<MoveAccount> _accounts;
    private readonly IReadOnlyList<MoveSource> _sources;
    private readonly LastTarget? _last;
    private readonly Func<MoveAccount, CancellationToken, Task<IReadOnlyList<MailFolder>>> _loadFolders;
    private CancellationTokenSource _loading = new();

    /// <summary><paramref name="keepFolders"/> is the first state of the option for whole folders, <paramref name="last"/> the first target.</summary>
    public MoveWindow(string scope, bool archive, IReadOnlyList<MoveAccount> accounts, IReadOnlyList<MoveSource> sources, bool keepFolders, LastTarget? last,
        Func<MoveAccount, CancellationToken, Task<IReadOnlyList<MailFolder>>> loadFolders)
    {
        _archive = archive;
        _accounts = accounts;
        _sources = sources;
        _last = last;
        _loadFolders = loadFolders;
        InitializeComponent();
        Title = archive ? "Im Archiv verschieben" : "Auf dem Server verschieben";
        ScopeText.Text = scope;
        bool folders = sources.Any(s => ServerMove.MovesAsFolder(s.Selection));
        KeepBox.Visibility = folders ? Visibility.Visible : Visibility.Collapsed;
        KeepBox.IsChecked = folders && keepFolders;
        AccountBox.ItemsSource = accounts;
        Closed += (_, _) => _loading.Cancel();
        Loaded += (_, _) => AccountBox.SelectedItem = accounts.FirstOrDefault(a => a.Identity == last?.Identity) ?? accounts.FirstOrDefault(a => a.Identity == sources[0].Identity);
        Update();
    }

    public MoveAccount? TargetAccount => AccountBox.SelectedItem as MoveAccount;

    /// <summary>The chosen target for the next time.</summary>
    public LastTarget? Target => TargetAccount is { } account ? new LastTarget(account.Identity, (FolderList.SelectedItem as MoveFolderItem)?.Folder?.Path ?? [], NewFolder) : null;

    public string? TargetFolder => (FolderList.SelectedItem as MoveFolderItem)?.Folder?.FullName;

    public string? NewFolder => NewFolderBox.Text.Trim() is { Length: > 0 } name ? name : null;

    public bool KeepFolders => KeepBox.IsChecked == true;

    private async void OnAccountChanged(object sender, RoutedEventArgs e)
    {
        await _loading.CancelAsync();
        var loading = new CancellationTokenSource();
        _loading = loading;
        FolderList.ItemsSource = null;
        Update();
        if (TargetAccount is not { } account)
        {
            return;
        }

        FoldersLabel.Text = "Ordner werden gelesen …";
        try
        {
            IReadOnlyList<MailFolder> folders = await _loadFolders(account, loading.Token);
            if (!loading.IsCancellationRequested)
            {
                MoveFolderItem[] items = [new MoveFolderItem(null), .. folders.Select(f => new MoveFolderItem(f))];
                FolderList.ItemsSource = items;
                FoldersLabel.Text = "Zielordner";
                if (_last?.Identity == account.Identity && (_last.Path.Count + (_last.NewFolder?.Length ?? 0) == 0 ? items[0] : items.FirstOrDefault(i => i.Folder is not null && i.Folder == _last.Find(folders))) is { } item)
                {
                    FolderList.SelectedItem = item;
                    FolderList.ScrollIntoView(item);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Another account was chosen or the dialog was closed.
        }
        catch (Exception ex) when (ex is MailException or ArchiveException or SqliteException or IOException or System.ComponentModel.Win32Exception)
        {
            if (!loading.IsCancellationRequested)
            {
                FoldersLabel.Text = ex.Message;
            }
        }
    }

    private void Update()
    {
        string? problem = GetProblem();
        StartButton.IsEnabled = problem is null;
        if (problem is not null)
        {
            ExplanationText.Text = problem;
            return;
        }

        string text = _archive ? "Die Dateien ziehen im Archiv um und werden dabei nicht verändert. Auf dem Server ändert sich nichts."
            : TargetAccount!.Identity == _sources[0].Identity ? "Der Server verschiebt die Mails innerhalb des Postfachs."
            : $"Jede Mail wird nach „{TargetAccount.Name}“ kopiert, dort geprüft und erst danach aus „{_accounts.First(a => a.Identity == _sources[0].Identity).Name}“ gelöscht. Lässt sich die Kopie nicht bestätigen, bleibt die Mail am alten Platz. Bei vielen Mails kann das dauern.";
        ExplanationText.Text = text + (KeepFolders
            ? " Gibt es am Ziel schon einen Ordner mit gleichem Namen, kommen die Mails dort hinein."
            : _archive ? string.Empty : " Die bisherigen Ordner bleiben stehen.")
            + (KeepFolders && _sources.Any(s => s.Selection.IsWholeFolder && !ServerMove.MovesAsFolder(s.Selection)) ? $" {(_archive ? "Der Posteingang bleibt" : "Posteingang und Systemordner bleiben")} stehen, nur die Mails daraus werden verschoben." : string.Empty);
    }

    private string? GetProblem()
    {
        if (TargetAccount is not { } account || FolderList.SelectedItem is not MoveFolderItem { Folder: var folder })
        {
            return "Bitte wählen, wohin verschoben werden soll.";
        }

        bool needsFolder = _sources.Any(s => !KeepFolders || !ServerMove.MovesAsFolder(s.Selection));
        if (NewFolder is null && needsFolder && folder is not { CanOpen: true })
        {
            return folder is null ? "Auf der obersten Ebene können keine Mails liegen. Bitte einen Ordner wählen oder einen neuen benennen."
                : "Dieser Ordner kann nur Unterordner enthalten. Bitte einen anderen wählen oder einen neuen Unterordner benennen.";
        }

        MoveSource[] same = [.. _sources.Where(s => s.Identity == account.Identity)];
        return KeepFolders && folder is not null && ServerMove.IsInside([.. same.Select(s => s.Selection)], folder) ? "Ein Ordner kann nicht in sich selbst verschoben werden."
            : !KeepFolders && NewFolder is null && same.Length == _sources.Count && same.All(s => s.Selection.Folder.FullName == folder?.FullName) ? "Die Mails liegen schon in diesem Ordner."
            : null;
    }

    private void OnOptionChanged(object sender, RoutedEventArgs e) => Update();

    private void OnNameChanged(object sender, RoutedEventArgs e) => Update();

    private void OnStartClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
