using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

using AnWaImapArchiver.Core.Mail;
using AnWaImapArchiver.ViewModels;

using AnWaSoft.Design.Wpf.Controls;

using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace AnWaImapArchiver.Windows;

/// <summary>Creates or changes an account: connection, password and the folders to archive.</summary>
public partial class AccountWindow : ChromeWindow
{
    private static readonly int[] s_defaultPorts = [993, 143, 143];

    private readonly MailAccount _original;
    private readonly string? _savedPassword;
    private readonly IReadOnlyList<MailAccount> _others;
    private readonly IMailConnector _connector;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _closed = new();
    private readonly ObservableCollection<CheckedFolder> _folders = [];
    private bool _foldersLoaded;

    public AccountWindow(MailAccount? account, MailAccount template, string? savedPassword, IReadOnlyList<MailAccount> all, IMailConnector connector, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(all);
        _original = account ?? template;
        _savedPassword = savedPassword;
        _others = [.. all.Where(a => a.Id != _original.Id)];
        _connector = connector;
        _logger = logger;
        InitializeComponent();

        Title = account is null ? "Konto hinzufügen" : "Konto bearbeiten";
        NameBox.Text = _original.Name;
        HostBox.Text = _original.Host;
        SecurityBox.SelectedIndex = (int)_original.Security;
        PortBox.Text = _original.Port.ToString(CultureInfo.InvariantCulture);
        UserBox.Text = _original.UserName;
        VerifyBox.IsChecked = _original.VerifyCertificate;
        CaBox.Text = _original.CaCertificatePath ?? string.Empty;
        CertificateExpander.IsExpanded = !_original.VerifyCertificate || _original.CaCertificatePath is not null;
        if (savedPassword is not null)
        {
            MaterialDesignThemes.Wpf.HintAssist.SetHint(PasswordInput, "Passwort (gespeichert, leer lassen zum Behalten)");
        }

        FolderList.ItemsSource = _folders;
        FolderHint.Text = _original.ExcludedFolders is { } excluded
            ? $"{(excluded.Count == 0 ? "Alle Ordner werden" : $"Alle Ordner außer {string.Join(", ", excluded)} werden")} archiviert. Zum Ändern die Ordner laden."
            : "Ohne Auswahl werden alle Ordner außer Spam und Papierkorb archiviert.";
        UpdateWarning();
        Loaded += (_, _) => NameBox.Focus();
        Closed += (_, _) => _closed.Cancel();
    }

    /// <summary>The changed account after the dialog was confirmed.</summary>
    public MailAccount? Result { get; private set; }

    /// <summary>The entered password, or null to keep the saved one.</summary>
    public string? NewPassword => PasswordInput.Password.Length > 0 ? PasswordInput.Password : null;

    private MailAccount Current() => _original with
    {
        Name = NameBox.Text.Trim(),
        Host = HostBox.Text.Trim(),
        Port = int.TryParse(PortBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int port) ? port : 0,
        Security = (ConnectionSecurity)SecurityBox.SelectedIndex,
        UserName = UserBox.Text.Trim(),
        VerifyCertificate = VerifyBox.IsChecked == true,
        CaCertificatePath = CaBox.Text.Trim() is { Length: > 0 } ca ? ca : null,
        ExcludedFolders = _foldersLoaded ? [.. _folders.Where(f => !f.IsChecked).Select(f => f.Name)] : _original.ExcludedFolders,
    };

    /// <summary>The first problem of the input, or null.</summary>
    private string? Check(MailAccount account) =>
        account.Validate()
        ?? (NewPassword is null && _savedPassword is null ? "Bitte das Passwort eingeben." : null)
        ?? (_others.FirstOrDefault(a => a.Identity == account.Identity) is { } same ? $"Dieses Postfach ist bereits als „{same.Name}“ eingerichtet." : null);

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        MailAccount account = Current();
        if (Check(account) is { } problem)
        {
            ProblemText.Text = problem;
            return;
        }

        // The result of the last run belongs to the old mailbox.
        Result = account.Identity == _original.Identity ? account : account with { LastRun = null, LastRunOk = null, LastRunText = null };
        DialogResult = true;
    }

    private async void OnTestClick(object sender, RoutedEventArgs e)
    {
        MailAccount account = Current() with { Name = NameBox.Text.Trim() is { Length: > 0 } name ? name : "Test" };
        ProblemText.Text = Check(account) ?? string.Empty;
        if (ProblemText.Text.Length > 0)
        {
            return;
        }

        string password = NewPassword ?? _savedPassword!;
        TestButton.IsEnabled = false;
        TestProgress.Visibility = Visibility.Visible;
        FolderHint.Text = "Verbindung wird aufgebaut …";
        try
        {
            CancellationToken cancellation = _closed.Token;
            IReadOnlyList<MailFolder> folders = await Task.Run(async () =>
            {
                await using IMailConnection connection = await _connector.ConnectAsync(account, password, cancellation);
                return await connection.GetFoldersAsync(cancellation);
            }, cancellation);

            _folders.Clear();
            foreach (MailFolder folder in folders.Where(f => f.CanOpen))
            {
                _folders.Add(new CheckedFolder(folder.FullName, DetailOf(folder), FolderSelection.IsArchived(account, folder)));
            }

            _foldersLoaded = true;
            FolderHint.Text = $"Verbindung erfolgreich, {_folders.Count} Ordner. Angehakte Ordner werden archiviert; neue Ordner kommen automatisch dazu.";
        }
        catch (OperationCanceledException)
        {
            // The dialog was closed.
        }
        catch (MailException ex)
        {
            _logger.LogWarning(ex, "The connection test failed.");
            FolderHint.Text = "Die Ordner konnten nicht geladen werden.";
            ProblemText.Text = ex.Message;
        }
        finally
        {
            TestButton.IsEnabled = true;
            TestProgress.Visibility = Visibility.Collapsed;
        }
    }

    private static string DetailOf(MailFolder folder)
    {
        string detail = folder.Role switch
        {
            FolderRole.Junk => "Spam",
            FolderRole.Trash => "Papierkorb",
            FolderRole.All => "enthält alle Mails, auch die der anderen Ordner",
            _ => string.Empty,
        };
        return folder.FullName.Contains(detail, StringComparison.CurrentCultureIgnoreCase) ? string.Empty : detail;
    }

    private void OnSecurityChanged(object sender, SelectionChangedEventArgs e)
    {
        // The port follows the encryption as long as it is one of the usual ports.
        if (IsLoaded && s_defaultPorts.Any(p => PortBox.Text.Trim() == p.ToString(CultureInfo.InvariantCulture)))
        {
            PortBox.Text = s_defaultPorts[SecurityBox.SelectedIndex].ToString(CultureInfo.InvariantCulture);
        }

        UpdateWarning();
    }

    private void OnVerifyChanged(object sender, RoutedEventArgs e) => UpdateWarning();

    private void UpdateWarning()
    {
        string? warning = SecurityBox.SelectedIndex == (int)ConnectionSecurity.None ? "Ohne Verschlüsselung werden Passwort und Mails im Klartext übertragen."
            : VerifyBox.IsChecked != true ? "Ohne Prüfung des Zertifikats ist nicht sicher, dass die Verbindung zum richtigen Server führt."
            : null;
        SecurityWarningText.Text = warning ?? string.Empty;
        SecurityWarning.Visibility = warning is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnBrowseCaClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "CA-Zertifikat wählen", Filter = "Zertifikate|*.pem;*.crt;*.cer|Alle Dateien|*.*" };
        if (dialog.ShowDialog(this) == true)
        {
            CaBox.Text = dialog.FileName;
        }
    }
}
