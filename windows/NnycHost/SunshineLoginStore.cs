using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace NnycHost;

internal sealed class SunshineLoginStore(string target = "nnyc/Sunshine/localhost:47990")
{
    private const uint Generic = 1;
    private const uint ThisComputer = 2;
    private const int NotFound = 1168;
    internal const int MaxPasswordChars = 1280;

    internal NetworkCredential? Read(string fingerprint)
    {
        if (!CredRead(target, Generic, 0, out var buffer))
        {
            int error = Marshal.GetLastWin32Error();
            return error == NotFound ? null : throw new Win32Exception(error);
        }

        try
        {
            var entry = Marshal.PtrToStructure<Credential>(buffer);
            if (!string.Equals(entry.Comment, fingerprint, StringComparison.Ordinal) ||
                string.IsNullOrWhiteSpace(entry.UserName) || entry.Blob == IntPtr.Zero ||
                entry.BlobSize is < 2 or > MaxPasswordChars * sizeof(char) || entry.BlobSize % sizeof(char) != 0)
                return null;

            var password = Marshal.PtrToStringUni(entry.Blob, checked((int)entry.BlobSize / sizeof(char)));
            return string.IsNullOrEmpty(password) ? null : new NetworkCredential(entry.UserName, password);
        }
        finally
        {
            CredFree(buffer);
        }
    }

    internal void Save(string fingerprint, NetworkCredential login)
    {
        var password = login.Password;
        if (string.IsNullOrWhiteSpace(login.UserName) || password.Length is 0 or > MaxPasswordChars ||
            password.Contains('\0'))
            throw new ArgumentException(HostText.Get("SaveCredentialFailed"));

        var blob = Marshal.StringToCoTaskMemUni(password);
        try
        {
            var entry = new Credential
            {
                Type = Generic,
                TargetName = target,
                Comment = fingerprint,
                BlobSize = checked((uint)password.Length * sizeof(char)),
                Blob = blob,
                Persist = ThisComputer,
                UserName = login.UserName
            };
            if (!CredWrite(ref entry, 0))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }
        finally
        {
            Marshal.ZeroFreeCoTaskMemUnicode(blob);
        }
    }

    internal bool Forget()
    {
        if (CredDelete(target, Generic, 0)) return true;
        int error = Marshal.GetLastWin32Error();
        return error == NotFound ? false : throw new Win32Exception(error);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        [MarshalAs(UnmanagedType.LPWStr)] public string? TargetName;
        [MarshalAs(UnmanagedType.LPWStr)] public string? Comment;
        public FILETIME LastWritten;
        public uint BlobSize;
        public IntPtr Blob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        [MarshalAs(UnmanagedType.LPWStr)] public string? TargetAlias;
        [MarshalAs(UnmanagedType.LPWStr)] public string? UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredRead(string name, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredWrite(ref Credential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CredDelete(string name, uint type, uint flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr credential);
}
