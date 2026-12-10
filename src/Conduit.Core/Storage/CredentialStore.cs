using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Conduit.Core.Storage;

/// <summary>
/// Saved usernames, passwords and private-key passphrases, in Windows Credential Manager (generic credentials of
/// the signed-in user, encrypted by Windows). Visible and removable under Control Panel > Credential Manager.
/// Only saved when the user asks; one-time codes and challenge responses are never saved.
/// </summary>
public static partial class CredentialStore
{
    private const string Prefix = "Conduit/";

    public static string Target(string profileId, string profileName, string kind) =>
        $"{Prefix}{profileName}/{kind}/{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(profileId)))[..8]}";

    public static (string UserName, string Secret)? Read(string target)
    {
        if (!CredRead(target, CredTypeGeneric, 0, out nint ptr)) return null;
        try
        {
            var cred = Marshal.PtrToStructure<CREDENTIAL>(ptr);
            string secret = cred.CredentialBlobSize == 0 ? "" : Marshal.PtrToStringUni(cred.CredentialBlob, (int)cred.CredentialBlobSize / 2);
            return (cred.UserName ?? "", secret);
        }
        finally { CredFree(ptr); }
    }

    public static void Write(string target, string userName, string secret)
    {
        byte[] blob = Encoding.Unicode.GetBytes(secret);
        var handle = GCHandle.Alloc(blob, GCHandleType.Pinned);
        try
        {
            var cred = new CREDENTIAL
            {
                Type = CredTypeGeneric,
                TargetName = target,
                UserName = userName,
                CredentialBlob = handle.AddrOfPinnedObject(),
                CredentialBlobSize = (uint)blob.Length,
                Persist = CredPersistLocalMachine,   // this computer only: not roamed with the profile
            };
            if (!CredWrite(ref cred, 0)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
        finally
        {
            CryptographicOperations.ZeroMemory(blob);
            handle.Free();
        }
    }

    public static void Delete(string target) => CredDelete(target, CredTypeGeneric, 0);

    /// <summary>Removes every credential Conduit saved.</summary>
    public static int DeleteAll()
    {
        if (!CredEnumerate(Prefix + "*", 0, out uint count, out nint list)) return 0;
        var targets = new List<string>();
        try
        {
            for (int i = 0; i < count; i++)
            {
                var cred = Marshal.PtrToStructure<CREDENTIAL>(Marshal.ReadIntPtr(list, i * IntPtr.Size));
                if (cred.TargetName is { } t) targets.Add(t);
            }
        }
        finally { CredFree(list); }
        foreach (string t in targets) Delete(t);
        return targets.Count;
    }

    private const uint CredTypeGeneric = 1, CredPersistLocalMachine = 2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CREDENTIAL
    {
        public uint Flags, Type;
        public string? TargetName, Comment;
        public long LastWritten;
        public uint CredentialBlobSize;
        public nint CredentialBlob;
        public uint Persist, AttributeCount;
        public nint Attributes;
        public string? TargetAlias, UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, uint type, uint flags, out nint credential);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref CREDENTIAL credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredEnumerateW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredEnumerate(string filter, uint flags, out uint count, out nint credentials);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(nint buffer);
}
