using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using AnWaImapArchiver.Core;
using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Logging;
using AnWaImapArchiver.Core.Mail;
using AnWaImapArchiver.Core.Rules;
using AnWaImapArchiver.Core.Services;
using AnWaImapArchiver.Services;
using AnWaImapArchiver.ViewModels;

using AnWaSoft.Design.Wpf.Controls;
using AnWaSoft.Design.Wpf.Status;
using AnWaSoft.Design.Wpf.Theming;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace AnWaImapArchiver.Windows;

public partial class MainWindow : ChromeWindow
{
    private readonly MainViewModel _model;
    private readonly ISettingsService _settings;
    private readonly ILogFilePathProvider _logPaths;
    private readonly ThemeService _theme;
    private readonly IMailConnector _connector;
    private readonly ServerCleanup _cleanup;
    private readonly StructureStore _structure;
    private readonly RuleStore _rules;
    private readonly FilterStore _filters;
    private readonly IConfiguration _configuration;
    private readonly ILogger<MainWindow> _logger;
    private HelpWindow? _help;
    private bool _closing;

    public MainWindow(MainViewModel model, ISettingsService settings, ILogFilePathProvider logPaths, ThemeService theme, IMailConnector connector,
        ServerCleanup cleanup, StructureStore structure, RuleStore rules, FilterStore filters, IUserDataLocation userData, AttachmentFiles attachments, IConfiguration configuration, ILogger<MainWindow> logger)
    {
        _model = model;
        _settings = settings;
        _logPaths = logPaths;
        _theme = theme;
        _connector = connector;
        _cleanup = cleanup;
        _structure = structure;
        _rules = rules;
        _filters = filters;
        _configuration = configuration;
        _logger = logger;
        InitializeComponent();
        model.Browser.FolderFilter = settings.Load().FolderFilter ?? string.Empty;
        ShowFilters();
        DataContext = model;
        Subtitle = $"v{AppVersion.Current}";
        PaneLayout.Attach(this, settings, "Browser", AccountsColumn, FoldersColumn, MessagesColumn, ContentColumn);
        model.Browser.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(BrowserViewModel.SelectedFolder))
            {
                UpdateColumns();
            }
        };
        MailPane.Initialize(model.Browser, userData, attachments, logger);
        theme.EffectiveThemeChanged += OnEffectiveThemeChanged;
        Closed += (_, _) =>
        {
            theme.EffectiveThemeChanged -= OnEffectiveThemeChanged;
            SaveChoice(s => s.FolderFilter = model.Browser.FolderFilter);
            _ = model.Browser.CloseAsync();
            model.StopReadingMailboxes();
            attachments.Clear();
        };
        UpdateThemeButton();
        Loaded += async (_, _) => await _model.InitializeAsync();
    }

    /// <summary>A running operation is stopped at a safe point before the window closes.</summary>
    protected override async void OnClosing(CancelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (_model.IsBusy)
        {
            e.Cancel = true;
            if (!_closing && MessageDialog.Confirm(this, "Es läuft noch ein Vorgang. Soll er abgebrochen und das Programm beendet werden? Beim nächsten Lauf geht es an dieser Stelle weiter.",
                "Programm beenden", "Beenden", "Weiterlaufen lassen", StatusKind.Warning))
            {
                _closing = true;
                _model.Cancel();
                await _model.Running;
                await Dispatcher.InvokeAsync(Close);
            }
        }

        base.OnClosing(e);
    }

    #region Archive

    private async void OnArchiveFolderClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Archivordner wählen" };
        if (_model.ArchiveDirectory is { } current && Directory.Exists(current))
        {
            dialog.InitialDirectory = current;
        }

        if (dialog.ShowDialog(this) == true)
        {
            await _model.ChangeArchiveAsync(dialog.FolderName);
        }
    }

    /// <summary>Archives all folders of the selected account or of all accounts.</summary>
    private async void OnArchiveClick(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<MailAccount> accounts = _model.AccountsToArchive;
        string scope = (accounts.Count == 1 ? $"Alle Mails des Kontos „{accounts[0].Name}“" : $"Alle Mails von {accounts.Count:N0} Konten")
            + " in den Ordnern, die für das Archiv eingestellt sind";
        var window = ServerActionWindow.ForArchiving(this, scope, null);
        if (window.ShowDialog() == true)
        {
            await _model.ArchiveAsync(new ArchiveRequest(null, window.DeleteOnServer, window.DeleteEmptyFolders));
        }
    }

    private async void OnVerifyClick(object sender, RoutedEventArgs e) => await _model.VerifyAsync();

    private void OnCancelClick(object sender, RoutedEventArgs e) => _model.Cancel();

    private void OnHideBannerClick(object sender, RoutedEventArgs e) => _model.HideBanner();

    private async void OnCleanUpClick(object sender, RoutedEventArgs e)
    {
        if (_model.Archive is not { } archive || _model.SelectedAccount?.Account is not { } account)
        {
            return;
        }

        if (_model.ReadPassword(account) is not { } password)
        {
            MessageDialog.Show(this, "Für das Konto ist kein Passwort gespeichert.", "Server aufräumen", StatusKind.Warning);
            return;
        }

        var window = new CleanupWindow(_cleanup, archive, account, password, _logger) { Owner = this };
        window.ShowDialog();
        _model.SaveDeletion(account.Id, window.Deleted, window.DeletedBytes, !window.HasProblem);
        await _model.RefreshServerAsync();
    }

    #endregion

    #region Accounts

    private void OnAddAccountClick(object sender, RoutedEventArgs e) => EditAccount(null);

    private void OnEditAccountClick(object sender, RoutedEventArgs e) => EditAccount(_model.SelectedAccount?.Account);

    private void OnAccountDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (_model.CanEditAccount && e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(AccountList, source) is not null)
        {
            EditAccount(_model.SelectedAccount?.Account);
        }
    }

    private void EditAccount(MailAccount? account)
    {
        // The connection defaults of a new account come from appsettings.json.
        MailAccount template = _configuration.GetSection("NewAccount").Get<MailAccount>() ?? new MailAccount();
        var window = new AccountWindow(account, template, account is null ? null : _model.ReadPassword(account), _model.Accounts, _connector, _logger) { Owner = this };
        if (window.ShowDialog() == true && window.Result is { } result)
        {
            _model.SaveAccount(result, window.NewPassword);
        }
    }

    private void OnRemoveAccountClick(object sender, RoutedEventArgs e)
    {
        if (_model.SelectedAccount?.Account is { } account
            && MessageDialog.Confirm(this, $"Soll das Konto „{account.Name}“ mit seinem gespeicherten Passwort entfernt werden? Die archivierten Mails bleiben im Archiv und durchsuchbar.",
                "Konto entfernen", "Entfernen", "Abbrechen", StatusKind.Warning))
        {
            _model.RemoveAccount(account);
        }
    }

    #endregion

    #region Mail

    private void OnMailGridSizeChanged(object sender, SizeChangedEventArgs e) => UpdateColumns();

    /// <summary>The folder is only shown in a list of all folders, and the recipients where there is room for them.</summary>
    private void UpdateColumns()
    {
        bool all = _model.Browser.SelectedFolder is { IsAll: true };
        FolderColumn.Visibility = all ? Visibility.Visible : Visibility.Collapsed;
        RecipientsColumn.Visibility = MailGrid.ActualWidth >= (all ? 860 : 740) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnMailDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(MailGrid, source) is DataGridRow && _model.Browser.IsServer == false)
        {
            MailPane.OpenMessage();
        }
    }

    /// <summary>The space key selects or deselects the highlighted mails.</summary>
    private void OnMailKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space && MailGrid.SelectedItems.Count > 0)
        {
            MailRow[] rows = [.. MailGrid.SelectedItems.Cast<MailRow>()];
            _model.Browser.SelectRows(rows, !rows.All(r => r.IsChecked));
            e.Handled = true;
        }
    }

    /// <summary>As in other lists, a right click on a row that is not highlighted highlights only this row.</summary>
    private void OnMailRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(MailGrid, source) is DataGridRow { IsSelected: false } row)
        {
            MailGrid.SelectedItem = row.Item;
        }
    }

    /// <summary>The menu belongs to the highlighted rows; there is none on the headers and below the rows.</summary>
    private void OnListMenuOpening(object sender, ContextMenuEventArgs e)
    {
        // The position is negative when the menu was opened with the keyboard.
        bool onRow = e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement((ItemsControl)sender, source) is not null;
        bool highlighted = sender == MailGrid ? MailGrid.SelectedItems.Count > 0 : FolderList.SelectedItems.Count > 0;
        e.Handled = !highlighted || (e.CursorLeft >= 0 && !onRow);
    }

    private void OnSelectionMenuOpened(object sender, RoutedEventArgs e)
    {
        foreach (MenuItem item in ((ContextMenu)sender).Items.OfType<MenuItem>().Where(i => i.Tag is not null))
        {
            item.IsEnabled = _model.IsIdle && _model.Browser.HasSelection;
        }
    }

    private void OnMailSelectClick(object sender, RoutedEventArgs e) => _model.Browser.SelectRows([.. MailGrid.SelectedItems.Cast<MailRow>()], true);

    private void OnMailDeselectClick(object sender, RoutedEventArgs e) => _model.Browser.SelectRows([.. MailGrid.SelectedItems.Cast<MailRow>()], false);

    private void OnFolderSelectClick(object sender, RoutedEventArgs e) => SelectFolders(true);

    private void OnFolderSelectTreeClick(object sender, RoutedEventArgs e) => SelectFolders(true, withSubfolders: true);

    private void OnFolderDeselectClick(object sender, RoutedEventArgs e) => SelectFolders(false);

    private void SelectFolders(bool selected, bool withSubfolders = false) =>
        _model.Browser.SelectFolders([.. FolderList.SelectedItems.Cast<FolderItem>()], selected, withSubfolders);

    private async void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _model.Browser.IsServer)
        {
            e.Handled = true;
            await _model.Browser.SearchServerAsync();
        }
    }

    private async void OnSearchServerClick(object sender, RoutedEventArgs e) => await _model.Browser.SearchServerAsync();

    // The buttons are also checked by the binding, for example for an account that only exists in the archive; that must
    // not change what the user has chosen.
    private void OnShowServerChecked(object sender, RoutedEventArgs e)
    {
        if (_model.Browser is { IsServer: false, CanShowServer: true })
        {
            _model.Browser.ShowServer = true;
        }
    }

    private void OnShowArchiveChecked(object sender, RoutedEventArgs e)
    {
        if (_model.Browser.IsServer)
        {
            _model.Browser.ShowArchive = true;
        }
    }

    private void OnAdvancedLabelClick(object sender, MouseButtonEventArgs e) => _model.Browser.UsesAdvancedFilter = !_model.Browser.UsesAdvancedFilter;

    private void OnClearFiltersClick(object sender, RoutedEventArgs e) => _model.Browser.ClearFilters();

    /// <summary>Offers the saved filters and rules for the mail list; <paramref name="apply"/> is the ID of a filter to apply.</summary>
    private void ShowFilters(string? apply = null) => _model.Browser.SetFilters(_filters.LoadOrEmpty(), _rules.LoadOrEmpty(), apply);

    private void OnFiltersClick(object sender, RoutedEventArgs e)
    {
        const string title = "Filter";
        if (LoadPlans(title) is not { } plans)
        {
            return;
        }

        try
        {
            List<Rule> filters = _filters.Load(out string? problem);
            if (problem is not null)
            {
                MessageDialog.Show(this, problem, title, StatusKind.Warning);
            }

            string? chosen = filters.FirstOrDefault(f => _model.Browser.ChosenFilter.Id == BrowserViewModel.FilterId(f.Id))?.Id;
            var window = new RulesWindow(_model, _filters, filters, plans.Folders, _logger, chosen, plans.Rules) { Owner = this };
            window.ShowDialog();
            ShowFilters(window.AppliedFilter);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Without the saved filters, the next save would overwrite them.
            _logger.LogError(ex, "The filters could not be read.");
            MessageDialog.Show(this, $"Die Filter konnten nicht gelesen werden: {ex.Message}", title, StatusKind.Error);
        }
    }

    private async void OnReloadClick(object sender, RoutedEventArgs e)
    {
        if (_model.SelectedAccount is { IsAll: true })
        {
            _model.ReadMailboxes(_model.Accounts);
        }

        await _model.Browser.ReloadAsync();
    }

    private void OnStopLoadingClick(object sender, RoutedEventArgs e) => _model.Browser.StopLoading();

    private void OnClearSelectionClick(object sender, RoutedEventArgs e) => _model.Browser.ClearSelection();

    private async void OnArchiveSelectionClick(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<MailSelection> selection = _model.Browser.GetServerSelection();
        (int mails, long size, _, int folders) = _model.Browser.GetSelectionTotals();
        if (selection.Count == 0)
        {
            return;
        }

        var window = ServerActionWindow.ForArchiving(this, $"{Format.Mails(mails)} aus {FolderCount(folders)}, {Format.Size(size)}", size);
        if (window.ShowDialog() == true)
        {
            await _model.ArchiveAsync(new ArchiveRequest(selection, window.DeleteOnServer, window.DeleteEmptyFolders));
        }
    }

    private async void OnMoveSelectionClick(object sender, RoutedEventArgs e)
    {
        (int mails, long size, _, int folders) = _model.Browser.GetSelectionTotals();
        string scope = $"{Format.Mails(mails)} aus {FolderCount(folders)}, {Format.Size(size)}";
        if (!_model.Browser.IsServer)
        {
            await MoveInArchiveAsync(scope);
            return;
        }

        IReadOnlyList<MailSelection> selection = _model.Browser.GetServerSelection();
        if (selection.Count == 0 || _model.SelectedAccount?.Account is not { } account)
        {
            return;
        }

        AppSettings last = _settings.Load();
        var window = new MoveWindow(scope, archive: false, [.. _model.Accounts.Select(a => new MoveAccount(a.Name, a.Identity, a))], [.. selection.Select(s => new MoveSource(account.Identity, s))],
            _model.Browser.HasWholeFolders, last.LastServerTarget, last.TargetFilter, (target, cancellation) => _model.GetFoldersAsync(target.Account!, cancellation))
        { Owner = this };
        bool confirmed = window.ShowDialog() == true;
        SaveChoice(s => s.TargetFilter = window.FolderFilter);
        if (confirmed && window.TargetAccount?.Account is { } target)
        {
            SaveChoice(s => s.LastServerTarget = window.Target);
            await _model.MoveOnServerAsync(selection, target, window.TargetFolder, window.NewFolder, window.KeepFolders);
        }
    }

    private async Task MoveInArchiveAsync(string scope)
    {
        IReadOnlyList<ArchiveSelection> selection = _model.Browser.GetArchiveFolders();
        if (selection.Count == 0 || _model.Archive is not { } archive)
        {
            return;
        }

        AppSettings last = _settings.Load();
        var window = new MoveWindow(scope, archive: true, [.. _model.ArchiveAccounts.Select(a => new MoveAccount(a.Name, a.Identity, null))],
            [.. selection.Select(s => new MoveSource(s.Folder.AccountIdentity, new MailSelection(ArchiveMove.ToMailFolder(s.Folder), null, null, s.IsWholeFolder)))],
            _model.Browser.HasWholeFolders, last.LastArchiveTarget, last.TargetFilter, (target, cancellation) => Task.Run(() => ArchiveMove.GetTargets(archive, target.Identity, _structure.LoadOrEmpty()), cancellation))
        { Owner = this };
        bool confirmed = window.ShowDialog() == true;
        SaveChoice(s => s.TargetFilter = window.FolderFilter);
        if (confirmed && window.TargetAccount is { } target)
        {
            SaveChoice(s => s.LastArchiveTarget = window.Target);
            await _model.MoveInArchiveAsync(selection, new ArchiveTarget(new ArchivedAccount(target.Identity, target.Name), window.TargetFolder, window.NewFolder), window.KeepFolders);
        }
    }

    /// <summary>Keeps a filter or a target for the next time.</summary>
    private void SaveChoice(Action<AppSettings> change)
    {
        AppSettings settings = _settings.Load();
        change(settings);
        if (!_settings.Save(settings))
        {
            _logger.LogWarning("The last filter or target could not be saved.");
        }
    }

    private async void OnDeleteSelectionClick(object sender, RoutedEventArgs e)
    {
        (int mails, long size, int notArchived, int folders) = _model.Browser.GetSelectionTotals();
        if (!_model.Browser.IsServer)
        {
            IReadOnlyList<long> messages = _model.Browser.GetArchiveSelection();
            if (messages.Count > 0 && MessageDialog.Confirm(this,
                $"{Format.Mails(mails)} ({Format.Size(size)}) endgültig aus dem Archiv löschen? Das kann nicht rückgängig gemacht werden. Mails, die nicht mehr auf dem Server liegen, sind danach verloren.",
                "Aus dem Archiv löschen", "Endgültig löschen", "Abbrechen", StatusKind.Warning))
            {
                await _model.DeleteFromArchiveAsync(messages);
            }

            return;
        }

        IReadOnlyList<MailSelection> selection = _model.Browser.GetServerSelection();
        if (selection.Count == 0)
        {
            return;
        }

        string scope = $"{Format.Mails(mails)} aus {FolderCount(folders)}, {Format.Size(size)}"
            + (notArchived > 0 ? $"\nAchtung: {Format.Mails(notArchived)} davon {(notArchived == 1 ? "ist" : "sind")} nicht im Archiv und danach verloren." : string.Empty);
        var window = ServerActionWindow.ForDeletion(this, scope, size);
        if (window.ShowDialog() == true)
        {
            await _model.DeleteOnServerAsync(selection, window.DeleteEmptyFolders);
        }
    }

    private static string FolderCount(int count) => count == 1 ? "1 Ordner" : $"{count:N0} Ordnern";

    #endregion

    #region Thunderbird

    private async void OnStructureClick(object sender, RoutedEventArgs e)
    {
        if (LoadPlans("Ordnerstruktur") is { } plans)
        {
            var window = new StructureWindow(_model, _structure, _rules, plans.Folders, plans.Rules, _logger) { Owner = this };
            window.ShowDialog();
            ShowFilters();
            await _model.RefreshAfterChangesAsync([.. window.ChangedAccounts]);
        }
    }

    private async void OnRulesClick(object sender, RoutedEventArgs e)
    {
        if (LoadPlans("Regeln") is { } plans)
        {
            var window = new RulesWindow(_model, _rules, plans.Rules, plans.Folders, _logger) { Owner = this };
            window.ShowDialog();
            ShowFilters();
            await _model.RefreshAfterChangesAsync([.. window.ChangedAccounts]);
        }
    }

    /// <summary>The planned folders and the rules, or null when they could not be read.</summary>
    private (IReadOnlyList<PlannedFolder> Folders, List<Rule> Rules)? LoadPlans(string title)
    {
        try
        {
            IReadOnlyList<PlannedFolder> folders = _structure.Load(out string? structureProblem);
            List<Rule> rules = _rules.Load(out string? ruleProblem);
            foreach (string problem in new[] { structureProblem, ruleProblem }.OfType<string>())
            {
                MessageDialog.Show(this, problem, title, StatusKind.Warning);
            }

            return (folders, rules);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Without the saved data, the next save would overwrite them.
            _logger.LogError(ex, "The folder structure or the rules could not be read.");
            MessageDialog.Show(this, $"Ordnerstruktur und Regeln konnten nicht gelesen werden: {ex.Message}", title, StatusKind.Error);
            return null;
        }
    }

    private async void OnThunderbirdClick(object sender, RoutedEventArgs e)
    {
        const string title = "Thunderbird aufräumen";
        IReadOnlyList<ThunderbirdItem> items;
        try
        {
            items = await _model.GetThunderbirdAccountsAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "The Thunderbird profile could not be read.");
            MessageDialog.Show(this, $"Die Daten von Thunderbird konnten nicht gelesen werden: {ex.Message}", title, StatusKind.Error);
            return;
        }

        if (items.Count == 0)
        {
            MessageDialog.Show(this, "In Thunderbird wurde auf diesem PC kein IMAP-Konto gefunden.", title, StatusKind.Neutral);
            return;
        }

        var window = new ThunderbirdWindow(items) { Owner = this };
        if (window.ShowDialog() != true
            || (_model.IsThunderbirdOpen && !MessageDialog.Confirm(this, "Thunderbird ist geöffnet und muss für das Aufräumen beendet werden. Darf es jetzt geschlossen werden? Danach wird es wieder gestartet.",
                title, "Thunderbird schließen", "Abbrechen", StatusKind.Warning)))
        {
            return;
        }

        await _model.CleanThunderbirdAsync(window.Selected, window.RemoveSubscriptions, window.ResetCache);
    }

    #endregion

    #region Theme, guide and about

    private void OnThemeClick(object sender, RoutedEventArgs e)
    {
        ThemePreference next = ThemeService.Next(_theme.Preference);
        _theme.Apply(next);

        AppSettings settings = _settings.Load();
        settings.Theme = ThemeMapping.ToAppTheme(next);
        if (!_settings.Save(settings))
        {
            _logger.LogWarning("The theme could not be saved.");
        }

        UpdateThemeButton();
    }

    private void OnEffectiveThemeChanged(object? sender, bool dark) => UpdateThemeButton();

    private void UpdateThemeButton()
    {
        ThemeIcon.Kind = ThemeService.IconFor(_theme.Preference);
        ThemeButton.ToolTip = _theme.Preference switch
        {
            ThemePreference.Light => "Design: hell (klicken für dunkel)",
            ThemePreference.Dark => "Design: dunkel (klicken für System)",
            _ => $"Design: System, derzeit {(_theme.IsDark ? "dunkel" : "hell")} (klicken für hell)",
        };
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Key == Key.F1)
        {
            e.Handled = true;
            ShowHelp();
        }

        base.OnPreviewKeyDown(e);
    }

    private void OnHelpClick(object sender, RoutedEventArgs e) => ShowHelp();

    private void ShowHelp()
    {
        if (_help is null)
        {
            _help = new HelpWindow { Owner = this };
            _help.Closed += (_, _) => _help = null;
            _help.Show();
        }

        _help.Activate();
    }

    private void OnAboutClick(object sender, RoutedEventArgs e) => new AboutWindow(_settings, _logPaths) { Owner = this }.ShowDialog();

    #endregion
}
