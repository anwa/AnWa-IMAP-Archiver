using System.Windows;

using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;
using AnWaImapArchiver.ViewModels;

using AnWaSoft.Design.Wpf.Controls;

using MaterialDesignThemes.Wpf;

namespace AnWaImapArchiver.Windows;

/// <summary>A target in the dialog: a folder of the server, or null for the top level.</summary>
public sealed class MoveFolderItem(MailFolder? folder)
{
    public MailFolder? Folder { get; } = folder;

    public string Name { get; } = folder?.Path[^1] ?? "Oberste Ebene";

    public PackIconKind Icon { get; } = folder is null ? PackIconKind.EmailMultipleOutline : BrowserViewModel.IconFor(folder.Role);

    public Thickness Indent { get; } = new(folder is null ? 0 : (folder.Path.Count - 1) * 16, 0, 0, 0);
}

/// <summary>Asks for the account and the folder that take the selected mails.</summary>
public partial class MoveWindow : ChromeWindow
{
    private readonly MailAccount _source;
    private readonly IReadOnlyList<MailSelection> _selection;
    private readonly Func<MailAccount, CancellationToken, Task<IReadOnlyList<MailFolder>>> _loadFolders;
    private CancellationTokenSource _loading = new();

    /// <summary><paramref name="keepFolders"/> is the first state of the option for whole folders.</summary>
    public MoveWindow(string scope, MailAccount source, IReadOnlyList<MailAccount> accounts, IReadOnlyList<MailSelection> selection, bool keepFolders,
        Func<MailAccount, CancellationToken, Task<IReadOnlyList<MailFolder>>> loadFolders)
    {
        _source = source;
        _selection = selection;
        _loadFolders = loadFolders;
        InitializeComponent();
        ScopeText.Text = scope;
        bool folders = selection.Any(ServerMove.MovesAsFolder);
        KeepBox.Visibility = folders ? Visibility.Visible : Visibility.Collapsed;
        KeepBox.IsChecked = folders && keepFolders;
        AccountBox.ItemsSource = accounts;
        Closed += (_, _) => _loading.Cancel();
        Loaded += (_, _) => AccountBox.SelectedItem = accounts.FirstOrDefault(a => a.Id == source.Id);
        Update();
    }

    public MailAccount? TargetAccount => AccountBox.SelectedItem as MailAccount;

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
                FolderList.ItemsSource = new[] { new MoveFolderItem(null) }.Concat(folders.Select(f => new MoveFolderItem(f))).ToArray();
                FoldersLabel.Text = "Zielordner";
            }
        }
        catch (OperationCanceledException)
        {
            // Another account was chosen or the dialog was closed.
        }
        catch (Exception ex) when (ex is MailException or System.ComponentModel.Win32Exception)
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

        string text = TargetAccount!.Identity == _source.Identity
            ? "Der Server verschiebt die Mails innerhalb des Postfachs."
            : $"Jede Mail wird nach „{TargetAccount.Name}“ kopiert, dort geprüft und erst danach aus „{_source.Name}“ gelöscht. Lässt sich die Kopie nicht bestätigen, bleibt die Mail am alten Platz. Bei vielen Mails kann das dauern.";
        ExplanationText.Text = text + (KeepFolders
            ? " Gibt es am Ziel schon einen Ordner mit gleichem Namen, kommen die Mails dort hinein."
            : " Die bisherigen Ordner bleiben stehen.")
            + (KeepFolders && _selection.Any(s => s.IsWholeFolder && !ServerMove.MovesAsFolder(s)) ? " Posteingang und Systemordner bleiben stehen, nur ihre Mails werden verschoben." : string.Empty);
    }

    private string? GetProblem()
    {
        if (TargetAccount is not { } account || FolderList.SelectedItem is not MoveFolderItem { Folder: var folder })
        {
            return "Bitte wählen, wohin verschoben werden soll.";
        }

        bool needsFolder = _selection.Any(s => !KeepFolders || !ServerMove.MovesAsFolder(s));
        if (NewFolder is null && needsFolder && folder is not { CanOpen: true })
        {
            return folder is null ? "Auf der obersten Ebene können keine Mails liegen. Bitte einen Ordner wählen oder einen neuen benennen."
                : "Dieser Ordner kann nur Unterordner enthalten. Bitte einen anderen wählen oder einen neuen Unterordner benennen.";
        }

        if (account.Identity != _source.Identity)
        {
            return null;
        }

        return KeepFolders && folder is not null && ServerMove.IsInside(_selection, folder) ? "Ein Ordner kann nicht in sich selbst verschoben werden."
            : !KeepFolders && NewFolder is null && _selection.All(s => s.Folder.FullName == folder?.FullName) ? "Die Mails liegen schon in diesem Ordner."
            : null;
    }

    private void OnOptionChanged(object sender, RoutedEventArgs e) => Update();

    private void OnNameChanged(object sender, RoutedEventArgs e) => Update();

    private void OnStartClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
