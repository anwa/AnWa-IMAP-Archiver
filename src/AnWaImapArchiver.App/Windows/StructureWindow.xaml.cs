using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;
using AnWaImapArchiver.Core.Services;
using AnWaImapArchiver.ViewModels;

using AnWaSoft.Design.Wpf.Controls;
using AnWaSoft.Design.Wpf.Status;

using MaterialDesignThemes.Wpf;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace AnWaImapArchiver.Windows;

/// <summary>A planned folder in the list; <c>Match</c> is null while no mailbox is compared.</summary>
public sealed record StructureRow(PlannedFolder Planned, FolderMatch? Match, bool IsChecked)
{
    public string Name => Planned.Path[^1];

    public string Description => Planned.Description.ReplaceLineEndings(" ");

    public Visibility DescriptionVisibility => Description.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public Thickness Indent => new((Planned.Path.Count - 1) * 20, 0, 8, 0);

    public bool IsMissing => Match is { Existing: null };

    public Visibility CheckVisibility => Match is null ? Visibility.Collapsed : IsMissing ? Visibility.Visible : Visibility.Hidden;

    public string CheckName => $"{Planned.Folder} anlegen";

    public Visibility StatusVisibility => Match is null ? Visibility.Collapsed : Visibility.Visible;

    public StatusKind StatusKind => Match is null ? StatusKind.Neutral : Match.Existing is { CanOpen: true } ? StatusKind.Ok : StatusKind.Warning;

    public PackIconKind StatusIcon => IsMissing ? PackIconKind.FolderPlusOutline : PackIconKind.CheckCircleOutline;

    public string Status => Match is null ? string.Empty : IsMissing ? "fehlt" : Match.Existing!.CanOpen ? "vorhanden" : "nur für Unterordner";

    public string? StatusHint => Match?.Existing is { } existing ? $"Im Konto: {existing.FullName}" : null;

    public string AccessibleName => Planned.Folder + (Match is null ? string.Empty : $", {Status}");
}

/// <summary>Edits the planned folder structure, compares it with a mailbox and creates missing folders there. Every change is saved at once.</summary>
public partial class StructureWindow : ChromeWindow
{
    private const string FileFilter = "Ordnerstruktur (*.json)|*.json";
    private readonly MainViewModel _model;
    private readonly StructureStore _store;
    private readonly ILogger _logger;
    private readonly HashSet<string> _skipped = new(StringComparer.Ordinal);
    private readonly List<MailAccount> _changed = [];
    private IReadOnlyList<PlannedFolder> _folders;
    private IReadOnlyList<MailFolder>? _existing;
    private string? _selected;
    private PlannedFolder? _shown;
    private bool _updating;
    private CancellationTokenSource _loading = new();
    private CancellationTokenSource? _operation;

    public StructureWindow(MainViewModel model, StructureStore store, IReadOnlyList<PlannedFolder> folders, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(model);
        _model = model;
        _store = store;
        _folders = folders;
        _logger = logger;
        InitializeComponent();
        AccountBox.ItemsSource = (MoveAccount[])[.. model.Accounts.Select(a => new MoveAccount($"{a.Name} – Server", a.Identity, a)),
            .. model.Archive is null ? [] : model.ArchiveAccounts.Select(a => new MoveAccount($"{a.Name} – Archiv", a.Identity, null) { ArchiveName = a.Name })];
        ShowState(StatusKind.Neutral, "Ein Konto wählen, um es mit der Struktur zu vergleichen.");
        Closed += (_, _) => _loading.Cancel();
        ShowRows();
    }

    /// <summary>Accounts with new folders on the server.</summary>
    public IReadOnlyList<MailAccount> ChangedAccounts => _changed;

    private MoveAccount? Account => AccountBox.SelectedItem as MoveAccount;

    protected override void OnClosing(CancelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (_operation is not null)
        {
            // The window stays until the operation has stopped and shows what was created.
            _operation.Cancel();
            e.Cancel = true;
        }
        else if (!Commit())
        {
            e.Cancel = !MessageDialog.Confirm(this, "Die letzte Änderung konnte nicht gespeichert werden. Trotzdem schließen?", Title, "Schließen", "Zurück", StatusKind.Warning);
        }

        base.OnClosing(e);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

    #region Structure

    private void OnAddClick(object sender, RoutedEventArgs e) => Add(null);

    private void OnAddBelowClick(object sender, RoutedEventArgs e)
    {
        if (Commit() && _selected is { } parent)
        {
            Add(parent);
        }
    }

    private void Add(string? parent)
    {
        if (!Commit())
        {
            return;
        }

        string name = "Neuer Ordner";
        for (int number = 2; ; number++)
        {
            try
            {
                IReadOnlyList<PlannedFolder> folders = FolderStructure.Add(_folders, parent, name, out string added);
                _selected = added;
                Apply(folders);
                break;
            }
            catch (StructureException)
            {
                name = $"Neuer Ordner {number}";
            }
        }

        NameBox.Focus();
        NameBox.SelectAll();
    }

    private void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (_selected is not { } folder)
        {
            return;
        }

        int below = _folders.Count(f => FolderStructure.IsInside(f.Folder, folder)) - 1;
        if (below > 0 && !MessageDialog.Confirm(this, $"„{folder}“ mit {(below == 1 ? "einem Unterordner" : $"{below} Unterordnern")} aus der Struktur entfernen? In den Konten ändert sich nichts.",
            Title, "Entfernen", "Abbrechen", StatusKind.Warning))
        {
            return;
        }

        _selected = null;
        Apply(FolderStructure.Remove(_folders, folder));
    }

    private void OnFolderSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || FolderList.SelectedItem is not StructureRow row || row.Planned.Folder == _selected)
        {
            return;
        }

        string? old = _selected;
        string next = row.Planned.Folder;
        IReadOnlyList<PlannedFolder> before = _folders;
        Commit();
        if (old is not null && _selected is { } renamed && renamed != old && FolderStructure.IsInside(next, old))
        {
            next = renamed + next[old.Length..];
        }

        _selected = next;
        if (ReferenceEquals(before, _folders))
        {
            ShowDetails();
        }
        else
        {
            ShowRows();
        }
    }

    private void OnEditLeft(object sender, RoutedEventArgs e) => Commit();

    private void OnNameKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Commit();
            NameBox.SelectAll();
            e.Handled = true;
        }
    }

    /// <summary>Takes over the fields of the selected folder; false when the name is not possible or saving failed.</summary>
    private bool Commit()
    {
        if (_updating || _selected is not { } folder || _folders.FirstOrDefault(f => f.Folder == folder) is not { } current)
        {
            return true;
        }

        try
        {
            NameError.Visibility = Visibility.Collapsed;
            IReadOnlyList<PlannedFolder> folders = _folders;
            if (DescriptionBox.Text.Trim() != current.Description)
            {
                folders = FolderStructure.Describe(folders, folder, DescriptionBox.Text);
            }

            string selected = folder;
            if (NameBox.Text.Trim() != current.Path[^1])
            {
                folders = FolderStructure.Rename(folders, folder, NameBox.Text, out selected);
            }

            if (ReferenceEquals(folders, _folders))
            {
                return true;
            }

            _selected = selected;
            return Apply(folders);
        }
        catch (StructureException ex)
        {
            NameError.Text = ex.Message;
            NameError.Visibility = Visibility.Visible;
            return false;
        }
    }

    private bool Apply(IReadOnlyList<PlannedFolder> folders)
    {
        _folders = folders;
        ShowRows();
        try
        {
            _store.Save(folders);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "The folder structure could not be saved.");
            ShowState(StatusKind.Error, $"Die Struktur konnte nicht gespeichert werden: {ex.Message}");
            return false;
        }
    }

    private void OnImportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Ordnerstruktur importieren", Filter = FileFilter };
        if (!Commit() || dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            IReadOnlyList<PlannedFolder> folders = StructureStore.Import(dialog.FileName);
            if (_folders.Count == 0 || MessageDialog.Confirm(this, $"Die Datei enthält {Count(folders.Count)}. Sie ersetzen die jetzige Struktur mit {Count(_folders.Count)}. In den Konten ändert sich nichts.",
                "Ordnerstruktur importieren", "Ersetzen", "Abbrechen", StatusKind.Warning))
            {
                _selected = null;
                _skipped.Clear();
                Apply(folders);
            }
        }
        catch (Exception ex) when (ex is StructureException or IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "A folder structure could not be imported.");
            MessageDialog.Show(this, ex.Message, "Ordnerstruktur importieren", StatusKind.Error);
        }
    }

    private void OnExportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Title = "Ordnerstruktur exportieren", Filter = FileFilter, FileName = "Ordnerstruktur.json" };
        if (!Commit() || dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            StructureStore.Export(dialog.FileName, _folders);
            ShowState(StatusKind.Ok, $"{Count(_folders.Count)} exportiert.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "The folder structure could not be exported.");
            MessageDialog.Show(this, ex.Message, "Ordnerstruktur exportieren", StatusKind.Error);
        }
    }

    #endregion

    #region Comparison

    private async void OnAccountChanged(object sender, SelectionChangedEventArgs e)
    {
        _skipped.Clear();
        await LoadAsync();
    }

    private async void OnReloadClick(object sender, RoutedEventArgs e) => await LoadAsync();

    private async Task LoadAsync(string? result = null, StatusKind kind = StatusKind.Ok)
    {
        await _loading.CancelAsync();
        var loading = new CancellationTokenSource();
        _loading = loading;
        _existing = null;
        ShowRows();
        ReloadButton.IsEnabled = Account is not null;
        if (Account is not { } account)
        {
            return;
        }

        ShowState(StatusKind.Neutral, "Ordner werden gelesen …");
        try
        {
            IReadOnlyList<MailFolder> existing = await _model.GetFoldersAsync(account, _folders, loading.Token);
            if (!loading.IsCancellationRequested)
            {
                _existing = existing;
                ShowRows();
                if (result is not null)
                {
                    ShowState(kind, result);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Another account was chosen or the window was closed.
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            _logger.LogError(ex, "The folders could not be compared.");
            if (!loading.IsCancellationRequested)
            {
                ShowState(StatusKind.Error, result is null ? ex.Message : $"{result} {ex.Message}");
            }
        }
    }

    private void OnFolderChecked(object sender, RoutedEventArgs e)
    {
        // Screen readers toggle without a click; the first event of a new row only repeats its state.
        if (_updating || sender is not CheckBox { DataContext: StructureRow row } box || box.IsChecked == !_skipped.Contains(row.Planned.Folder))
        {
            return;
        }

        // A subfolder needs its parents, and without a folder there are no subfolders.
        string folder = row.Planned.Folder;
        if (_skipped.Contains(folder))
        {
            _skipped.RemoveWhere(s => FolderStructure.IsInside(folder, s));
        }
        else
        {
            _skipped.UnionWith(_folders.Select(f => f.Folder).Where(f => FolderStructure.IsInside(f, folder)));
        }

        ShowRows();
    }

    private async void OnCreateClick(object sender, RoutedEventArgs e)
    {
        if (!Commit() || Account is not { } account || GetChosen() is not { Length: > 0 } chosen
            || !MessageDialog.Confirm(this, $"{Count(chosen.Length)} in „{account.Name}“ anlegen? Vorhandene Ordner und Mails werden nicht geändert.", Title, "Anlegen", "Abbrechen", StatusKind.Neutral))
        {
            return;
        }

        using var operation = new CancellationTokenSource();
        _operation = operation;
        ContentPanel.IsEnabled = false;
        CreateButton.IsEnabled = false;
        ShowState(StatusKind.Neutral, "Ordner werden angelegt …");
        string result;
        StatusKind kind = StatusKind.Warning;
        try
        {
            FolderCreation creation = await _model.CreateFoldersAsync(account, chosen, operation.Token);
            result = string.Join(' ', creation.Problems.Prepend($"{Count(creation.Created)} angelegt."));
            kind = creation.Problems.Count == 0 ? StatusKind.Ok : StatusKind.Warning;
        }
        catch (OperationCanceledException)
        {
            result = "Abgebrochen. Schon angelegte Ordner bleiben.";
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            _logger.LogError(ex, "The planned folders could not be created.");
            result = $"Nicht alle Ordner wurden angelegt: {ex.Message}";
            kind = StatusKind.Error;
        }
        finally
        {
            _operation = null;
            ContentPanel.IsEnabled = true;
        }

        if (account.Account is { } server && !_changed.Contains(server))
        {
            _changed.Add(server);
        }

        await LoadAsync(result, kind);
    }

    #endregion

    private PlannedFolder[] GetChosen() => _existing is null ? []
        : [.. FolderStructure.Compare(_folders, _existing).Folders.Where(m => m.Existing is null && !_skipped.Contains(m.Planned.Folder)).Select(m => m.Planned)];

    private void ShowRows()
    {
        StructureComparison? comparison = _existing is null ? null : FolderStructure.Compare(_folders, _existing);
        StructureRow[] rows = [.. _folders.Select((f, i) => new StructureRow(f, comparison?.Folders[i], !_skipped.Contains(f.Folder)))];
        _updating = true;
        FolderList.ItemsSource = rows;
        FolderList.SelectedItem = rows.FirstOrDefault(r => r.Planned.Folder == _selected);
        _updating = false;
        if (FolderList.SelectedItem is { } selected)
        {
            FolderList.ScrollIntoView(selected);
        }
        else
        {
            _selected = null;
        }

        EmptyText.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ExportButton.IsEnabled = rows.Length > 0;
        int missing = rows.Count(r => r.IsMissing);
        int chosen = rows.Count(r => r.IsMissing && r.IsChecked);
        CreateButton.IsEnabled = chosen > 0;
        SelectionText.Text = missing == 0 ? string.Empty : $"{Count(chosen)} zum Anlegen ausgewählt";
        ExtraPanel.Visibility = comparison is { Extra.Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
        ExtraLabel.Text = comparison is null ? string.Empty : $"Zusätzlich im Konto ({comparison.Extra.Count:N0})";
        ExtraList.ItemsSource = comparison?.Extra.Select(f => f.FullName).ToArray();
        if (comparison is not null)
        {
            ShowState(missing == 0 ? StatusKind.Ok : StatusKind.Warning, rows.Length == 0 ? "Die Struktur ist noch leer."
                : missing == 0 ? "Alle Ordner der Struktur sind vorhanden." : $"{rows.Length - missing:N0} von {rows.Length:N0} Ordnern vorhanden, {missing:N0} {(missing == 1 ? "fehlt" : "fehlen")}.");
        }

        ShowDetails();
    }

    private void ShowDetails()
    {
        PlannedFolder? folder = _folders.FirstOrDefault(f => f.Folder == _selected);
        EditPanel.IsEnabled = AddBelowButton.IsEnabled = RemoveButton.IsEnabled = folder is not null;
        if (folder is not null && folder == _shown)
        {
            // The user may be typing while the folders of a mailbox are loaded.
            return;
        }

        _shown = folder;
        NameBox.Text = folder?.Path[^1] ?? string.Empty;
        DescriptionBox.Text = folder?.Description ?? string.Empty;
        NameError.Visibility = Visibility.Collapsed;
    }

    private void ShowState(StatusKind kind, string text)
    {
        StatusAssist.SetKind(StateText, kind);
        StateText.Text = text;
    }

    private static string Count(int folders) => folders == 1 ? "1 Ordner" : $"{folders:N0} Ordner";

    private static bool IsExpected(Exception ex) => ex is MailException or ArchiveException or SqliteException or IOException or UnauthorizedAccessException or Win32Exception;
}
