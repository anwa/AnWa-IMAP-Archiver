using System.Text.Json;

using AnWaImapArchiver.Core.Mail;

using Microsoft.Extensions.Logging;

namespace AnWaImapArchiver.Core.Services;

/// <summary>Theme of the application windows.</summary>
public enum AppTheme
{
    /// <summary>Follows the Windows app theme, also when it changes while the application runs.</summary>
    System,

    Light,

    Dark,
}

/// <summary>User settings, stored in <c>settings.json</c> in the per-user data folder.</summary>
public sealed class AppSettings
{
    /// <summary>Theme of the windows.</summary>
    public AppTheme Theme { get; set; } = AppTheme.System;

    /// <summary>Widths of the resizable panes in device-independent pixels, by pane name.</summary>
    public Dictionary<string, double> PaneWidths { get; set; } = [];

    /// <summary>Root folder of the mail archive, or null until the user has chosen one.</summary>
    public string? ArchiveDirectory { get; set; }

    /// <summary>Filter of the folder list, or null for all folders.</summary>
    public string? FolderFilter { get; set; }

    /// <summary>Filter of the target folders in the dialog for moving, or null for all folders.</summary>
    public string? TargetFilter { get; set; }

    /// <summary>Where mails were last moved to on the server, or null before the first move.</summary>
    public LastTarget? LastServerTarget { get; set; }

    /// <summary>Where mails were last moved to in the archive, or null before the first move.</summary>
    public LastTarget? LastArchiveTarget { get; set; }
}

/// <summary>
/// Mailbox and folder of the last move; <c>Path</c> holds the names from the root to the folder and is empty for the top
/// level. <c>NewFolder</c> is the subfolder that the move created in it, or null.
/// </summary>
public sealed record LastTarget(string Identity, IReadOnlyList<string> Path, string? NewFolder)
{
    /// <summary>The folder among those that exist now: the created one, else the one it was created in; null when both are gone.</summary>
    public MailFolder? Find(IReadOnlyList<MailFolder> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        return (NewFolder is null ? null : folders.FirstOrDefault(f => f.Path.SequenceEqual([.. Path, NewFolder]))) ?? folders.FirstOrDefault(f => f.Path.SequenceEqual(Path));
    }
}

/// <summary>Folder of the per-user data: settings, accounts, search index and logs.</summary>
public interface IUserDataLocation
{
    string DirectoryPath { get; }
}

/// <summary>
/// <c>%LOCALAPPDATA%\AnWa-IMAP-Archiver</c>, or the folder in the environment variable <see cref="OverrideVariable"/>, which
/// tests and development runs use so that they never touch the user's data.
/// </summary>
public sealed class UserDataLocation : IUserDataLocation
{
    public const string OverrideVariable = "ANWA_IMAP_ARCHIVER_DATA";

    public string DirectoryPath { get; } = Environment.GetEnvironmentVariable(OverrideVariable) is { Length: > 0 } folder
        ? Path.GetFullPath(folder)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Product);
}

public interface ISettingsService
{
    /// <summary>Full path of the settings file.</summary>
    string SettingsFilePath { get; }

    /// <summary>The saved settings, or the defaults when the file is missing or cannot be read.</summary>
    AppSettings Load();

    /// <summary>Writes the settings atomically; false when the file could not be written.</summary>
    bool Save(AppSettings settings);
}

/// <summary>
/// Stores the user settings in <c>settings.json</c> in the per-user data folder. The file is written atomically
/// (temporary file, then replace), so that an interrupted write never leaves a broken file.
/// </summary>
public sealed class SettingsService : ISettingsService
{
    public const string FileName = "settings.json";

    private readonly ILogger<SettingsService> _logger;

    public SettingsService(ILogger<SettingsService> logger, IUserDataLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);
        _logger = logger;
        SettingsFilePath = Path.Combine(location.DirectoryPath, FileName);
    }

    public string SettingsFilePath { get; }

    public AppSettings Load()
    {
        if (!File.Exists(SettingsFilePath))
        {
            return new AppSettings();
        }

        try
        {
            return JsonFile.Read<AppSettings>(SettingsFilePath) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _logger.LogError(ex, "The settings file {Path} could not be read; the defaults are used.", SettingsFilePath);
            return new AppSettings();
        }
    }

    public bool Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        try
        {
            JsonFile.WriteAtomically(SettingsFilePath, settings);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogError(ex, "The settings file {Path} could not be written.", SettingsFilePath);
            return false;
        }
    }
}
