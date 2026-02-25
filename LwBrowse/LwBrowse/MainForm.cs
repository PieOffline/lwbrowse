using LwBrowse.Proxy;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LwBrowse;

/// <summary>
/// Main browser window.
///
/// On startup it:
///   1. Creates a LocalProxy that listens on 127.0.0.1:<port>.
///   2. Initialises WebView2 with --proxy-server pointing at that local proxy.
///   3. Connects the ObfsTunnel WebSocket to the configured relay server.
///
/// All traffic from WebView2 flows:
///   WebView2  →  LocalProxy (plain TCP, localhost only)
///             →  ObfsTunnel (WebSocket over TLS to relay)
///             →  Relay server  →  Internet
/// </summary>
public sealed partial class MainForm : Form
{
    private readonly BrowserSettings _settings;
    private readonly ObfsTunnel _tunnel;
    private LocalProxy? _proxy;

    private WebView2 webView2 = null!;
    private Panel navPanel = null!;
    private Button btnBack = null!;
    private Button btnForward = null!;
    private Button btnRefresh = null!;
    private TextBox txtAddress = null!;
    private Button btnGo = null!;
    private Button btnSettings = null!;
    private StatusStrip statusStrip = null!;
    private ToolStripStatusLabel lblStatus = null!;

    public MainForm(BrowserSettings settings)
    {
        _settings = settings;
        _tunnel = new ObfsTunnel();
        _tunnel.ConnectionChanged += OnTunnelConnectionChanged;

        InitializeComponent();
        _ = InitAsync();
    }

    // ── async startup ─────────────────────────────────────────────────────────

    private async Task InitAsync()
    {
        // Start the local proxy on a background thread
        _proxy = new LocalProxy(_tunnel);
        _ = Task.Run(() => _proxy.StartAsync(_settings.LocalProxyPort));

        // Initialise WebView2 with the local proxy
        var envOptions = new CoreWebView2EnvironmentOptions
        {
            // Tell Chromium to route ALL traffic through our local proxy.
            // The proxy is HTTP CONNECT-capable so HTTPS works transparently.
            AdditionalBrowserArguments =
                $"--proxy-server=http://127.0.0.1:{_settings.LocalProxyPort} " +
                "--proxy-bypass-list=<-loopback>"
        };

        var env = await CoreWebView2Environment.CreateAsync(
            browserExecutableFolder: null,
            userDataFolder: Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "LwBrowse", "WebView2Cache"),
            options: envOptions);

        await webView2.EnsureCoreWebView2Async(env);

        webView2.CoreWebView2.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            webView2.CoreWebView2.Navigate(e.Uri);
        };
        webView2.CoreWebView2.DocumentTitleChanged += (_, _) =>
            Text = webView2.CoreWebView2.DocumentTitle + " – LwBrowse";
        webView2.NavigationCompleted += (_, _) => UpdateNavButtons();
        webView2.NavigationStarting += (_, e) =>
        {
            if (InvokeRequired) Invoke(() => txtAddress.Text = e.Uri);
            else txtAddress.Text = e.Uri;
        };

        // Connect the tunnel (fire-and-forget; it auto-reconnects on failure)
        _ = _tunnel.ConnectAsync(_settings.ServerUrl, _settings.AuthKey);

        webView2.CoreWebView2.Navigate(_settings.HomePage);
    }

    // ── tunnel status ─────────────────────────────────────────────────────────

    private void OnTunnelConnectionChanged(object? sender, bool connected)
    {
        if (InvokeRequired) { Invoke(() => OnTunnelConnectionChanged(sender, connected)); return; }
        if (connected)
        {
            lblStatus.Text = "🟢  Tunnel connected";
            lblStatus.ForeColor = Color.DarkGreen;
        }
        else
        {
            lblStatus.Text = "🔴  Tunnel disconnected – reconnecting…";
            lblStatus.ForeColor = Color.DarkRed;
        }
    }

    // ── navigation helpers ────────────────────────────────────────────────────

    private void Navigate(string url)
    {
        if (!url.Contains("://")) url = "https://" + url;
        txtAddress.Text = url;
        webView2.CoreWebView2?.Navigate(url);
    }

    private void UpdateNavButtons()
    {
        if (InvokeRequired) { Invoke(UpdateNavButtons); return; }
        btnBack.Enabled = webView2.CoreWebView2?.CanGoBack ?? false;
        btnForward.Enabled = webView2.CoreWebView2?.CanGoForward ?? false;
    }

    // ── event handlers ────────────────────────────────────────────────────────

    private void BtnBack_Click(object? s, EventArgs e) => webView2.CoreWebView2?.GoBack();
    private void BtnForward_Click(object? s, EventArgs e) => webView2.CoreWebView2?.GoForward();
    private void BtnRefresh_Click(object? s, EventArgs e) => webView2.CoreWebView2?.Reload();
    private void BtnGo_Click(object? s, EventArgs e) => Navigate(txtAddress.Text.Trim());

    private void TxtAddress_KeyDown(object? s, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Enter)
        {
            e.SuppressKeyPress = true;
            Navigate(txtAddress.Text.Trim());
        }
    }

    private void BtnSettings_Click(object? s, EventArgs e)
    {
        using var dlg = new SettingsForm(_settings);
        if (dlg.ShowDialog(this) == DialogResult.OK)
            MessageBox.Show("Settings saved. Please restart LwBrowse for changes to take effect.",
                "LwBrowse", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _proxy?.Dispose();
        _tunnel.Dispose();
        base.OnFormClosing(e);
    }
}
