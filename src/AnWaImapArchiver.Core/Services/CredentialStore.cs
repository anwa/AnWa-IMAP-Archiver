using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace AnWaImapArchiver.Core.Services;

/// <summary>Stores the passwords of the accounts.</summary>
public interface ICredentialStore
{
    /// <summary>The saved password, or null when none is saved.</summary>
    string? Read(Guid accountId);

    /// <summary>Saves a password; throws <see cref="Win32Exception"/> when Windows refuses it.</summary>
    void Write(Guid accountId, string userName, string password);

    void Delete(Guid accountId);
}

/// <summary>
/// Passwords in the Windows Credential Manager (generic credentials of the signed-in user, encrypted by Windows).
/// They never appear in the settings, the archive or the logs.
/// </summary>
public sealed partial class WindowsCredentialStore : ICredentialStore
{
    private const int TypeGeneric = 1;
    private const int PersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;

    public string? Read(Guid accountId)
    {
        if (!CredRead(Target(accountId), TypeGeneric, 0, out nint handle))
        {
            int error = Marshal.GetLastPInvokeError();
            return error == ErrorNotFound ? null : throw new Win32Exception(error);
        }

        try
        {
            Credential credential = Marshal.PtrToStructure<Credential>(handle);
            return Marshal.PtrToStringUni(credential.Blob, credential.BlobSize / sizeof(char));
        }
        finally
        {
            CredFree(handle);
        }
    }

    public void Write(Guid accountId, string userName, string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        byte[] bytes = Encoding.Unicode.GetBytes(password);
        nint blob = Marshal.AllocHGlobal(Math.Max(bytes.Length, 1));
        nint target = Marshal.StringToHGlobalUni(Target(accountId));
        nint user = Marshal.StringToHGlobalUni(userName);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var credential = new Credential
            {
                Type = TypeGeneric,
                TargetName = target,
                UserName = user,
                Blob = blob,
                BlobSize = bytes.Length,
                Persist = PersistLocalMachine,
            };
            if (!CredWrite(in credential, 0))
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            }
        }
        finally
        {
            Marshal.Copy(new byte[bytes.Length], 0, blob, bytes.Length);
            Array.Clear(bytes);
            Marshal.FreeHGlobal(blob);
            Marshal.FreeHGlobal(target);
            Marshal.FreeHGlobal(user);
        }
    }

    public void Delete(Guid accountId)
    {
        if (!CredDelete(Target(accountId), TypeGeneric, 0) && Marshal.GetLastPInvokeError() is var error and not ErrorNotFound)
        {
            throw new Win32Exception(error);
        }
    }

    private static string Target(Guid accountId) => $"{AppInfo.Product}:{accountId:D}";

    [StructLayout(LayoutKind.Sequential)]
    private struct Credential
    {
        public int Flags;
        public int Type;
        public nint TargetName;
        public nint Comment;
        public long LastWritten;
        public int BlobSize;
        public nint Blob;
        public int Persist;
        public int AttributeCount;
        public nint Attributes;
        public nint TargetAlias;
        public nint UserName;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "CredReadW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredRead(string target, int type, int flags, out nint credential);

    [LibraryImport("advapi32.dll", EntryPoint = "CredWriteW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredWrite(in Credential credential, int flags);

    [LibraryImport("advapi32.dll", EntryPoint = "CredDeleteW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CredDelete(string target, int type, int flags);

    [LibraryImport("advapi32.dll")]
    private static partial void CredFree(nint buffer);
}
