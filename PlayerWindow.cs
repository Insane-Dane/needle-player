using System.Diagnostics;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Microsoft.Win32;

namespace Needle;

/// <summary>The only window: one WebView2 pointed at Apple Music's web player, plus a tray icon.</summary>
sealed class PlayerWindow : Form
{
    const string HomeUrl = "https://music.apple.com/";

    static readonly string DataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Program.AppName);
    static readonly string StatePath = Path.Combine(DataDir, "window.txt");

    readonly WebView2 web = new() { Dock = DockStyle.Fill };
    readonly NotifyIcon tray = new();
    readonly ToolStripMenuItem keepPlaying = new("Keep playing when the window is closed") { CheckOnClick = true };
    readonly ToolStripMenuItem leanMode = new("Low-memory mode (applies on next start)") { CheckOnClick = true, Checked = true };
    readonly bool dark = SystemUsesDarkApps();
    readonly string? diagPath;
    FormWindowState restoreState = FormWindowState.Normal;
    bool quitting;

    public PlayerWindow(string? diagPath)
    {
        this.diagPath = diagPath;
        Directory.CreateDirectory(DataDir);

        Text = Program.AppName;
        BackColor = dark ? Color.FromArgb(31, 31, 31) : Color.White;
        MinimumSize = LogicalToDeviceUnits(new Size(520, 420));
        Size = LogicalToDeviceUnits(new Size(1180, 780));
        StartPosition = FormStartPosition.CenterScreen;
        using (var icon = typeof(PlayerWindow).Assembly.GetManifestResourceStream("needle.ico")!)
            Icon = new Icon(icon);

        web.DefaultBackgroundColor = BackColor;
        Controls.Add(web);

        var menu = new ContextMenuStrip();
        menu.Items.Add("Play / Pause", null, (_, _) => SendCommand("toggle"));
        menu.Items.Add("Next", null, (_, _) => SendCommand("next"));
        menu.Items.Add("Previous", null, (_, _) => SendCommand("prev"));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Show window", null, (_, _) => ShowFromTray());
        menu.Items.Add("Reload", null, (_, _) => web.CoreWebView2?.Reload());
        menu.Items.Add(keepPlaying);
        menu.Items.Add(leanMode);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => Quit());

        tray.Icon = new Icon(Icon, SystemInformation.SmallIconSize);
        tray.Text = Program.AppName;
        tray.ContextMenuStrip = menu;
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowFromTray(); };
        tray.Visible = true;

        LoadState();
    }

    // ---- Startup -------------------------------------------------------------------------

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Native.UseDarkTitleBar(Handle, dark);
    }

    protected override async void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        try
        {
            await InitAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "The player could not start the Microsoft Edge WebView2 engine.\n\n" + ex.Message,
                Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            Quit();
        }
    }

    async Task InitAsync()
    {
        // Let tray commands start playback without a click in the page, and cap the disk cache at 150 MB.
        string arguments = "--autoplay-policy=no-user-gesture-required --disk-cache-size=157286400";
        // Chromium's low-end-device profile (smaller caches and heaps): about 125 MB less with the window open.
        // That profile also drops to 16-bit textures, which visibly dithers album art, so keep full colour.
        if (leanMode.Checked) arguments += " --enable-low-end-device-mode --disable-rgba-4444-textures";

        var options = new CoreWebView2EnvironmentOptions { AdditionalBrowserArguments = arguments };
        var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(DataDir, "WebView2"), options);
        await web.EnsureCoreWebView2Async(environment);
        var core = web.CoreWebView2;

        // Switch off the browser features a music player has no use for.
        var settings = core.Settings;
        settings.AreDevToolsEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.IsReputationCheckingRequired = false;

        core.NavigationStarting += OnNavigationStarting;
        core.NewWindowRequested += OnNewWindowRequested;
        core.WebMessageReceived += OnWebMessage;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.PermissionRequested += (_, e) => e.State = e.PermissionKind == CoreWebView2PermissionKind.Autoplay
            ? CoreWebView2PermissionState.Allow
            : CoreWebView2PermissionState.Deny;
        core.ProcessFailed += (_, e) =>
        {
            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited) core.Reload();
        };

        await core.AddScriptToExecuteOnDocumentCreatedAsync(PageScript);
        if (diagPath is not null) core.NavigationCompleted += OnDiagNavigationCompleted;
        // Started minimised: the window went to the tray before the engine existed, so apply that state now.
        if (!Visible) core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
        core.Navigate(HomeUrl);
    }

    // ---- Keeping the window on Apple's pages ---------------------------------------------

    static bool IsMusicHost(string host) =>
        host.Equals("music.apple.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".music.apple.com", StringComparison.OrdinalIgnoreCase);

    static bool IsAppleHost(string host) =>
        host.Equals("apple.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".apple.com", StringComparison.OrdinalIgnoreCase) ||
        host.Equals("icloud.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".icloud.com", StringComparison.OrdinalIgnoreCase);

    static bool IsWebUrl(string text, out Uri url) =>
        Uri.TryCreate(text, UriKind.Absolute, out url!) && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps);

    static void OpenInDefaultBrowser(Uri url) =>
        Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });

    void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (IsWebUrl(e.Uri, out var url) && !IsAppleHost(url.Host))
        {
            e.Cancel = true;
            OpenInDefaultBrowser(url);
        }
    }

    void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        if (!IsWebUrl(e.Uri, out var url)) return;

        if (IsMusicHost(url.Host))
        {
            e.Handled = true;
            web.CoreWebView2.Navigate(url.AbsoluteUri);
        }
        else if (!IsAppleHost(url.Host))
        {
            e.Handled = true;
            OpenInDefaultBrowser(url);
        }
        // Other Apple pages (sign-in) keep the default popup, which has to stay linked to the page that opened it.
    }

    // ---- Now playing and tray commands ---------------------------------------------------

    void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!IsWebUrl(e.Source, out var source) || !IsMusicHost(source.Host)) return;
        try
        {
            using var message = JsonDocument.Parse(e.TryGetWebMessageAsString());
            string title = message.RootElement.GetProperty("t").GetString() ?? "";
            string artist = message.RootElement.GetProperty("a").GetString() ?? "";
            string label = title.Length == 0 ? Program.AppName : artist.Length == 0 ? title : $"{title} · {artist}";
            Text = label;
            tray.Text = label.Length > 120 ? label[..120] : label;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or KeyNotFoundException or InvalidOperationException)
        {
            // Not a now-playing message from our own page script; nothing to show.
        }
    }

    void SendCommand(string command)
    {
        if (web.CoreWebView2 is { } core)
            _ = core.ExecuteScriptAsync($"window.__needle && window.__needle('{command}')");
    }

    // ---- Tray, window state, shutdown ----------------------------------------------------

    protected override void WndProc(ref Message m)
    {
        if ((uint)m.Msg == Program.ShowMessage)
        {
            ShowFromTray();
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == FormWindowState.Minimized) HideToTray();
        else restoreState = WindowState;
    }

    void HideToTray()
    {
        Hide();
        // With nothing on screen, stop rendering and let the engine hand memory back. Audio keeps playing.
        web.Visible = false;
        if (web.CoreWebView2 is { } core) core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
    }

    void ShowFromTray()
    {
        if (web.CoreWebView2 is { } core) core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
        web.Visible = true;
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = restoreState;
        Activate();
        Native.SetForegroundWindow(Handle);
    }

    void Quit()
    {
        quitting = true;
        Close();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (keepPlaying.Checked && !quitting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        SaveState();
        tray.Visible = false;
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            tray.ContextMenuStrip?.Dispose();
            tray.Dispose();
        }
        base.Dispose(disposing);
    }

    void LoadState()
    {
        if (!File.Exists(StatePath)) return;
        try
        {
            string[] parts = File.ReadAllText(StatePath).Split(',');
            var bounds = new Rectangle(int.Parse(parts[0]), int.Parse(parts[1]), int.Parse(parts[2]), int.Parse(parts[3]));
            if (Screen.AllScreens.Any(screen => screen.WorkingArea.IntersectsWith(bounds)))
            {
                StartPosition = FormStartPosition.Manual;
                Bounds = bounds;
            }
            if (parts[4] == "1") WindowState = FormWindowState.Maximized;
            keepPlaying.Checked = parts[5] == "1";
            if (parts.Length > 6) leanMode.Checked = parts[6] == "1";
        }
        catch (Exception ex) when (ex is IOException or FormatException or IndexOutOfRangeException or UnauthorizedAccessException)
        {
            // Unreadable or older state file: start with the default window.
        }
    }

    void SaveState()
    {
        var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        bool maximized = WindowState == FormWindowState.Maximized ||
                         (WindowState == FormWindowState.Minimized && restoreState == FormWindowState.Maximized);
        try
        {
            File.WriteAllText(StatePath, string.Join(',',
                bounds.X, bounds.Y, bounds.Width, bounds.Height,
                maximized ? 1 : 0, keepPlaying.Checked ? 1 : 0, leanMode.Checked ? 1 : 0));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Losing the saved window position is harmless.
        }
    }

    static bool SystemUsesDarkApps()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
    }

    // ---- Diagnostics ("--diag <file>") ---------------------------------------------------

    async void OnDiagNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        var core = web.CoreWebView2;
        core.NavigationCompleted -= OnDiagNavigationCompleted;
        var lines = new List<string>
        {
            $"webview2 runtime: {core.Environment.BrowserVersionString}",
            $"low-memory mode: {leanMode.Checked}",
            $"navigation: success={e.IsSuccess} http={e.HttpStatusCode} error={e.WebErrorStatus}",
        };
        try
        {
            string request = $"{{\"expression\":{JsonSerializer.Serialize(DiagScript)},\"awaitPromise\":true,\"returnByValue\":true}}";
            // The DRM module is fetched in the background on a first run, so give it up to a minute.
            for (int attempt = 1; attempt <= 12; attempt++)
            {
                await Task.Delay(5000);
                using var reply = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", request));
                string value = reply.RootElement.GetProperty("result").GetProperty("value").GetString() ?? "";
                lines.Add($"probe {attempt}: {value}");
                if (value.Contains("\"cdm\":\"loaded\"") && value.Contains("\"musickit\":true")) break;
            }
            // A picture of what the engine actually drew, saved next to the report.
            using var shot = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync(
                "Page.captureScreenshot", "{\"format\":\"jpeg\",\"quality\":85}"));
            File.WriteAllBytes(diagPath + ".jpg", shot.RootElement.GetProperty("data").GetBytesFromBase64());
        }
        catch (Exception ex)
        {
            lines.Add($"probe failed: {ex.GetType().Name}: {ex.Message}");
        }
        File.WriteAllLines(diagPath!, lines);
        Quit();
    }

    // ---- Scripts that run inside the page ------------------------------------------------

    /// <summary>Reports the current track to the host and exposes play/pause/skip for the tray menu.</summary>
    const string PageScript = """
        (() => {
          if (window.top !== window || !/(^|\.)music\.apple\.com$/.test(location.hostname)) return;

          const kit = () => {
            try { return window.MusicKit ? window.MusicKit.getInstance() : null; } catch { return null; }
          };

          const report = () => {
            const mk = kit();
            const item = mk && mk.nowPlayingItem;
            const meta = navigator.mediaSession && navigator.mediaSession.metadata;
            window.chrome.webview.postMessage(JSON.stringify({
              t: (item && item.title) || (meta && meta.title) || '',
              a: (item && item.artistName) || (meta && meta.artist) || '',
            }));
          };

          window.__needle = (command) => {
            const mk = kit();
            if (!mk) return;
            try {
              const result = command === 'next' ? mk.skipToNextItem()
                : command === 'prev' ? mk.skipToPreviousItem()
                : mk.isPlaying ? mk.pause() : mk.play();
              Promise.resolve(result).catch(() => {});
            } catch { /* nothing queued yet */ }
          };

          let tries = 0;
          const timer = setInterval(() => {
            const mk = kit();
            if (mk) {
              clearInterval(timer);
              mk.addEventListener('nowPlayingItemDidChange', report);
              report();
            } else if (++tries > 120) {
              clearInterval(timer);
            }
          }, 1000);
        })();
        """;

    const string DiagScript = """
        (async () => {
          const out = { url: location.href, title: document.title, bridge: typeof window.__needle === 'function', musickit: false, widevine: 'unavailable', cdm: 'not loaded' };
          try { out.musickit = !!(window.MusicKit && window.MusicKit.getInstance()); } catch { out.musickit = false; }
          try {
            const access = await navigator.requestMediaKeySystemAccess('com.widevine.alpha', [{
              initDataTypes: ['cenc'],
              audioCapabilities: [{ contentType: 'audio/mp4; codecs="mp4a.40.2"' }],
            }]);
            out.widevine = access.keySystem;
            await access.createMediaKeys();
            out.cdm = 'loaded';
          } catch (e) { out.cdm = String((e && e.message) || e); }
          return JSON.stringify(out);
        })()
        """;
}
