using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace SonicSwitch.Core;

/// <summary>Profiles without secrets, in %APPDATA%\SonicSwitch\profiles.json (per-user ACL).</summary>
public sealed class ProfileStore(string? directory = null)
{
    public string Directory { get; } = directory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SonicSwitch");
    public string FilePath => Path.Combine(Directory, "profiles.json");
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public List<VpnProfile> Load() =>
        File.Exists(FilePath) ? JsonSerializer.Deserialize<List<VpnProfile>>(File.ReadAllText(FilePath)) ?? [] : [];

    public void Save(IEnumerable<VpnProfile> profiles)
    {
        System.IO.Directory.CreateDirectory(Directory);
        // Write then rename, so a crash never leaves a half-written file.
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(profiles.ToList(), Options));
        File.Move(temp, FilePath, overwrite: true);
    }
}

/// <summary>Passwords in Windows Credential Manager, local to this machine (never roaming).</summary>
public sealed class PasswordVault(string prefix = "SonicSwitch:")
{
    const int CredTypeGeneric = 1, CredPersistLocalMachine = 2, ErrorNotFound = 1168;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Credential
    {
        public int Flags, Type;
        public string TargetName, Comment;
        public long LastWritten;
        public int CredentialBlobSize;
        public IntPtr CredentialBlob;
        public int Persist, AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias, UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CredWrite(ref Credential credential, int flags);
    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CredRead(string target, int type, int flags, out IntPtr credential);
    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CredDelete(string target, int type, int flags);
    [DllImport("advapi32.dll")]
    static extern void CredFree(IntPtr buffer);

    string Target(Guid id) => prefix + id;

    public string? Read(Guid id)
    {
        if (!CredRead(Target(id), CredTypeGeneric, 0, out var ptr)) return Fail<string?>(null);
        try
        {
            var c = Marshal.PtrToStructure<Credential>(ptr);
            var bytes = new byte[c.CredentialBlobSize];
            Marshal.Copy(c.CredentialBlob, bytes, 0, bytes.Length);
            return Encoding.UTF8.GetString(bytes);
        }
        finally { CredFree(ptr); }
    }

    public bool Contains(Guid id)
    {
        if (!CredRead(Target(id), CredTypeGeneric, 0, out var ptr)) return false;
        CredFree(ptr);
        return true;
    }

    public void Save(string password, Guid id)
    {
        var bytes = Encoding.UTF8.GetBytes(password);
        var blob = Marshal.AllocHGlobal(Math.Max(bytes.Length, 1));
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var c = new Credential
            {
                Type = CredTypeGeneric, TargetName = Target(id), Comment = "SonicSwitch — mot de passe VPN",
                CredentialBlobSize = bytes.Length, CredentialBlob = blob, Persist = CredPersistLocalMachine,
                UserName = "SonicSwitch",
            };
            if (!CredWrite(ref c, 0)) Fail<bool>(false, throwAlways: true);
        }
        finally
        {
            Marshal.Copy(new byte[bytes.Length], 0, blob, bytes.Length);
            Marshal.FreeHGlobal(blob);
        }
    }

    public void Delete(Guid id)
    {
        if (!CredDelete(Target(id), CredTypeGeneric, 0)) Fail<bool>(false);
    }

    static T Fail<T>(T notFoundValue, bool throwAlways = false)
    {
        var error = Marshal.GetLastWin32Error();
        if (error == ErrorNotFound && !throwAlways) return notFoundValue;
        throw new VpnException("Gestionnaire d’identifiants Windows : " + new Win32Exception(error).Message);
    }
}
