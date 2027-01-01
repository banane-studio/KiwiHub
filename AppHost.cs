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

    // Module Web : second WebView2 totalement separe du pont UI (profil et processus distincts).
    private WebView2? _moduleWeb;
    private readonly SemaphoreSlim _moduleWebGate = new(1, 1);
    private Rectangle _moduleWebBounds = new(0, 0, 0, 0);
    private readonly List<WebRecentItemDto> _moduleWebRecent = new();
    private bool _moduleWebVisible;
    private bool _moduleWebLoading;
    private string _moduleWebSafeUrl = "";
    private string _moduleWebError = "";
    // Confidentialite du module Web : lue a la creation et au rechargement du WebView2.
    private bool _moduleWebAdBlockEnabled = true;
    private string _moduleWebTrackingLevel = WebPrivacy.DefaultLevel;
    private int _moduleWebBlockedRequests;
    private CoreWebView2Environment? _moduleWebEnvironment;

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
        try { DisposeModuleWeb(); } catch { }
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
            var overrideData = Environment.GetEnvironmentVariable("KIWIHUB_WEBVIEW_DATA");
            var userData = !string.IsNullOrWhiteSpace(overrideData)
                ? Path.GetFullPath(overrideData!)
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KiwiHub", "WebView2");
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

    // ---- Module Web : WebView2 isole, sans pont, sans message ni objet hote ----

    private void NotifyModuleWebState()
    {
        try
        {
            if (!IsDisposed) _bridge.NotifyWebState(BuildModuleWebState());
        }
        catch { }
    }

    private WebStateDto BuildModuleWebState()
    {
        var core = _moduleWeb?.CoreWebView2;
        var created = core != null;
        string title = "";
        if (created)
        {
            try { title = core!.DocumentTitle ?? ""; } catch { title = ""; }
        }
        return new WebStateDto
        {
            Enabled = _bridge.IsModuleEnabled(ModuleRegistry.WebId),
            Created = created,
            Visible = created && _moduleWebVisible,
            Url = created && ModuleWebPolicy.IsAllowed(_moduleWebSafeUrl) ? _moduleWebSafeUrl : "",
            Title = title,
            CanGoBack = core?.CanGoBack == true,
            CanGoForward = core?.CanGoForward == true,
            Loading = _moduleWebLoading,
            Error = _moduleWebError,
            BlockedRequests = _moduleWebBlockedRequests,
            Recent = _moduleWebRecent.Select(r => new WebRecentItemDto { Url = r.Url, Title = r.Title, Domain = r.Domain }).ToList()
        };
    }

    private void RecordModuleWebVisit()
    {
        var safe = _moduleWebSafeUrl;
        if (string.IsNullOrWhiteSpace(safe) || !ModuleWebPolicy.IsAllowed(safe)) return;
        if (!Uri.TryCreate(safe, UriKind.Absolute, out var uri)) return;
        string title = "";
        try { title = _moduleWeb?.CoreWebView2?.DocumentTitle ?? ""; } catch { title = ""; }
        _moduleWebRecent.RemoveAll(r => r.Url.Equals(uri.AbsoluteUri, StringComparison.OrdinalIgnoreCase));
        _moduleWebRecent.Insert(0, new WebRecentItemDto { Url = uri.AbsoluteUri, Title = title, Domain = uri.Host });
        if (_moduleWebRecent.Count > 20) _moduleWebRecent.RemoveRange(20, _moduleWebRecent.Count - 20);
    }

    private void DisposeModuleWeb(bool resetError = true, bool resetUi = true)
    {
        var web = _moduleWeb;
        _moduleWeb = null;
        _moduleWebEnvironment = null;
        _moduleWebBlockedRequests = 0;
        _moduleWebAdBlockEnabled = true;
        _moduleWebTrackingLevel = WebPrivacy.DefaultLevel;
        _moduleWebRecent.Clear();
        if (resetUi)
        {
            _moduleWebVisible = false;
            _moduleWebLoading = false;
            _moduleWebSafeUrl = "";
        }
        if (resetError) _moduleWebError = "";
        if (web != null)
        {
            try
            {
                web.Visible = false;
                if (Controls.Contains(web)) Controls.Remove(web);
                web.Dispose();
            }
            catch { }
        }
    }

    private async Task<CoreWebView2?> EnsureModuleWebCoreAsync()
    {
        if (IsDisposed || !_bridge.IsModuleEnabled(ModuleRegistry.WebId)) return null;
        await _moduleWebGate.WaitAsync();
        try
        {
            if (IsDisposed || !_bridge.IsModuleEnabled(ModuleRegistry.WebId)) return null;
            if (_moduleWeb?.CoreWebView2 is { } existing) return existing;
            DisposeModuleWeb(resetError: false, resetUi: false);
            var overrideModuleData = Environment.GetEnvironmentVariable("KIWIHUB_WEBVIEW_DATA");
            var userData = !string.IsNullOrWhiteSpace(overrideModuleData)
                ? Path.Combine(Path.GetFullPath(overrideModuleData!), "module-web")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KiwiHub", "WebView2Modules", "web");
            Directory.CreateDirectory(userData);
            // Protection contre les traqueurs activee des la creation de l'environnement.
            var options = new CoreWebView2EnvironmentOptions { EnableTrackingPrevention = true };
            var env = await CoreWebView2Environment.CreateAsync(null, userData, options);
            if (IsDisposed || !_bridge.IsModuleEnabled(ModuleRegistry.WebId)) return null;
            var web = new WebView2
            {
                DefaultBackgroundColor = Color.FromArgb(9, 11, 16),
                AllowExternalDrop = false,
                Visible = false,
                Bounds = _moduleWebBounds
            };
            _moduleWeb = web;
            Controls.Add(web);
            try
            {
                await web.EnsureCoreWebView2Async(env);
            }
            catch
            {
                if (ReferenceEquals(_moduleWeb, web)) DisposeModuleWeb();
                throw;
            }
            if (IsDisposed || !_bridge.IsModuleEnabled(ModuleRegistry.WebId) || !ReferenceEquals(_moduleWeb, web))
            {
                if (!IsDisposed)
                {
                    try { Controls.Remove(web); web.Dispose(); } catch { }
                }
                if (ReferenceEquals(_moduleWeb, web)) _moduleWeb = null;
                return null;
            }
            var core = web.CoreWebView2;
            var s = core.Settings;
            // Meme en mode debug : pas de devtools, menu contextuel ni raccourcis navigateur.
            s.AreDefaultContextMenusEnabled = false;
            s.AreDevToolsEnabled = false;
            s.AreBrowserAcceleratorKeysEnabled = false;
            s.IsStatusBarEnabled = false;
            s.IsZoomControlEnabled = false;
            s.IsSwipeNavigationEnabled = false;
            // Cookies de session conserves dans le profil separe ; mots de passe et autofill desactives.
            s.IsPasswordAutosaveEnabled = false;
            s.IsGeneralAutofillEnabled = false;
            s.IsBuiltInErrorPageEnabled = false;
            s.IsWebMessageEnabled = false;
            s.AreHostObjectsAllowed = false;
            core.DownloadStarting += OnModuleDownloadStarting;
            core.PermissionRequested += OnModulePermissionRequested;
            core.NavigationStarting += OnModuleNavigationStarting;
            core.SourceChanged += OnModuleSourceChanged;
            core.NavigationCompleted += OnModuleNavigationCompleted;
            core.NewWindowRequested += OnModuleNewWindowRequested;
            core.FrameNavigationStarting += OnModuleFrameNavigationStarting;
            core.LaunchingExternalUriScheme += OnModuleLaunchingExternalUriScheme;
            core.ProcessFailed += OnModuleProcessFailed;
            _moduleWebEnvironment = env;
            ApplyModuleWebPrivacy(core);
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += OnModuleWebResourceRequested;
            return core;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Module Web WebView2 : " + ex.Message);
            _moduleWebError = "Impossible d'initialiser le navigateur integre.";
            _moduleWebLoading = false;
            DisposeModuleWeb(false);
            NotifyModuleWebState();
            return null;
        }
        finally { _moduleWebGate.Release(); }
    }

    private void ApplyModuleWebPrivacy(CoreWebView2 core)
    {
        var prefs = _bridge.CurrentWebPrefs();
        _moduleWebTrackingLevel = WebPrivacy.NormalizeLevel(prefs.TrackingLevel);
        _moduleWebAdBlockEnabled = prefs.AdBlockEnabled;
        try { core.Profile.PreferredTrackingPreventionLevel = WebPrivacy.ToWebViewLevel(_moduleWebTrackingLevel); }
        catch { AppPaths.Log("Module Web : niveau de protection contre les traqueurs indisponible."); }
    }

    private void OnModuleWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            if (!_moduleWebAdBlockEnabled) return;
            if (!ReferenceEquals(sender, _moduleWeb?.CoreWebView2)) return;
            var env = _moduleWebEnvironment;
            if (env == null) return;
            var uri = e.Request?.Uri ?? "";
            if (!WebPrivacy.ShouldBlock(uri, true)) return;
            e.Response = env.CreateWebResourceResponse(Stream.Null, 403, "Forbidden", "Content-Type: text/plain");
            _moduleWebBlockedRequests++;
            NotifyModuleWebState();
        }
        catch { }
    }

    private void PositionModuleWeb()
    {
        if (_moduleWeb == null) return;
        if (_moduleWebVisible)
        {
            if (_moduleWebBounds.Width > 0 && _moduleWebBounds.Height > 0) _moduleWeb.Bounds = _moduleWebBounds;
            _moduleWeb.Visible = true;
            _moduleWeb.BringToFront();
        }
        else
        {
            _moduleWeb.Visible = false;
        }
    }

    private static bool IsAllowedModuleUrl(string? raw) => ModuleWebPolicy.IsAllowed(raw);

    private void OnModuleNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        var kind = ModuleWebPolicy.Classify(e.Uri, out _, out _);
        if (kind == WebUrlKind.Allowed)
        {
            _moduleWebSafeUrl = e.Uri;
            _moduleWebLoading = true;
            _moduleWebError = "";
            NotifyModuleWebState();
            return;
        }
        e.Cancel = true;
        _bridge.RouteModuleWebUri(e.Uri);
    }

    private void OnModuleSourceChanged(object? sender, CoreWebView2SourceChangedEventArgs e)
    {
        var source = _moduleWeb?.CoreWebView2?.Source ?? "";
        if (!IsAllowedModuleUrl(source)) return;
        _moduleWebSafeUrl = source;
        NotifyModuleWebState();
    }

    private void OnModuleNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        _moduleWebLoading = false;
        if (e.IsSuccess)
        {
            _moduleWebError = "";
            RecordModuleWebVisit();
        }
        else if (e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled && string.IsNullOrEmpty(_moduleWebError))
            _moduleWebError = "Chargement impossible.";
        NotifyModuleWebState();
    }

    private void OnModuleNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        var kind = ModuleWebPolicy.Classify(e.Uri, out var uri, out _);
        if (kind == WebUrlKind.Allowed && uri != null && _moduleWeb?.CoreWebView2 is { } core)
        {
            _moduleWebSafeUrl = e.Uri;
            _moduleWebLoading = true;
            _moduleWebError = "";
            NotifyModuleWebState();
            core.Navigate(uri.AbsoluteUri);
            return;
        }
        _bridge.RouteModuleWebUri(e.Uri);
    }

    private void OnModuleFrameNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        try
        {
            var scheme = new Uri(e.Uri).Scheme.ToLowerInvariant();
            if (scheme == "nxm")
            {
                e.Cancel = true;
                _bridge.RouteModuleWebUri(e.Uri);
                return;
            }
            if (scheme is "http" or "https" or "about" or "blob" or "data") return;
            e.Cancel = true;
        }
        catch { e.Cancel = true; }
    }

    private void OnModuleLaunchingExternalUriScheme(object? sender, CoreWebView2LaunchingExternalUriSchemeEventArgs e)
    {
        e.Cancel = true;
        _bridge.RouteModuleWebUri(e.Uri);
    }

    private void OnModulePermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs e)
    {
        e.State = CoreWebView2PermissionState.Deny;
    }

    private void OnModuleDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        e.Cancel = true;
        e.Handled = true;
        AppPaths.Log("Module Web : telechargement bloque.");
    }

    private void OnModuleProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        AppPaths.Log("Module Web : processus navigateur interrompu (" + e.ProcessFailedKind + ").");
        _moduleWebLoading = false;
        _moduleWebError = "Le navigateur integre s'est arrete.";
        NotifyModuleWebState();
    }

    public async Task<WebStateDto> WebOpenAsync(string url)
    {
        if (InvokeRequired)
            return await (Task<WebStateDto>)Invoke(new Func<Task<WebStateDto>>(() => WebOpenAsync(url)));
        if (!_bridge.IsModuleEnabled(ModuleRegistry.WebId)) throw new InvalidOperationException("Module Web desactive.");
        if (!ModuleWebPolicy.IsAllowed(url)) throw new InvalidOperationException("URL non autorisee dans le navigateur integre.");
        _moduleWebError = "";
        _moduleWebLoading = true;
        _moduleWebSafeUrl = url;
        _moduleWebVisible = true;
        NotifyModuleWebState();
        var core = await EnsureModuleWebCoreAsync();
        if (core == null || IsDisposed)
        {
            _moduleWebLoading = false;
            return BuildModuleWebState();
        }
        if (!_bridge.IsModuleEnabled(ModuleRegistry.WebId))
        {
            DisposeModuleWeb();
            return BuildModuleWebState();
        }
        if (!_moduleWebVisible)
        {
            _moduleWebLoading = false;
            return BuildModuleWebState();
        }
        PositionModuleWeb();
        core.Navigate(url);
        return BuildModuleWebState();
    }

    public WebStateDto WebBack()
    {
        if (IsDisposed) return new WebStateDto();
        if (InvokeRequired)
        {
            try { return (WebStateDto)Invoke(new Func<WebStateDto>(WebBack))!; }
            catch { return new WebStateDto(); }
        }
        var core = _moduleWeb?.CoreWebView2;
        if (core?.CanGoBack == true) core.GoBack();
        return BuildModuleWebState();
    }

    public WebStateDto WebForward()
    {
        if (IsDisposed) return new WebStateDto();
        if (InvokeRequired)
        {
            try { return (WebStateDto)Invoke(new Func<WebStateDto>(WebForward))!; }
            catch { return new WebStateDto(); }
        }
        var core = _moduleWeb?.CoreWebView2;
        if (core?.CanGoForward == true) core.GoForward();
        return BuildModuleWebState();
    }

    public WebStateDto WebReload()
    {
        if (IsDisposed) return new WebStateDto();
        if (InvokeRequired)
        {
            try { return (WebStateDto)Invoke(new Func<WebStateDto>(WebReload))!; }
            catch { return new WebStateDto(); }
        }
        var core = _moduleWeb?.CoreWebView2;
        if (core != null)
        {
            _moduleWebLoading = true;
            _moduleWebError = "";
            // Les reglages de confidentialite sont relus au rechargement de l'onglet Web.
            ApplyModuleWebPrivacy(core);
            core.Reload();
        }
        return BuildModuleWebState();
    }

    public void WebSetBounds(double x, double y, double width, double height, double scale)
    {
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action(() => WebSetBounds(x, y, width, height, scale))); } catch { }
            return;
        }
        if (IsDisposed) return;
        if (!(scale > 0) || double.IsNaN(scale) || double.IsInfinity(scale)) scale = 1;
        if (double.IsNaN(x) || double.IsNaN(y) || double.IsNaN(width) || double.IsNaN(height)) return;
        x = Math.Max(0, x);
        y = Math.Max(0, y);
        width = Math.Max(0, width);
        height = Math.Max(0, height);
        _moduleWebBounds = new Rectangle(
            (int)Math.Round(x * scale),
            (int)Math.Round(y * scale),
            (int)Math.Round(width * scale),
            (int)Math.Round(height * scale));
        if (_moduleWeb != null && _moduleWebVisible) _moduleWeb.Bounds = _moduleWebBounds;
    }

    public WebStateDto WebHide()
    {
        if (IsDisposed) return new WebStateDto();
        if (InvokeRequired)
        {
            try { return (WebStateDto)Invoke(new Func<WebStateDto>(WebHide))!; }
            catch { return new WebStateDto(); }
        }
        _moduleWebVisible = false;
        if (_moduleWeb != null)
        {
            try { _moduleWeb.Visible = false; } catch { }
        }
        return BuildModuleWebState();
    }

    public WebStateDto WebShow()
    {
        if (IsDisposed) return new WebStateDto();
        if (InvokeRequired)
        {
            try { return (WebStateDto)Invoke(new Func<WebStateDto>(WebShow))!; }
            catch { return new WebStateDto(); }
        }
        if (!_bridge.IsModuleEnabled(ModuleRegistry.WebId)) return BuildModuleWebState();
        if (_moduleWeb?.CoreWebView2 == null || !ModuleWebPolicy.IsAllowed(_moduleWebSafeUrl)) return BuildModuleWebState();
        _moduleWebVisible = true;
        PositionModuleWeb();
        return BuildModuleWebState();
    }

    public WebStateDto WebGoHome()
    {
        if (IsDisposed) return new WebStateDto();
        if (InvokeRequired)
        {
            try { return (WebStateDto)Invoke(new Func<WebStateDto>(WebGoHome))!; }
            catch { return new WebStateDto(); }
        }
        _moduleWebVisible = false;
        if (_moduleWeb != null)
        {
            try { _moduleWeb.Visible = false; } catch { }
        }
        _moduleWebSafeUrl = "";
        _moduleWebLoading = false;
        _moduleWebError = "";
        return BuildModuleWebState();
    }

    public void WebRelease()
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action(WebRelease)); } catch { }
            return;
        }
        DisposeModuleWeb();
        NotifyModuleWebState();
    }

    public void WebDisable()
    {
        if (IsDisposed) return;
        if (InvokeRequired)
        {
            try { BeginInvoke(new Action(WebDisable)); } catch { }
            return;
        }
        DisposeModuleWeb();
    }

    public WebStateDto WebGetState()
    {
        if (IsDisposed) return new WebStateDto();
        if (InvokeRequired)
        {
            try { return (WebStateDto)Invoke(new Func<WebStateDto>(WebGetState))!; }
            catch { return new WebStateDto(); }
        }
        return BuildModuleWebState();
    }

    // ---- IBridgeHost ----

    public void CloseForUpdate()
    {
        if (IsDisposed) return;
        try { BeginInvoke(new Action(Close)); } catch { }
    }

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
            Filter = "Mods (*.zip;*.7z;*.rar;*.dll;*.jar)|*.zip;*.7z;*.rar;*.dll;*.jar|Tous les fichiers|*.*"
        };
        return dlg.ShowDialog(this) == DialogResult.OK ? dlg.FileName : null;
    }

    public string[] PickModFiles()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Ajouter des mods locaux",
            Multiselect = true,
            Filter = "Mods (*.zip;*.7z;*.rar;*.dll;*.jar)|*.zip;*.7z;*.rar;*.dll;*.jar|Archives (*.zip;*.7z;*.rar)|*.zip;*.7z;*.rar|Tous les fichiers|*.*"
        };
        return dlg.ShowDialog(this) == DialogResult.OK ? dlg.FileNames : Array.Empty<string>();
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

    public bool ConfirmInstallerLaunch(string fileName, string sha256)
    {
        var msg = "Lancer l'installeur téléchargé ?\n\n"
                  + "Fichier : " + fileName + "\n"
                  + "SHA256 : " + sha256 + "\n\n"
                  + "KiwiHub ne sait pas ce que l'installeur modifie. Vérifie l'éditeur avant de l'ouvrir.\n"
                  + "L'installeur s'exécutera avec tes droits Windows habituels.";
        return MessageBox.Show(this, msg, "KiwiHub - Lancer l'installeur", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }

    public void LaunchInstaller(string path)
    {
        try
        {
            var full = Path.GetFullPath(path ?? "");
            if (!ModManager.Inside(ModPackages.DownloadsFolder, full) || !File.Exists(full)
                || !string.Equals(Path.GetExtension(full), ".exe", StringComparison.OrdinalIgnoreCase))
            {
                AppPaths.Log("Lancement installeur refuse : chemin non valide.");
                return;
            }
            Process.Start(new ProcessStartInfo
            {
                FileName = full,
                WorkingDirectory = Path.GetDirectoryName(full) ?? ModPackages.DownloadsFolder,
                UseShellExecute = true
            });
        }
        catch (Exception ex) { AppPaths.Log("Lancement installeur impossible : " + ex.Message); }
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

    // ---- Bibliotheque multi-lanceurs : protocoles whitelist et executables externes ----

    public bool LaunchProtocolUri(string uri)
    {
        try
        {
            if (!LauncherProtocol.IsWhitelistedProtocolUri(uri, out _))
            {
                AppPaths.Log("Lancement protocole refuse : URI hors liste blanche.");
                return false;
            }
            Process.Start(new ProcessStartInfo { FileName = uri, UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Lancement protocole : " + ex.Message);
            return false;
        }
    }

    public bool LaunchExecutableFile(string exe, string? workingDirectory = null)
    {
        try
        {
            if (!BridgeSecurity.IsSafeExecutablePath(exe, out var full))
            {
                AppPaths.Log("Lancement executable refuse : chemin invalide.");
                return false;
            }
            var workDir = Path.GetDirectoryName(full) ?? Environment.CurrentDirectory;
            if (!string.IsNullOrWhiteSpace(workingDirectory) && BridgeSecurity.IsSafeFolderPath(workingDirectory))
                workDir = Path.GetFullPath(workingDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = full,
                WorkingDirectory = workDir,
                UseShellExecute = false
            });
            return true;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Lancement executable externe : " + ex.Message);
            return false;
        }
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
