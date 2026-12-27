using System.Text.Json;

using AnWaImapArchiver.Core.Mail;

using Microsoft.Extensions.Logging;

namespace AnWaImapArchiver.Core.Services;

/// <summary>The configured accounts, stored in <c>accounts.json</c> in the per-user data folder (without passwords).</summary>
public sealed class AccountStore
{
    public const string FileName = "accounts.json";

    private readonly ILogger<AccountStore> _logger;
    private readonly string _path;

    public AccountStore(ILogger<AccountStore> logger, IUserDataLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);
        _logger = logger;
        _path = Path.Combine(location.DirectoryPath, FileName);
    }

    /// <summary>
    /// Reads the accounts. A damaged file is set aside under another name, so that the next save does not destroy it;
    /// <paramref name="problem"/> then holds a German text for the user.
    /// </summary>
    public IReadOnlyList<MailAccount> Load(out string? problem)
    {
        problem = null;
        if (!File.Exists(_path))
        {
            return [];
        }

        try
        {
            return JsonFile.Read<List<MailAccount>>(_path) ?? [];
        }
        catch (JsonException ex)
        {
            string aside = $"{_path}.defekt-{DateTime.Now:yyyyMMdd-HHmmss}";
            _logger.LogError(ex, "The account file {Path} is damaged and is set aside as {Aside}.", _path, aside);
            File.Move(_path, aside, overwrite: true);
            problem = $"Die Kontendatei ist beschädigt und wurde als „{Path.GetFileName(aside)}“ zur Seite gelegt. Bitte die Konten neu anlegen; das Archiv ist davon nicht betroffen.";
            return [];
        }
    }

    /// <summary>Writes all accounts atomically; throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>.</summary>
    public void Save(IEnumerable<MailAccount> accounts) => JsonFile.WriteAtomically(_path, accounts.ToList());
}
