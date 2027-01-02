using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace KiwiHub;

/// <summary>Stockage DPAPI (CurrentUser) de la cle API Nexus : jamais en clair dans settings.json ni dans les logs.</summary>
public static class NexusKeyStore
{
    private static readonly DpapiSecretStore Store = new("nexus.dpapi", "KiwiHub Nexus API key", "Cle API Nexus");

    public static string? GetKey() => Store.GetKey();
    public static bool HasKey => Store.HasKey;
    public static void Save(string? key) => Store.Save(key);
    public static void Delete() => Store.Delete();
    internal static void ResetCacheForTests() => Store.ResetCacheForTests();
}

/// <summary>Stockage DPAPI (CurrentUser) de la cle API CurseForge : jamais en clair dans settings.json ni dans les logs.</summary>
public static class CurseForgeKeyStore
{
    private static readonly DpapiSecretStore Store = new("curseforge.dpapi", "KiwiHub CurseForge API key", "Cle API CurseForge");

    public static string? GetKey() => Store.GetKey();
    public static bool HasKey => Store.HasKey;
    public static void Save(string? key) => Store.Save(key);
    public static void Delete() => Store.Delete();
    internal static void ResetCacheForTests() => Store.ResetCacheForTests();
}

/// <summary>Stockage DPAPI (CurrentUser) de la cle API IsThereAnyDeal : jamais en clair dans settings.json ni dans les logs.</summary>
public static class ItadKeyStore
{
    private static readonly DpapiSecretStore Store = new("isthereanydeal.dpapi", "KiwiHub IsThereAnyDeal API key", "Cle API IsThereAnyDeal");

    public static string? GetKey() => Store.GetKey();
    public static bool HasKey => Store.HasKey;
    public static void Save(string? key) => Store.Save(key);
    public static void Delete() => Store.Delete();
    internal static void ResetCacheForTests() => Store.ResetCacheForTests();
}

internal sealed class DpapiSecretStore
{
    private readonly string _fileName;
    private readonly string _description;
    private readonly string _label;
    private readonly object _sync = new();
    private string? _cached;
    private bool _loaded;
    private string? _loadedRoot;

    public DpapiSecretStore(string fileName, string description, string label)
    {
        _fileName = fileName;
        _description = description;
        _label = label;
    }

    private string KeyFile => Path.Combine(AppPaths.Root, "secrets", _fileName);

    private void EnsureLoaded()
    {
        lock (_sync)
        {
            var root = AppPaths.Root;
            if (_loaded && string.Equals(_loadedRoot, root, StringComparison.OrdinalIgnoreCase)) return;
            _loadedRoot = root;
            _loaded = true;
            _cached = ReadFile(KeyFile);
        }
    }

    public string? GetKey()
    {
        EnsureLoaded();
        lock (_sync) return _cached;
    }

    public bool HasKey => !string.IsNullOrWhiteSpace(GetKey());

    public void Save(string? key)
    {
        var value = (key ?? "").Trim();
        if (value.Length == 0) throw new InvalidOperationException(_label + " vide.");
        var encrypted = Transform(Encoding.UTF8.GetBytes(value), true);
        var file = KeyFile;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".tmp";
        File.WriteAllBytes(tmp, encrypted);
        File.Move(tmp, file, true);
        lock (_sync) { _cached = value; _loaded = true; _loadedRoot = AppPaths.Root; }
    }

    public void Delete()
    {
        try { if (File.Exists(KeyFile)) File.Delete(KeyFile); } catch { }
        lock (_sync) { _cached = null; _loaded = true; _loadedRoot = AppPaths.Root; }
    }

    public void ResetCacheForTests()
    {
        lock (_sync) { _cached = null; _loaded = false; _loadedRoot = null; }
    }

    private string? ReadFile(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var bytes = File.ReadAllBytes(file);
            var plain = Transform(bytes, false);
            var value = Encoding.UTF8.GetString(plain).Trim();
            return value.Length == 0 ? null : value;
        }
        catch (Exception ex)
        {
            AppPaths.Log(_label + " illisible (DPAPI) : " + (ex is Win32Exception ? "dechiffrement refuse" : ex.GetType().Name));
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob { public int cbData; public IntPtr pbData; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob pDataIn, string? szDataDescr, IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref DataBlob pDataIn, IntPtr ppszDataDescr, IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, out DataBlob pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private const int CryptProtectUiForbidden = 0x1;

    private byte[] Transform(byte[] data, bool protect)
    {
        var inPtr = Marshal.AllocHGlobal(data.Length);
        DataBlob outBlob = default;
        try
        {
            Marshal.Copy(data, 0, inPtr, data.Length);
            var inBlob = new DataBlob { cbData = data.Length, pbData = inPtr };
            bool ok = protect
                ? CryptProtectData(ref inBlob, _description, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob)
                : CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob);
            if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error());
            var result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
            Marshal.FreeHGlobal(inPtr);
        }
    }
}
