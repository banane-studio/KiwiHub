using System.Drawing;
using System.IO.Pipes;
using System.Reflection;
using System.Text;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace KiwiHub;

/// <summary>Fenetre principale : heberge l'interface web (WebView2) embarquee dans l'executable.</summary>
public sealed class AppHost : Form, IBridgeHost
{
    private const string AppUrl = "https://app.kiwihub.local/";
    private readonly WebView2 _web = new();
    private readonly AppBridge _bridge;
    private readonly Dictionary<string, string> _resources = new(StringComparer.OrdinalIgnoreCase);
    private readonly int? _debugPort;
    private readonly CancellationTokenSource _nxmPipeCts = new();

    public AppHost(AppSettings settings, int? debugPort = null, string? initialNxm = null)
    {
        _debugPort = debugPort;
        Text = "KiwiHub";
        ClientSize = new Size(1360, 860);
        MinimumSize = new Size(1060, 700);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(9, 11, 16);
        ForeColor = Color.FromArgb(239, 242, 248);
        Font = new Font("Segoe UI", 9.5f);
        Icon = Mascot.AppIcon;
        DoubleBuffered = true;
        BuildResources();
        _bridge = new AppBridge(settings, this, SendRaw);
        _web.Dock = DockStyle.Fill;
        _web.DefaultBackgroundColor = Color.FromArgb(9, 11, 16);
        _web.AllowExternalDrop = true;
        Controls.Add(_web);
        HandleCreated += (_, _) => DarkTitleBar(Handle);
        if (!string.IsNullOrWhiteSpace(initialNxm)) _bridge.QueueNexusNxm(initialNxm);
        Load += async (_, _) =>
        {
            StartNxmPipeServer();
            await InitWebViewAsync();
        };
    }

    private void StartNxmPipeServer()
    {
        var ct = _nxmPipeCts.Token;
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(NexusIpc.PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(ct);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    var line = await reader.ReadLineAsync();
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        if (IsDisposed) break;
                        try { BeginInvoke(new Action(() => _bridge.QueueNexusNxm(line))); } catch { }
                    }
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    if (!ct.IsCancellationRequested) AppPaths.Log("Pipe nxm : " + ex.Message);
                    try { await Task.Delay(250, ct); } catch { break; }
                }
            }
        });
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        try { _nxmPipeCts.Cancel(); } catch { }
        base.OnFormClosed(e);
    }

    private void BuildResources()
    {
        var asm = typeof(AppHost).Assembly;
        foreach (var raw in asm.GetManifestResourceNames())
        {
            var name = raw.Replace('\\', '/');
            if (!name.StartsWith("ui/", StringComparison.OrdinalIgnoreCase)) continue;
            var rel = name[3..];
            _resources[rel] = raw;
        }
        AppPaths.Log("Interface web : " + _resources.Count + " ressource(s) embarquee(s) : " + string.Join(", ", _resources.Keys.Take(6)));
    }

    private async Task InitWebViewAsync()
    {
        try
        {
            var userData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KiwiHub", "WebView2");
            Directory.CreateDirectory(userData);
            var options = new CoreWebView2EnvironmentOptions();
            if (_debugPort is int port) options.AdditionalBrowserArguments = $"--remote-debugging-port={port}";
            var env = await CoreWebView2Environment.CreateAsync(null, userData, options);
            await _web.EnsureCoreWebView2Async(env);
            var core = _web.CoreWebView2;
            var s = core.Settings;
            s.AreDefaultContextMenusEnabled = _debugPort != null;
            s.AreDevToolsEnabled = _debugPort != null;
            s.IsStatusBarEnabled = false;
            s.IsZoomControlEnabled = false;
            s.AreBrowserAcceleratorKeysEnabled = _debugPort != null;
            s.IsSwipeNavigationEnabled = false;
            s.IsPasswordAutosaveEnabled = false;
            s.IsGeneralAutofillEnabled = false;
            s.IsBuiltInErrorPageEnabled = false;
            core.AddWebResourceRequestedFilter(AppUrl + "*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += OnWebResourceRequested;
            core.WebMessageReceived += OnWebMessageReceived;
            core.NavigationStarting += (_, e) =>
            {
                if (!e.Uri.StartsWith(AppUrl, StringComparison.OrdinalIgnoreCase)) e.Cancel = true;
            };
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                OpenUrl(e.Uri);
            };
            core.Navigate(AppUrl + "index.html");
        }
        catch (Exception ex)
        {
            AppPaths.Log("WebView2 : " + ex);
            MessageBox.Show(this,
                "Impossible d'initialiser l'interface (WebView2) :\n" + ex.Message + "\n\nInstalle « Microsoft Edge WebView2 Runtime » puis relance KiwiHub.",
                "KiwiHub", MessageBoxButtons.OK, MessageBoxIcon.Error);
            Close();
        }
    }

    private static string Mime(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".html" => "text/html; charset=utf-8",
            ".js" or ".mjs" => "text/javascript; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".json" => "application/json; charset=utf-8",
            ".svg" => "image/svg+xml",
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            ".gif" => "image/gif",
            ".ico" => "image/x-icon",
            ".woff2" => "font/woff2",
            ".woff" => "font/woff",
            ".ttf" => "font/ttf",
            ".map" => "application/json",
            _ => "application/octet-stream"
        };
    }

    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            var uri = new Uri(e.Request.Uri);
            var path = Uri.UnescapeDataString(uri.AbsolutePath).TrimStart('/');
            if (path.Length == 0) path = "index.html";
            var env = _web.CoreWebView2.Environment;
            if (_resources.TryGetValue(path, out var resName))
            {
                using var stream = typeof(AppHost).Assembly.GetManifestResourceStream(resName);
                if (stream != null)
                {
                    var ms = new MemoryStream();
                    stream.CopyTo(ms);
                    ms.Position = 0;
                    e.Response = env.CreateWebResourceResponse(ms, 200, "OK", $"Content-Type: {Mime(path)}\r\nCache-Control: no-store");
                    return;
                }
            }
            AppPaths.Log("Ressource UI introuvable : " + path);
            e.Response = env.CreateWebResourceResponse(Stream.Null, 404, "Not Found", "Content-Type: text/plain");
        }
        catch (Exception ex)
        {
            AppPaths.Log("Ressource UI : " + ex.Message);
        }
    }

    private void OnWebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string raw;
        try { raw = e.TryGetWebMessageAsString(); }
        catch { raw = e.WebMessageAsJson; }
        if (string.IsNullOrWhiteSpace(raw)) raw = e.WebMessageAsJson;
        if (string.IsNullOrWhiteSpace(raw)) return;
        _ = _bridge.HandleMessageAsync(raw);
    }

    private void SendRaw(string json)
    {
        if (IsDisposed) return;
        try
        {
            if (InvokeRequired)
            {
                if (IsHandleCreated) BeginInvoke(new Action(() => PostRaw(json)));
            }
            else PostRaw(json);
        }
        catch { }
    }

    private void PostRaw(string json)
    {
        if (IsDisposed) return;
        try
        {
            var core = _web.CoreWebView2;
            if (core != null) core.PostWebMessageAsJson(json);
        }
        catch { }
    }

    // ---- IBridgeHost ----

    public string? PickExe(string? current)
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Choisir l'exécutable du jeu",
            Filter = "Exécutable (*.exe)|*.exe",
            FileName = !string.IsNullOrWhiteSpace(current) && File.Exists(current) ? current : ""
        };
        return dlg.ShowDialog(this) == DialogResult.OK ? dlg.FileName : null;
    }

    public string? PickFolder(string? start)
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Choisir un dossier",
            SelectedPath = !string.IsNullOrWhiteSpace(start) && Directory.Exists(start) ? start : ""
        };
        return dlg.ShowDialog(this) == DialogResult.OK ? dlg.SelectedPath : null;
    }

    public string? PickSaveZip(string suggestedName)
    {
        using var dlg = new SaveFileDialog { Title = "Exporter le profil", Filter = "Archive zip|*.zip", FileName = suggestedName };
        return dlg.ShowDialog(this) == DialogResult.OK ? dlg.FileName : null;
    }

    public string? PickOpenZip()
    {
        using var dlg = new OpenFileDialog { Title = "Importer un profil", Filter = "Archive zip|*.zip" };
        return dlg.ShowDialog(this) == DialogResult.OK ? dlg.FileName : null;
    }

    public string? PickModFile()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Importer un mod local",
            Filter = "Mods (*.zip;*.dll;*.jar)|*.zip;*.dll;*.jar|Tous les fichiers|*.*"
        };
        return dlg.ShowDialog(this) == DialogResult.OK ? dlg.FileName : null;
    }

    public string? PickSaveShare(string suggestedName)
    {
        using var dlg = new SaveFileDialog
        {
            Title = "Enregistrer le profil partagé",
            Filter = "Profil KiwiHub (*.kiwiprofile)|*.kiwiprofile|Tous les fichiers|*.*",
            FileName = suggestedName
        };
        return dlg.ShowDialog(this) == DialogResult.OK ? dlg.FileName : null;
    }

    public string? PickOpenShare()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Importer un profil partagé",
            Filter = "Profil KiwiHub (*.kiwiprofile;*.json;*.txt)|*.kiwiprofile;*.json;*.txt|Tous les fichiers|*.*"
        };
        return dlg.ShowDialog(this) == DialogResult.OK ? dlg.FileName : null;
    }

    public bool ConfirmExecutableChange(string? previousExe, string newExe)
    {
        var oldLabel = string.IsNullOrWhiteSpace(previousExe) ? "(aucun)" : previousExe;
        var msg = "Le chemin de l'exécutable de ce jeu change :\n\n"
                  + "Ancien : " + oldLabel + "\n"
                  + "Nouveau : " + newExe + "\n\n"
                  + "KiwiHub lancera ce programme avec les arguments du jeu. Confirmer ce changement ?";
        return MessageBox.Show(this, msg, "KiwiHub - Confirmer l'exécutable", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    public bool ConfirmNxmTakeover(string currentHandler)
    {
        var msg = "Le protocole nxm:// est déjà utilisé par un autre gestionnaire :\n\n" + currentHandler
                  + "\n\nRemplacer ce gestionnaire par KiwiHub pour les liens nxm:// ?\n(Modification dans HKCU uniquement, sans droits administrateur.)";
        return MessageBox.Show(this, msg, "KiwiHub - Protocole nxm://", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    public bool ConfirmLaunchArgsChange(string gameName, string previousModdedArgs, string newModdedArgs, string previousVanillaArgs, string newVanillaArgs)
    {
        var msg = "Les arguments de lancement de « " + gameName + " » changent :\n\n"
                  + "Moddé avant : " + (previousModdedArgs.Length == 0 ? "(aucun)" : previousModdedArgs) + "\n"
                  + "Moddé après : " + (newModdedArgs.Length == 0 ? "(aucun)" : newModdedArgs) + "\n\n"
                  + "Vanilla avant : " + (previousVanillaArgs.Length == 0 ? "(aucun)" : previousVanillaArgs) + "\n"
                  + "Vanilla après : " + (newVanillaArgs.Length == 0 ? "(aucun)" : newVanillaArgs) + "\n\n"
                  + "Confirmer ces arguments ?";
        return MessageBox.Show(this, msg, "KiwiHub - Confirmer les arguments de lancement", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    public void OpenFolder(string path)
    {
        try
        {
            if (!BridgeSecurity.IsSafeFolderPath(path))
            {
                AppPaths.Log("Ouvrir dossier refuse : " + (path ?? "(vide)"));
                return;
            }
            var full = Path.GetFullPath(path!.Trim().Trim('"'));
            Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = "\"" + full + "\"", UseShellExecute = false });
        }
        catch (Exception ex) { AppPaths.Log("Ouvrir dossier : " + ex.Message); }
    }

    public void OpenUrl(string url)
    {
        try
        {
            if (!BridgeSecurity.TryGetSafeHttpUri(url, out var uri, out var reason))
            {
                AppPaths.Log("Ouvrir URL refuse : " + reason + " (" + (url ?? "") + ")");
                return;
            }
            Process.Start(new ProcessStartInfo { FileName = uri!.AbsoluteUri, UseShellExecute = true });
        }
        catch (Exception ex) { AppPaths.Log("Ouvrir URL : " + ex.Message); }
    }

    public Task<bool> ClearWebView2CacheAsync()
    {
        if (IsDisposed) return Task.FromResult(false);
        if (InvokeRequired)
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                if (!IsHandleCreated) return Task.FromResult(false);
                BeginInvoke(new Action(async () =>
                {
                    try { tcs.TrySetResult(await ClearWebView2CacheCoreAsync()); }
                    catch (Exception ex) { AppPaths.Log("Nettoyage cache WebView2 : " + ex.Message); tcs.TrySetResult(false); }
                }));
            }
            catch (Exception ex) { AppPaths.Log("Nettoyage cache WebView2 : " + ex.Message); return Task.FromResult(false); }
            return tcs.Task;
        }
        return ClearWebView2CacheCoreAsync();
    }

    private async Task<bool> ClearWebView2CacheCoreAsync()
    {
        try
        {
            var core = _web.CoreWebView2;
            if (core == null) return false;
            await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.DiskCache);
            return true;
        }
        catch (Exception ex) { AppPaths.Log("Nettoyage cache WebView2 : " + ex.Message); return false; }
    }

    // ---- Barre de titre sombre + coins arrondis (Windows 11) ----

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private static void DarkTitleBar(IntPtr hwnd)
    {
        try
        {
            int on = 1;
            if (DwmSetWindowAttribute(hwnd, 20, ref on, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, 19, ref on, sizeof(int));
            int caption = ColorRef(Color.FromArgb(9, 11, 16));
            DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int));
            int text = ColorRef(Color.FromArgb(239, 242, 248));
            DwmSetWindowAttribute(hwnd, 36, ref text, sizeof(int));
            int border = ColorRef(Color.FromArgb(30, 34, 44));
            DwmSetWindowAttribute(hwnd, 34, ref border, sizeof(int));
            int corners = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd, 33, ref corners, sizeof(int));
        }
        catch { }
    }

    private static int ColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);
}
