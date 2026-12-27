using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;

using AnWaImapArchiver.Core;
using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Services;
using AnWaImapArchiver.Services;
using AnWaImapArchiver.ViewModels;

using AnWaSoft.Design.Wpf.Controls;
using AnWaSoft.Design.Wpf.Status;

using Microsoft.Extensions.Logging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;

namespace AnWaImapArchiver.Controls;

/// <summary>
/// Reading pane. HTML mails are untrusted: scripts are off, every request is answered from the mail itself or blocked,
/// and links open in the default browser. Pictures from the internet are loaded only when the user asks for them.
/// </summary>
public partial class MailView : UserControl
{
    private BrowserViewModel? _model;
    private IUserDataLocation? _location;
    private AttachmentFiles? _files;
    private ILogger? _logger;
    private MailDocument? _document;
    private Task<bool>? _viewerReady;
    private bool _loadRemote;
    private string _address = string.Empty;
    private int _number;

    public MailView() => InitializeComponent();

    public void Initialize(BrowserViewModel model, IUserDataLocation location, AttachmentFiles files, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(model);
        _model = model;
        _location = location;
        _files = files;
        _logger = logger;
        DataContext = model;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(BrowserViewModel.Document))
            {
                Show(model.Document);
            }
        };
    }

    private void Show(MailDocument? document)
    {
        _document = document;
        _loadRemote = false;
        DocumentPanel.Visibility = document is null ? Visibility.Collapsed : Visibility.Visible;
        HintText.Visibility = document is null ? Visibility.Visible : Visibility.Collapsed;
        if (document is null)
        {
            Viewer.Visibility = Visibility.Collapsed;
            return;
        }

        MessageContent content = document.Content;
        SubjectText.Text = content.Subject.Length == 0 ? "(ohne Betreff)" : content.Subject;
        SenderText.Text = content.Sender;
        RecipientsText.Text = content.Recipients;
        RecipientsText.ToolTip = content.Recipients.Length == 0 ? null : content.Recipients;
        DateText.Text = (content.Date?.LocalDateTime ?? _model!.Selected?.Date)?.ToString("dddd, dd.MM.yyyy HH:mm", System.Globalization.CultureInfo.CurrentCulture) ?? string.Empty;
        AttachmentList.ItemsSource = content.Attachments;
        AttachmentPanel.Visibility = content.Attachments.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        SaveAllButton.Visibility = content.Attachments.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        bool archived = _model!.Selected?.ArchivePath is not null;
        OpenButton.Visibility = ShowButton.Visibility = archived ? Visibility.Visible : Visibility.Collapsed;
        SaveButton.Visibility = archived ? Visibility.Collapsed : Visibility.Visible;
        PlainBox.Visibility = document.Html is null ? Visibility.Collapsed : Visibility.Visible;
        BodyBox.Text = content.Body;
        BodyBox.ScrollToHome();
        _ = ShowBodyAsync();
    }

    private async Task ShowBodyAsync()
    {
        MailDocument document = _document!;
        bool html = document.Html is not null && PlainBox.IsChecked != true;
        RemotePanel.Visibility = html && document.HasRemoteContent && !_loadRemote ? Visibility.Visible : Visibility.Collapsed;
        if (html)
        {
            // The control creates its window only while it is visible.
            Viewer.Visibility = Visibility.Visible;
            BodyBox.Visibility = Visibility.Collapsed;
            if (await (_viewerReady ??= PrepareViewerAsync()))
            {
                if (ReferenceEquals(document, _document) && PlainBox.IsChecked != true)
                {
                    _address = $"{MailDocument.Host}{++_number}/";
                    Viewer.CoreWebView2.Navigate(_address);
                }

                return;
            }

            // Without WebView2 every mail is shown as text.
            _viewerReady = null;
            RemotePanel.Visibility = Visibility.Collapsed;
        }

        Viewer.Visibility = Visibility.Collapsed;
        BodyBox.Visibility = Visibility.Visible;
    }

    private async Task<bool> PrepareViewerAsync()
    {
        try
        {
            CoreWebView2Environment environment = await WebViewSupport.GetEnvironmentAsync(_location!);

            // Private mode: nothing of a mail stays in a browser cache.
            CoreWebView2ControllerOptions options = environment.CreateCoreWebView2ControllerOptions();
            options.IsInPrivateModeEnabled = true;
            await Viewer.EnsureCoreWebView2Async(environment, options);
            CoreWebView2 core = Viewer.CoreWebView2;
            core.Settings.IsScriptEnabled = false;
            core.Settings.IsWebMessageEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsReputationCheckingRequired = false;
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += OnResourceRequested;
            core.NavigationStarting += (_, e) =>
            {
                if (e.Uri != _address && !e.Uri.StartsWith(_address + "#", StringComparison.Ordinal))
                {
                    e.Cancel = true;
                    OpenLink(e.Uri, e.IsUserInitiated);
                }
            };
            core.FrameNavigationStarting += (_, e) => e.Cancel = true;
            core.DownloadStarting += (_, e) => e.Cancel = true;
            core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                OpenLink(e.Uri, e.IsUserInitiated);
            };
            return true;
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or COMException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            _logger!.LogError(ex, "The HTML view is not available.");
            WebViewSupport.ResetEnvironment();
            return false;
        }
    }

    private void OnResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        CoreWebView2Environment environment = Viewer.CoreWebView2.Environment;
        string uri = e.Request.Uri;
        if (_document is { Html: { } html } document && uri == _address)
        {
            string pictures = _loadRemote ? " https: http:" : string.Empty;
            string headers = "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-DNS-Prefetch-Control: off\r\n"
                + $"Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; img-src data: {MailDocument.Host}{pictures}; form-action 'none'; base-uri 'none'";
            e.Response = environment.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(html)), 200, "OK", headers);
        }
        else if (uri.StartsWith(MailDocument.PartPrefix, StringComparison.OrdinalIgnoreCase)
            && _document?.InlineParts.GetValueOrDefault(Uri.UnescapeDataString(uri[MailDocument.PartPrefix.Length..])) is { } part
            && part.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
        {
            e.Response = environment.CreateWebResourceResponse(new MemoryStream(part.Data), 200, "OK", $"Content-Type: {part.ContentType}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
        }
        else if (!_loadRemote || e.ResourceContext != CoreWebView2WebResourceContext.Image || uri.StartsWith(MailDocument.Host, StringComparison.OrdinalIgnoreCase))
        {
            e.Response = environment.CreateWebResourceResponse(null, 403, "Blocked", string.Empty);
        }
    }

    private void OpenLink(string uri, bool userInitiated)
    {
        if (!userInitiated)
        {
            return;
        }

        try
        {
            WebViewSupport.OpenExternal(uri);
        }
        catch (Win32Exception ex)
        {
            _logger!.LogError(ex, "A link could not be opened.");
        }
    }

    private void OnPlainClick(object sender, RoutedEventArgs e) => _ = ShowBodyAsync();

    private void OnLoadRemoteClick(object sender, RoutedEventArgs e)
    {
        _loadRemote = true;
        _ = ShowBodyAsync();
    }

    #region Files

    /// <summary>Opens the selected archived mail in the mail program.</summary>
    public void OpenMessage()
    {
        if (ArchivedFile() is { } path)
        {
            Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
    }

    private void OnOpenMessageClick(object sender, RoutedEventArgs e) => OpenMessage();

    private void OnShowFileClick(object sender, RoutedEventArgs e)
    {
        if (ArchivedFile() is { } path)
        {
            Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\""));
        }
    }

    private void OnSaveMessageClick(object sender, RoutedEventArgs e)
    {
        if (_document is not { } document)
        {
            return;
        }

        string name = AttachmentFiles.SafeName(document.Content.Subject.Length == 0 ? "Mail" : document.Content.Subject);
        var dialog = new SaveFileDialog { Title = "Mail speichern", FileName = name[..Math.Min(name.Length, 100)] + ".eml", DefaultExt = ".eml", Filter = "E-Mail|*.eml" };
        if (dialog.ShowDialog(Owner) == true)
        {
            Try(() => File.WriteAllBytes(dialog.FileName, document.Raw), "Mail speichern");
        }
    }

    private void OnOpenAttachmentClick(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: MessageAttachment attachment } || _document is not { } document)
        {
            return;
        }

        if (!AttachmentFiles.CanOpen(attachment.FileName))
        {
            Save(document, attachment);
            return;
        }

        Try(() => Start(new ProcessStartInfo(_files!.Extract(document.Raw, attachment)) { UseShellExecute = true }), "Anhang öffnen");
    }

    private void OnSaveAttachmentClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MessageAttachment attachment } && _document is { } document)
        {
            Save(document, attachment);
        }
    }

    private void Save(MailDocument document, MessageAttachment attachment)
    {
        var dialog = new SaveFileDialog { Title = "Anhang speichern", FileName = AttachmentFiles.SafeName(attachment.FileName), Filter = "Alle Dateien|*.*" };
        if (dialog.ShowDialog(Owner) == true)
        {
            Try(() => MessageContent.SaveAttachment(document.Raw, attachment.Index, dialog.FileName), "Anhang speichern");
        }
    }

    private void OnSaveAllClick(object sender, RoutedEventArgs e)
    {
        if (_document is not { } document)
        {
            return;
        }

        var dialog = new OpenFolderDialog { Title = "Ordner für die Anhänge wählen" };
        if (dialog.ShowDialog(Owner) == true)
        {
            Try(() =>
            {
                foreach (MessageAttachment attachment in document.Content.Attachments)
                {
                    MessageContent.SaveAttachment(document.Raw, attachment.Index, FreePath(dialog.FolderName, AttachmentFiles.SafeName(attachment.FileName)));
                }
            }, "Anhänge speichern");
        }
    }

    /// <summary>A path that does not exist yet, so that no file is overwritten.</summary>
    private static string FreePath(string folder, string name)
    {
        string path = Path.Combine(folder, name);
        for (int i = 2; File.Exists(path); i++)
        {
            path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}");
        }

        return path;
    }

    private string? ArchivedFile()
    {
        if (_model?.SelectedFile is not { } path)
        {
            return null;
        }

        if (File.Exists(path))
        {
            return path;
        }

        MessageDialog.Show(Owner, "Die Datei dieser Mail ist nicht erreichbar.", AppInfo.Product, StatusKind.Error);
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
            _logger!.LogError(ex, "A file could not be opened.");
            MessageDialog.Show(Owner, "Die Datei konnte nicht geöffnet werden. Ist ein Programm für diesen Dateityp eingerichtet?", AppInfo.Product, StatusKind.Error);
        }
    }

    private void Try(Action action, string title)
    {
        try
        {
            action();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger!.LogError(ex, "A file could not be written.");
            MessageDialog.Show(Owner, ex.Message, title, StatusKind.Error);
        }
    }

    private Window Owner => Window.GetWindow(this)!;

    #endregion
}
