using System.Runtime.InteropServices;

/// <summary>
/// The Spotify sign-in on a Cuetra without a secret store: saved in the mod's data folder, encrypted
/// with Windows (DPAPI) so only this Windows account on this PC can read it. Newer Cuetras keep it in
/// Cuetra's secret store instead and move an old file there.
/// </summary>
static class TokenFile
{
    const string Name = "sign-in";

    /// <summary>sign-in.json: { "Token": "..." }, the token encrypted and in base64.</summary>
    public sealed class Saved { public string Token { get; set; } = ""; }

    public static string? Load(ModData data)
    {
        var text = data.Load<Saved>(Name).Token;
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return Unprotect(Convert.FromBase64String(text.Trim())); }
        catch (FormatException) { return null; }
    }

    /// <summary>Null signs out: the token is emptied.</summary>
    public static void Save(ModData data, string? token) =>
        data.Save(Name, new Saved { Token = string.IsNullOrEmpty(token) ? "" : Convert.ToBase64String(Protect(token)) });

    [StructLayout(LayoutKind.Sequential)]
    struct Blob { public int Size; public IntPtr Data; }

    const int NoPrompts = 1;   // CRYPTPROTECT_UI_FORBIDDEN

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptProtectData(ref Blob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("crypt32.dll", SetLastError = true)]
    static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);

    [DllImport("kernel32.dll")]
    static extern IntPtr LocalFree(IntPtr memory);

    static byte[] Protect(string text) =>
        Run(System.Text.Encoding.UTF8.GetBytes(text), (ref Blob i, out Blob o) => CryptProtectData(ref i, "Cuetra Spotify mod", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, NoPrompts, out o))
        ?? throw new ModFailed("Windows could not protect the Spotify sign-in, so it was not saved. Sign in again.");

    static string? Unprotect(byte[] bytes) =>
        Run(bytes, (ref Blob i, out Blob o) => CryptUnprotectData(ref i, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, NoPrompts, out o)) is { } plain
            ? System.Text.Encoding.UTF8.GetString(plain) : null;

    delegate bool Crypt(ref Blob input, out Blob output);

    static byte[]? Run(byte[] bytes, Crypt crypt)
    {
        var input = new Blob { Size = bytes.Length, Data = Marshal.AllocHGlobal(Math.Max(1, bytes.Length)) };
        try
        {
            Marshal.Copy(bytes, 0, input.Data, bytes.Length);
            if (!crypt(ref input, out var output)) return null;
            try
            {
                var result = new byte[output.Size];
                Marshal.Copy(output.Data, result, 0, output.Size);
                return result;
            }
            finally { LocalFree(output.Data); }
        }
        finally { Marshal.FreeHGlobal(input.Data); }
    }
}
