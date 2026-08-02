using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace Table.Core.Settings;

/// <summary>The API key in Windows Credential Manager (client DESIGN §5 — the per-user Win32 store, not the shared WinRT vault).</summary>
public sealed class CredentialStore
{
    public const string DefaultTarget = "table:api-key";

    private const uint TypeGeneric = 1;
    private const uint PersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;

    public CredentialStore(string target = DefaultTarget) => Target = target;

    /// <summary>Credential Manager key; visible to the user as the entry name under "Generic Credentials".</summary>
    public string Target { get; }

    public string? Read()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw NotSupported();
        }

        if (!CredReadW(Target, TypeGeneric, 0, out var handle))
        {
            var error = Marshal.GetLastWin32Error();
            return error == ErrorNotFound ? null : throw Failure(error, "read");
        }

        try
        {
            var credential = Marshal.PtrToStructure<Credential>(handle);
            if (credential.CredentialBlobSize == 0 || credential.CredentialBlob == IntPtr.Zero)
            {
                return null;
            }

            var blob = new byte[credential.CredentialBlobSize];
            Marshal.Copy(credential.CredentialBlob, blob, 0, blob.Length);
            return Encoding.Unicode.GetString(blob);
        }
        finally
        {
            CredFree(handle);
        }
    }

    public void Write(string apiKey)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw NotSupported();
        }

        var blob = Encoding.Unicode.GetBytes(apiKey);
        var target = Marshal.StringToCoTaskMemUni(Target);
        var userName = Marshal.StringToCoTaskMemUni(Environment.UserName);
        var blobHandle = Marshal.AllocCoTaskMem(Math.Max(blob.Length, 1));

        try
        {
            Marshal.Copy(blob, 0, blobHandle, blob.Length);
            var credential = new Credential
            {
                Type = TypeGeneric,
                TargetName = target,
                CredentialBlobSize = (uint)blob.Length,
                CredentialBlob = blobHandle,
                Persist = PersistLocalMachine,
                UserName = userName,
            };

            if (!CredWriteW(in credential, 0))
            {
                throw Failure(Marshal.GetLastWin32Error(), "write");
            }
        }
        finally
        {
            Marshal.FreeCoTaskMem(blobHandle);
            Marshal.FreeCoTaskMem(userName);
            Marshal.FreeCoTaskMem(target);
        }
    }

    /// <summary>Returns false when there was nothing stored under <see cref="Target"/>.</summary>
    public bool Delete()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw NotSupported();
        }

        if (CredDeleteW(Target, TypeGeneric, 0))
        {
            return true;
        }

        var error = Marshal.GetLastWin32Error();
        if (error == ErrorNotFound)
        {
            return false;
        }

        throw Failure(error, "delete");
    }

    private static PlatformNotSupportedException NotSupported() =>
        new("Windows Credential Manager is only available on Windows.");

    private Win32Exception Failure(int error, string operation) =>
        new(error, $"Could not {operation} the '{Target}' credential: {new Win32Exception(error).Message}");

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        public IntPtr TargetName;
        public IntPtr Comment;
        public long LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public IntPtr TargetAlias;
        public IntPtr UserName;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredReadW(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWriteW(in Credential credential, uint flags);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDeleteW(string target, uint type, uint flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);
}
