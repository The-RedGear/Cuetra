using System.Runtime.InteropServices;
using System.Text;

namespace Cuetra.Core.Storage;

/// <summary>
/// Stores small secrets (OAuth tokens) under UserData/Secrets. On Windows the bytes are
/// encrypted with DPAPI for the current Windows user, so a copied Secrets folder is useless on
/// another account or PC. On other OSes (dev and CI only) the file is stored as plain text and
/// clearly marked.
/// </summary>
public sealed class SecretStore
{
    const string DpapiHeader = "CUETRA-DPAPI-1\n";
    const string PlainHeader = "CUETRA-PLAIN-1\n";
    static readonly byte[] Entropy = "Cuetra.SecretStore.v1"u8.ToArray();
    readonly string _dir;

    public SecretStore(string secretsDirectory)
    {
        _dir = secretsDirectory;
        Directory.CreateDirectory(_dir);
    }

    public bool IsEncrypted => OperatingSystem.IsWindows();

    string PathFor(string name)
    {
        foreach (var c in Path.GetInvalidFileNameChars())
            if (name.Contains(c)) throw new ArgumentException("Invalid secret name", nameof(name));
        return Path.Combine(_dir, name + ".secret");
    }

    public void Save(string name, string value)
    {
        var plain = Encoding.UTF8.GetBytes(value);
        string text = OperatingSystem.IsWindows()
            ? DpapiHeader + Convert.ToBase64String(Dpapi.Protect(plain, Entropy))
            : PlainHeader + Convert.ToBase64String(plain);
        AtomicFile.WriteAllText(PathFor(name), text);
    }

    public string? Load(string name)
    {
        var text = ReadShared(PathFor(name));
        if (text is null) return null;
        try
        {
            if (text.StartsWith(DpapiHeader, StringComparison.Ordinal))
            {
                if (!OperatingSystem.IsWindows()) return null;
                var blob = Convert.FromBase64String(text[DpapiHeader.Length..].Trim());
                return Encoding.UTF8.GetString(Dpapi.Unprotect(blob, Entropy));
            }
            if (text.StartsWith(PlainHeader, StringComparison.Ordinal))
                return Encoding.UTF8.GetString(Convert.FromBase64String(text[PlainHeader.Length..].Trim()));
        }
        catch (Exception ex) when (ex is FormatException or CryptographicFailure)
        {
            return null; // unreadable (other Windows user, corrupt): treat as signed out
        }
        return null;
    }

    /// <summary>
    /// The file's text, or null when there is none. Pages ask for secrets all the time (is there a token?),
    /// so a read lets a save replace the file or Forget delete it at the same moment, and a file that
    /// goes away mid-read counts as no secret instead of an error.
    /// </summary>
    static string? ReadShared(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                return reader.ReadToEnd();
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
            // A file being deleted refuses to open until the delete finishes, usually within milliseconds.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 10) { Thread.Sleep(10); }
        }
    }

    public void Delete(string name)
    {
        var path = PathFor(name);
        if (File.Exists(path)) File.Delete(path);
    }

    sealed class CryptographicFailure(string message) : Exception(message);

    /// <summary>Direct crypt32 calls so Core needs no extra packages.</summary>
    static class Dpapi
    {
        [StructLayout(LayoutKind.Sequential)]
        struct DataBlob
        {
            public int cbData;
            public IntPtr pbData;
        }

        const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool CryptProtectData(ref DataBlob pDataIn, string? szDataDescr, ref DataBlob pOptionalEntropy,
            IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DataBlob pDataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool CryptUnprotectData(ref DataBlob pDataIn, IntPtr ppszDataDescr, ref DataBlob pOptionalEntropy,
            IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DataBlob pDataOut);

        [DllImport("kernel32.dll")]
        static extern IntPtr LocalFree(IntPtr hMem);

        public static byte[] Protect(byte[] data, byte[] entropy) => Run(data, entropy, protect: true);
        public static byte[] Unprotect(byte[] data, byte[] entropy) => Run(data, entropy, protect: false);

        static byte[] Run(byte[] data, byte[] entropy, bool protect)
        {
            var inHandle = GCHandle.Alloc(data, GCHandleType.Pinned);
            var entHandle = GCHandle.Alloc(entropy, GCHandleType.Pinned);
            var output = new DataBlob();
            try
            {
                var input = new DataBlob { cbData = data.Length, pbData = inHandle.AddrOfPinnedObject() };
                var ent = new DataBlob { cbData = entropy.Length, pbData = entHandle.AddrOfPinnedObject() };
                var ok = protect
                    ? CryptProtectData(ref input, "Cuetra", ref ent, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, ref output)
                    : CryptUnprotectData(ref input, IntPtr.Zero, ref ent, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, ref output);
                if (!ok) throw new CryptographicFailure($"DPAPI failed with error {Marshal.GetLastWin32Error()}");
                var result = new byte[output.cbData];
                Marshal.Copy(output.pbData, result, 0, output.cbData);
                return result;
            }
            finally
            {
                if (output.pbData != IntPtr.Zero) LocalFree(output.pbData);
                inHandle.Free();
                entHandle.Free();
            }
        }
    }
}
