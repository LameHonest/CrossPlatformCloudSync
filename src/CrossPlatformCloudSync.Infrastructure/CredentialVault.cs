using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Security.Cryptography;
using CrossPlatformCloudSync.Core;

namespace CrossPlatformCloudSync.Infrastructure;

public interface ICredentialVault
{
    string? Read(string id);
    void Write(string id, string token);
    void Delete(string id);
}

public sealed class CredentialVault(string directory) : ICredentialVault
{
    // Keychain and Secret Service index existing items by their original service name.
    readonly string service = ProductInfo.ServiceName(directory);
    public string? Read(string id) => Access(id, null, false);
    public void Write(string id, string token) => Access(id, token, false);
    public void Delete(string id) => Access(id, null, true);

    string? Access(string id, string? token, bool remove)
    {
        if (!Format.Id(id)) throw new InvalidDataException();
        if (OperatingSystem.IsWindows())
        {
            var file = Path.Join(directory, id + ".dpapi");
            if (remove) File.Delete(file);
            else if (token != null)
            {
                var data = Encoding.UTF8.GetBytes(token);
                try
                {
                    var temp = file + "." + Guid.NewGuid();
                    File.WriteAllBytes(temp, Protect(data, true));
                    File.Move(temp, file, true);
                }
                finally { CryptographicOperations.ZeroMemory(data); }
            }
            else if (File.Exists(file))
            {
                var data = Protect(File.ReadAllBytes(file), false);
                try { return Encoding.UTF8.GetString(data); }
                finally { CryptographicOperations.ZeroMemory(data); }
            }
            return null;
        }
        if (OperatingSystem.IsMacOS()) return Keychain(id, token, remove);
        var start = new ProcessStartInfo("/usr/bin/secret-tool")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(remove ? "clear" : token == null ? "lookup" : "store");
        if (token != null) start.ArgumentList.Add("--label=" + ProductInfo.Name);
        foreach (var arg in new[] { "application", service, "account", id }) start.ArgumentList.Add(arg);
        using var p = Process.Start(start) ?? throw new IOException("vault");
        var result = p.StandardOutput.ReadToEndAsync();
        if (token != null) p.StandardInput.Write(token);
        p.StandardInput.Close();
        if (!p.WaitForExit(30000)) { p.Kill(); throw new IOException("vault"); }
        if (p.ExitCode != 0) throw new IOException("vault");
        return result.GetAwaiter().GetResult().TrimEnd('\r', '\n');
    }

    [StructLayout(LayoutKind.Sequential)] struct Blob { public int Size; public IntPtr Data; }
    [DllImport("crypt32.dll", SetLastError = true)] static extern bool CryptProtectData(ref Blob b, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob result);
    [DllImport("crypt32.dll", SetLastError = true)] static extern bool CryptUnprotectData(ref Blob b, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob result);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr data);
    static byte[] Protect(byte[] bytes, bool encrypt)
    {
        var pinned = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var b = new Blob { Size = bytes.Length, Data = pinned.AddrOfPinnedObject() };
            Blob result;
            if (!(encrypt ? CryptProtectData(ref b, 0, 0, 0, 0, 1, out result) : CryptUnprotectData(ref b, 0, 0, 0, 0, 1, out result)))
                throw new CryptographicException($"DPAPI {Marshal.GetLastPInvokeError()}");
            try
            {
                byte[] output = new byte[result.Size];
                Marshal.Copy(result.Data, output, 0, result.Size);
                return output;
            }
            finally { LocalFree(result.Data); }
        }
        finally { pinned.Free(); }
    }
    const string Security = "/System/Library/Frameworks/Security.framework/Security";
    [DllImport(Security)] static extern int SecKeychainFindGenericPassword(IntPtr chain, int s, string service, int a, string account, out int n, out IntPtr bytes, out IntPtr item);
    [DllImport(Security)] static extern int SecKeychainAddGenericPassword(IntPtr chain, int s, string service, int a, string account, int n, byte[] bytes, IntPtr item);
    [DllImport(Security)] static extern int SecKeychainItemModifyAttributesAndData(IntPtr item, IntPtr attrs, int n, byte[] bytes);
    [DllImport(Security)] static extern int SecKeychainItemDelete(IntPtr item);
    [DllImport(Security)] static extern int SecKeychainItemFreeContent(IntPtr attrs, IntPtr data);
    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")] static extern void CFRelease(IntPtr item);
    string? Keychain(string id, string? value, bool remove)
    {
        int status = SecKeychainFindGenericPassword(0, service.Length, service, id.Length, id, out int n, out var data, out var item);
        if (status is not (0 or -25300)) throw new IOException("vault");
        bool found = status == 0;
        try
        {
            if (remove) status = found ? SecKeychainItemDelete(item) : 0;
            else if (value == null) return found ? Marshal.PtrToStringUTF8(data, n) : null;
            else
            {
                var bytes = Encoding.UTF8.GetBytes(value);
                status = found ? SecKeychainItemModifyAttributesAndData(item, 0, bytes.Length, bytes) :
                    SecKeychainAddGenericPassword(0, service.Length, service, id.Length, id, bytes.Length, bytes, 0);
                CryptographicOperations.ZeroMemory(bytes);
            }
            if (status != 0) throw new IOException("vault");
            return null;
        }
        finally { if (found) { SecKeychainItemFreeContent(0, data); CFRelease(item); } }
    }
}
