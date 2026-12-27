using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using AnWaImapArchiver.Core;
using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Logging;
using AnWaImapArchiver.Core.Mail;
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
    private readonly IConfiguration _configuration;
    private readonly ILogger<MainWindow> _logger;
    private bool _closing;

    public MainWindow(MainViewModel model, ISettingsService settings, ILogFilePathProvider logPaths, ThemeService theme, IMailConnector connector,
        ServerCleanup cleanup, IConfiguration configuration, ILogger<MainWindow> logger)
    {
        _model = model;
        _settings = settings;
        _logPaths = logPaths;
        _theme = theme;
        _connector = connector;
        _cleanup = cleanup;
        _configuration = configuration;
        _logger = logger;
        InitializeComponent();
        DataContext = model;
        Subtitle = $"v{AppVersion.Current}";
        PaneLayout.Attach(this, settings, "Main", AccountsColumn, MessagesColumn, ContentColumn);
        theme.EffectiveThemeChanged += OnEffectiveThemeChanged;
        Closed += (_, _) => theme.EffectiveThemeChanged -= OnEffectiveThemeChanged;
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

    private async void OnArchiveClick(object sender, RoutedEventArgs e) => await _model.ArchiveAsync();

    private async void OnVerifyClick(object sender, RoutedEventArgs e) => await _model.VerifyAsync();

    private void OnCancelClick(object sender, RoutedEventArgs e) => _model.Cancel();

    private void OnHideBannerClick(object sender, RoutedEventArgs e) => _model.HideBanner();

    private void OnCleanUpClick(object sender, RoutedEventArgs e)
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

        new CleanupWindow(_cleanup, archive, account, password, _logger) { Owner = this }.ShowDialog();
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

    private void OnMessageDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(MessageList, source) is not null)
        {
            OpenMessage();
        }
    }

    private void OnOpenMessageClick(object sender, RoutedEventArgs e) => OpenMessage();

    private void OpenMessage()
    {
        if (SelectedFile() is { } path)
        {
            Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
    }

    private void OnShowFileClick(object sender, RoutedEventArgs e)
    {
        if (SelectedFile() is { } path)
        {
            Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\""));
        }
    }

    private void OnSaveAttachmentClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: MessageAttachment attachment } || SelectedFile() is not { } path)
        {
            return;
        }

        string name = string.Join('_', attachment.FileName.Split(Path.GetInvalidFileNameChars()));
        var dialog = new SaveFileDialog { Title = "Anhang speichern", FileName = name, Filter = "Alle Dateien|*.*" };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            MessageContent.SaveAttachment(path, attachment.Index, dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "An attachment could not be saved.");
            MessageDialog.Show(this, ex.Message, "Anhang speichern", StatusKind.Error);
        }
    }

    private string? SelectedFile()
    {
        if (_model.Archive is not { } archive || _model.SelectedMessage is not { } item)
        {
            return null;
        }

        string path = archive.Layout.FullPath(item.Message.Path);
        if (File.Exists(path))
        {
            return path;
        }

        MessageDialog.Show(this, "Die Datei dieser Mail ist nicht erreichbar.", AppInfo.Product, StatusKind.Error);
        return null;
    }

    private void Start(ProcessStartInfo info)
    {
        try
        {
            using Process? process = Process.Start(info);
        }
        catch (Win32Exception ex)
        {
            _logger.LogError(ex, "A file could not be opened.");
            MessageDialog.Show(this, "Die Datei konnte nicht geöffnet werden. Ist ein Programm für EML-Dateien eingerichtet?", AppInfo.Product, StatusKind.Error);
        }
    }

    #endregion

    #region Theme and about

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

    private void OnAboutClick(object sender, RoutedEventArgs e) => new AboutWindow(_settings, _logPaths) { Owner = this }.ShowDialog();

    #endregion
}
