using System.Text.Json;

using AnWaImapArchiver.Core.Mail;

using Microsoft.Extensions.Logging;

namespace AnWaImapArchiver.Core.Services;

/// <summary>Keeps the planned folder structure in <c>folder-structure.json</c> in the per-user data folder, and reads and writes the same format elsewhere.</summary>
public sealed class StructureStore(ILogger<StructureStore> logger, IUserDataLocation location)
{
    public const string FileName = "folder-structure.json";
    private const string Format = "AnWa-IMAP-Archiver folder structure";
    private const int Version = 1;

    private readonly string _path = Path.Combine(location.DirectoryPath, FileName);

    private sealed record StructureFile(string? Format, int Version, IReadOnlyList<PlannedFolder>? Folders);

    /// <summary>
    /// The structure, empty when there is none. A damaged file is set aside, so that the next save does not destroy it;
    /// <paramref name="problem"/> then holds a German text for the user.
    /// </summary>
    public IReadOnlyList<PlannedFolder> Load(out string? problem)
    {
        problem = null;
        if (!File.Exists(_path))
        {
            return [];
        }

        try
        {
            return Import(_path);
        }
        catch (StructureException ex)
        {
            string aside = $"{_path}.defekt-{DateTime.Now:yyyyMMdd-HHmmss}";
            logger.LogError(ex, "The folder structure {Path} is damaged and is set aside as {Aside}.", _path, aside);
            File.Move(_path, aside, overwrite: true);
            problem = $"Die gespeicherte Ordnerstruktur ist beschädigt und wurde als „{Path.GetFileName(aside)}“ zur Seite gelegt.";
            return [];
        }
    }

    /// <summary>The structure for lists that only show it; empty when it cannot be read.</summary>
    public IReadOnlyList<PlannedFolder> LoadOrEmpty()
    {
        try
        {
            return File.Exists(_path) ? Import(_path) : [];
        }
        catch (Exception ex) when (ex is StructureException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "The folder structure could not be read.");
            return [];
        }
    }

    public void Save(IReadOnlyList<PlannedFolder> folders) => Export(_path, folders);

    /// <summary>Reads a file; throws <see cref="StructureException"/> when it holds no structure.</summary>
    public static IReadOnlyList<PlannedFolder> Import(string path)
    {
        StructureFile? file;
        try
        {
            file = JsonFile.Read<StructureFile>(path);
        }
        catch (JsonException)
        {
            file = null;
        }

        if (file is not { Format: Format, Folders: { } folders } || folders.Any(f => f?.Folder is null))
        {
            throw new StructureException("Die Datei enthält keine Ordnerstruktur dieses Programms.");
        }

        return file.Version > Version ? throw new StructureException("Die Datei stammt aus einer neueren Version dieses Programms.") : FolderStructure.Normalize(folders);
    }

    public static void Export(string path, IReadOnlyList<PlannedFolder> folders) => JsonFile.WriteAtomically(path, new StructureFile(Format, Version, folders));
}
