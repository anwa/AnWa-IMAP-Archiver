using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Mail;
using AnWaImapArchiver.ViewModels;

using AnWaSoft.Design.Wpf.Controls;
using AnWaSoft.Design.Wpf.Status;

using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace AnWaImapArchiver.Windows;

/// <summary>Deletes old archived mails on the server: options, preview, confirmation, result.</summary>
public partial class CleanupWindow : ChromeWindow
{
    private readonly ServerCleanup _cleanup;
    private readonly MailArchive _archive;
    private readonly MailAccount _account;
    private readonly string _password;
    private readonly ILogger _logger;
    private CleanupPlan? _plan;
    private List<CheckedFolder> _folders = [];
    private CancellationTokenSource? _operation;

    public CleanupWindow(ServerCleanup cleanup, MailArchive archive, MailAccount account, string password, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(account);
        _cleanup = cleanup;
        _archive = archive;
        _account = account;
        _password = password;
        _logger = logger;
        InitializeComponent();
        Subtitle = account.Name;
        IntroText.Text = $"Löscht alte Mails des Kontos „{account.Name}“ vom Server. Es werden nur Mails gelöscht, deren Kopie im Archiv vorhanden und unverändert ist. Die Mails bleiben im Archiv.";
        AgeBox.ItemsSource = new Age[] { new("3 Monaten", 3), new("6 Monaten", 6), new("1 Jahr", 12), new("2 Jahren", 24), new("3 Jahren", 36), new("5 Jahren", 60), new("10 Jahren", 120) };
        AgeBox.SelectedIndex = 3;
    }

    private sealed record Age(string Text, int Months);

    protected override void OnClosing(CancelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (_operation is not null)
        {
            // The window stays until the operation has stopped and shows how many mails were deleted.
            _operation.Cancel();
            e.Cancel = true;
        }

        base.OnClosing(e);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        if (_operation is null)
        {
            Close();
        }
        else
        {
            _operation.Cancel();
        }
    }

    /// <summary>What was deleted on the server while the window was open.</summary>
    public int Deleted { get; private set; }

    public long DeletedBytes { get; private set; }

    /// <summary>True when the last deletion ended with an error.</summary>
    public bool HasProblem { get; private set; }

    /// <summary>A preview is only valid for the options it was made with.</summary>
    private void OnOptionChanged(object sender, RoutedEventArgs e)
    {
        if (_plan is not null)
        {
            ShowPlan(null);
            ShowState(StatusKind.Neutral, "Die Auswahl wurde geändert. Bitte die Vorschau neu laden.");
        }
    }

    private async void OnPreviewClick(object sender, RoutedEventArgs e)
    {
        var options = new CleanupOptions(DateTimeOffset.Now.AddMonths(-((Age)AgeBox.SelectedItem).Months), FlaggedBox.IsChecked == true, UnreadBox.IsChecked == true);
        ShowPlan(null);
        await RunAsync(async (progress, cancellation) =>
        {
            CleanupPlan plan = await Task.Run(() => _cleanup.PlanAsync(_archive, _account, _password, options, progress, cancellation), cancellation);
            ShowPlan(plan);
            var kept = new List<string>();
            AddKept(kept, plan.KeptFlagged, "markiert");
            AddKept(kept, plan.KeptUnread, "ungelesen");
            AddKept(kept, plan.NotArchived, "nicht archiviert oder nicht eindeutig zuzuordnen");
            ShowState(StatusKind.Neutral, (plan.Candidates.Count == 0 ? "Es gibt keine Mails, die gelöscht werden können." : $"{Format.Mails(plan.Candidates.Count)} können gelöscht werden.")
                + (kept.Count == 0 ? string.Empty : $" Ältere Mails, die bleiben: {string.Join(", ", kept)}."));
        });
    }

    private async void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (_plan is null)
        {
            return;
        }

        CleanupPlan plan = _plan with { Candidates = Selected() };
        if (!MessageDialog.Confirm(this,
            $"{Format.Mails(plan.Candidates.Count)} ({Format.Size(plan.Candidates.Sum(c => c.Message.Size))}) des Kontos „{_account.Name}“ werden endgültig vom Server gelöscht. Das lässt sich nicht rückgängig machen; die Mails sind danach nur noch im Archiv.",
            "Vom Server löschen", "Endgültig löschen", "Abbrechen", StatusKind.Warning))
        {
            return;
        }

        ShowPlan(null);
        await RunAsync(async (progress, cancellation) =>
        {
            CleanupResult result = await Task.Run(() => _cleanup.ExecuteAsync(_archive, _account, _password, plan, progress, cancellation), CancellationToken.None);
            Deleted += result.Deleted;
            DeletedBytes += result.Bytes;
            HasProblem = result.Problem is not null;
            string text = $"{Format.Mails(result.Deleted)} vom Server gelöscht" + (result.Bytes > 0 ? $", {Format.Size(result.Bytes)} eingespart." : ".");
            if (result.Problem is not null)
            {
                ShowState(StatusKind.Error, $"{text} Danach ist ein Fehler aufgetreten: {result.Problem}");
            }
            else if (result.Cancelled)
            {
                ShowState(StatusKind.Warning, $"{text} Der Vorgang wurde abgebrochen.");
            }
            else if (result.Skipped > 0)
            {
                ShowState(StatusKind.Warning, $"{text} {Format.Mails(result.Skipped)} blieben auf dem Server, weil sie sich seit der Vorschau geändert haben oder ihre Datei im Archiv fehlt oder beschädigt ist. Bitte das Archiv prüfen.");
            }
            else
            {
                ShowState(StatusKind.Ok, text);
            }
        });
    }

    private async Task RunAsync(Func<IProgress<ArchiveProgress>, CancellationToken, Task> work)
    {
        using var operation = new CancellationTokenSource();
        _operation = operation;
        OptionsPanel.IsEnabled = false;
        CloseButton.Content = "Abbrechen";
        WorkProgress.IsIndeterminate = true;
        WorkProgress.Visibility = Visibility.Visible;
        ShowState(StatusKind.Neutral, "Verbindung wird aufgebaut …");
        try
        {
            await work(new Progress<ArchiveProgress>(p =>
            {
                if (_operation is not null)
                {
                    WorkProgress.IsIndeterminate = p.Total == 0;
                    WorkProgress.Value = p.Total == 0 ? 0 : 100.0 * p.Done / p.Total;
                    StateText.Text = $"Ordner {p.FolderNumber} von {p.FolderCount}: {p.Folder} – {p.Done:N0} von {p.Total:N0} Mails";
                }
            }), operation.Token);
        }
        catch (OperationCanceledException)
        {
            ShowState(StatusKind.Neutral, "Abgebrochen. Auf dem Server wurde nichts geändert.");
        }
        catch (Exception ex) when (ex is MailException or ArchiveException or IOException or UnauthorizedAccessException or SqliteException)
        {
            _logger.LogError(ex, "The clean-up failed.");
            ShowState(StatusKind.Error, ex.Message);
        }
        finally
        {
            _operation = null;
            OptionsPanel.IsEnabled = true;
            CloseButton.Content = "Schließen";
            WorkProgress.Visibility = Visibility.Collapsed;
        }
    }

    private void ShowPlan(CleanupPlan? plan)
    {
        _plan = plan;
        _folders = plan is null ? [] : [.. plan.Candidates.GroupBy(c => c.Folder).Select(g => new CheckedFolder(g.Key, $"{Format.Mails(g.Count())}, {Format.Size(g.Sum(c => c.Message.Size))}", true))];
        FolderList.ItemsSource = _folders;
        FolderList.SelectedIndex = _folders.Count > 0 ? 0 : -1;
        PreviewGrid.Visibility = _folders.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateSelection();
    }

    private List<CleanupCandidate> Selected()
    {
        HashSet<string> folders = [.. _folders.Where(f => f.IsChecked).Select(f => f.Name)];
        return _plan is null ? [] : [.. _plan.Candidates.Where(c => folders.Contains(c.Folder))];
    }

    private void UpdateSelection()
    {
        List<CleanupCandidate> selected = Selected();
        SelectionText.Text = _folders.Count == 0 ? string.Empty : $"{Format.Mails(selected.Count)} ausgewählt – spart {Format.Size(selected.Sum(c => c.Message.Size))} auf dem Server";
        DeleteButton.IsEnabled = selected.Count > 0;
    }

    private void OnFolderChecked(object sender, RoutedEventArgs e) => UpdateSelection();

    private void OnFolderSelected(object sender, SelectionChangedEventArgs e) =>
        MailGrid.ItemsSource = FolderList.SelectedItem is CheckedFolder folder ? _plan?.Candidates.Where(c => c.Folder == folder.Name).ToList() : null;

    private void ShowState(StatusKind kind, string text)
    {
        StatusAssist.SetKind(StateText, kind);
        StateText.Text = text;
    }

    private static void AddKept(List<string> texts, int count, string reason)
    {
        if (count > 0)
        {
            texts.Add($"{count:N0} {reason}");
        }
    }
}
