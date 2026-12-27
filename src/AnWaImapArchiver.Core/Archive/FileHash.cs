using System.Security.Cryptography;

namespace AnWaImapArchiver.Core.Archive;

/// <summary>SHA-256 of archive files as lower-case hexadecimal text.</summary>
public static class FileHash
{
    public static async Task<string> ComputeAsync(string path, CancellationToken cancellationToken)
    {
        await using FileStream stream = File.OpenRead(path);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>True when the file exists and has the expected content.</summary>
    public static async Task<bool> MatchesAsync(string path, string sha256, CancellationToken cancellationToken) =>
        File.Exists(path) && await ComputeAsync(path, cancellationToken).ConfigureAwait(false) == sha256;
}
