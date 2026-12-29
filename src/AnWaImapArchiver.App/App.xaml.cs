using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Markup;

using AnWaImapArchiver.Core;
using AnWaImapArchiver.Core.Archive;
using AnWaImapArchiver.Core.Logging;
using AnWaImapArchiver.Core.Mail;
using AnWaImapArchiver.Core.Rules;
using AnWaImapArchiver.Core.Services;
using AnWaImapArchiver.Core.Thunderbird;
using AnWaImapArchiver.Help;
using AnWaImapArchiver.Services;
using AnWaImapArchiver.ViewModels;
using AnWaImapArchiver.Windows;

using AnWaSoft.Design.Wpf.Controls;
using AnWaSoft.Design.Wpf.Theming;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AnWaImapArchiver;

public partial class App : Application
{
    private IHost? _host;
    private Mutex? _instance;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        HostApplicationBuilder builder = Host.CreateApplicationBuilder();

        // Application defaults from appsettings.json next to the executable; it is never written at runtime.
        builder.Configuration
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
            .AddEnvironmentVariables();

        var jsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };

        // Logging: structured JSONL files in %LOCALAPPDATA%\AnWa-IMAP-Archiver\logs
        builder.Logging.ClearProviders();
        builder.Logging.AddConfiguration(builder.Configuration.GetSection("Logging"));
        builder.Logging.AddDebug();
        builder.Services.AddSingleton(jsonOptions);
        builder.Services.AddSingleton<ILogFilePathProvider, LogFilePathProvider>();
        builder.Services.AddSingleton<ILoggerProvider, JsonFileLoggerProvider>();

        builder.Services.AddSingleton<IUserDataLocation, UserDataLocation>();
        builder.Services.AddSingleton<ISettingsService, SettingsService>();
        builder.Services.AddSingleton<ICredentialStore, WindowsCredentialStore>();
        builder.Services.AddSingleton<AccountStore>();
        builder.Services.AddSingleton<StructureStore>();
        builder.Services.AddSingleton<IMailConnector, ImapConnector>();
        builder.Services.AddSingleton<ServerDeletion>();
        builder.Services.AddSingleton<ServerMove>();
        builder.Services.AddSingleton<ArchiveRunner>();
        builder.Services.AddSingleton<ArchiveMaintenance>();
        builder.Services.AddSingleton<ArchiveMove>();
        builder.Services.AddSingleton<ServerCleanup>();
        builder.Services.AddSingleton<ServerFlags>();
        builder.Services.AddSingleton<RuleStore>();
        builder.Services.AddSingleton<FilterStore>();
        builder.Services.AddSingleton<RulePlanner>();
        builder.Services.AddSingleton<RuleRunner>();
        // Another data folder of Thunderbird can be configured, for example for a portable version or for tests.
        builder.Services.AddSingleton(new ThunderbirdCache(builder.Configuration["ThunderbirdDirectory"] is { Length: > 0 } directory ? directory : ThunderbirdCache.DefaultRoot));
        builder.Services.AddSingleton<ThemeService>();
        builder.Services.AddSingleton<AttachmentFiles>();
        builder.Services.AddSingleton<BrowserViewModel>();
        builder.Services.AddSingleton<MainViewModel>();
        builder.Services.AddTransient<MainWindow>();

        _host = builder.Build();
        _host.Services.GetRequiredService<AttachmentFiles>().Clear();

        // The user interface is German only; numbers and dates use de-DE, before any window.
        AppSettings settings = _host.Services.GetRequiredService<ISettingsService>().Load();
        CultureInfo culture = CultureInfo.GetCultureInfo("de-DE");
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        Thread.CurrentThread.CurrentCulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(culture.IetfLanguageTag)));

        // Apply the saved theme before the first window is shown.
        _host.Services.GetRequiredService<ThemeService>().Apply(ThemeMapping.ToPreference(settings.Theme));

        if (!ClaimSingleInstance(_host.Services.GetRequiredService<IUserDataLocation>()))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            MessageDialog.Show(null, "AnWa-IMAP-Archiver läuft bereits.", AppInfo.Product);
            Shutdown();
            return;
        }

        _host.Services.GetRequiredService<ILogger<App>>().LogInformation("AnWa-IMAP-Archiver started. Version {Version}", AppVersion.Current);

        HelpContext.Register();
        MainWindow = _host.Services.GetRequiredService<MainWindow>();
        // The window brings itself to the front once, also when another process (for example the setup) started it.
        MainWindow.Topmost = true;
        MainWindow.ContentRendered += OnFirstRendered;
        MainWindow.Show();
    }

    private static void OnFirstRendered(object? sender, EventArgs e)
    {
        var window = (Window)sender!;
        window.ContentRendered -= OnFirstRendered;
        window.Activate();
        window.Topmost = false;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _host?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }

    /// <summary>Two instances with the same data folder would archive the same mails at the same time.</summary>
    private bool ClaimSingleInstance(IUserDataLocation location)
    {
        string key = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(location.DirectoryPath.ToUpperInvariant())))[..16];
        _instance = new Mutex(false, $@"Local\{AppInfo.Product}-{key}", out bool isNew);
        return isNew;
    }
}
