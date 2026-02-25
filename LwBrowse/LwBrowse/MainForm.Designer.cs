using Microsoft.Web.WebView2.WinForms;

namespace LwBrowse;

partial class MainForm
{
    private System.ComponentModel.IContainer? components = null;

    protected override void Dispose(bool disposing)
    {
        if (disposing) components?.Dispose();
        base.Dispose(disposing);
    }

    private void InitializeComponent()
    {
        components = new System.ComponentModel.Container();

        // ── navigation bar ────────────────────────────────────────────────────
        navPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 40,
            Padding = new Padding(4)
        };

        btnBack = new Button
        {
            Text = "◀",
            Size = new Size(32, 28),
            Location = new Point(4, 6),
            FlatStyle = FlatStyle.Flat,
            Enabled = false
        };
        btnBack.Click += BtnBack_Click;

        btnForward = new Button
        {
            Text = "▶",
            Size = new Size(32, 28),
            Location = new Point(40, 6),
            FlatStyle = FlatStyle.Flat,
            Enabled = false
        };
        btnForward.Click += BtnForward_Click;

        btnRefresh = new Button
        {
            Text = "⟳",
            Size = new Size(32, 28),
            Location = new Point(76, 6),
            FlatStyle = FlatStyle.Flat
        };
        btnRefresh.Click += BtnRefresh_Click;

        txtAddress = new TextBox
        {
            Location = new Point(114, 8),
            Height = 24,
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
        };
        txtAddress.KeyDown += TxtAddress_KeyDown;

        btnGo = new Button
        {
            Text = "Go",
            Size = new Size(44, 28),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            FlatStyle = FlatStyle.Flat
        };
        btnGo.Click += BtnGo_Click;

        btnSettings = new Button
        {
            Text = "⚙",
            Size = new Size(32, 28),
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            FlatStyle = FlatStyle.Flat
        };
        btnSettings.Click += BtnSettings_Click;

        navPanel.Controls.AddRange(new Control[] { btnBack, btnForward, btnRefresh, txtAddress, btnGo, btnSettings });
        navPanel.Resize += (_, _) => LayoutNavBar();

        // ── status strip ──────────────────────────────────────────────────────
        statusStrip = new StatusStrip();
        lblStatus = new ToolStripStatusLabel
        {
            Text = "⏳  Connecting to tunnel…",
            ForeColor = Color.DarkGray,
            TextAlign = ContentAlignment.MiddleLeft
        };
        statusStrip.Items.Add(lblStatus);

        // ── WebView2 ──────────────────────────────────────────────────────────
        webView2 = new WebView2
        {
            Dock = DockStyle.Fill,
            CreationProperties = null
        };

        // ── form ──────────────────────────────────────────────────────────────
        Text = "LwBrowse";
        ClientSize = new Size(1280, 800);
        MinimumSize = new Size(640, 480);

        Controls.Add(webView2);
        Controls.Add(navPanel);
        Controls.Add(statusStrip);

        // Trigger layout
        LayoutNavBar();
    }

    /// <summary>Position the address bar and buttons relative to the nav panel width.</summary>
    private void LayoutNavBar()
    {
        int right = navPanel.ClientSize.Width - 4;
        btnSettings.Location = new Point(right - 32, 6);
        btnGo.Location = new Point(right - 80, 6);
        txtAddress.Width = right - 80 - 114 - 4;
    }
}
