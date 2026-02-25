namespace LwBrowse;

/// <summary>
/// Modal dialog for editing server URL, auth key, and home page.
/// </summary>
public sealed class SettingsForm : Form
{
    private readonly BrowserSettings _settings;

    private Label lblServerUrl = null!;
    private TextBox txtServerUrl = null!;
    private Label lblAuthKey = null!;
    private TextBox txtAuthKey = null!;
    private Label lblHomePage = null!;
    private TextBox txtHomePage = null!;
    private Label lblPort = null!;
    private NumericUpDown nudPort = null!;
    private Button btnSave = null!;
    private Button btnCancel = null!;
    private Label lblHint = null!;

    public SettingsForm(BrowserSettings settings)
    {
        _settings = settings;
        InitForm();
        LoadValues();
    }

    private void LoadValues()
    {
        txtServerUrl.Text = _settings.ServerUrl;
        txtAuthKey.Text = _settings.AuthKey;
        txtHomePage.Text = _settings.HomePage;
        nudPort.Value = _settings.LocalProxyPort;
    }

    private void SaveValues()
    {
        _settings.ServerUrl = txtServerUrl.Text.Trim();
        _settings.AuthKey = txtAuthKey.Text.Trim();
        _settings.HomePage = txtHomePage.Text.Trim();
        _settings.LocalProxyPort = (int)nudPort.Value;
        _settings.Save();
    }

    private void InitForm()
    {
        Text = "LwBrowse – Settings";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(440, 280);

        int labelW = 100, ctrlX = 110, ctrlW = 310, rowH = 32, y = 16;

        lblServerUrl = new Label { Text = "Server WSS URL:", Location = new Point(8, y + 3), Size = new Size(labelW, 20) };
        txtServerUrl = new TextBox { Location = new Point(ctrlX, y), Size = new Size(ctrlW, 24) };
        y += rowH;

        lblAuthKey = new Label { Text = "Auth Key:", Location = new Point(8, y + 3), Size = new Size(labelW, 20) };
        txtAuthKey = new TextBox
        {
            Location = new Point(ctrlX, y), Size = new Size(ctrlW, 24),
            PasswordChar = '●'
        };
        y += rowH;

        lblHomePage = new Label { Text = "Home Page:", Location = new Point(8, y + 3), Size = new Size(labelW, 20) };
        txtHomePage = new TextBox { Location = new Point(ctrlX, y), Size = new Size(ctrlW, 24) };
        y += rowH;

        lblPort = new Label { Text = "Proxy Port:", Location = new Point(8, y + 3), Size = new Size(labelW, 20) };
        nudPort = new NumericUpDown
        {
            Location = new Point(ctrlX, y), Size = new Size(90, 24),
            Minimum = 1024, Maximum = 65535
        };
        y += rowH + 8;

        lblHint = new Label
        {
            Text = "Changes take effect after restarting LwBrowse.",
            Location = new Point(8, y), Size = new Size(424, 20),
            ForeColor = Color.Gray, Font = new Font(Font.FontFamily, 8f)
        };
        y += 28;

        btnSave = new Button { Text = "Save", Location = new Point(256, y), Size = new Size(80, 28), DialogResult = DialogResult.OK };
        btnCancel = new Button { Text = "Cancel", Location = new Point(344, y), Size = new Size(80, 28), DialogResult = DialogResult.Cancel };

        btnSave.Click += (_, _) => { SaveValues(); Close(); };
        btnCancel.Click += (_, _) => Close();
        AcceptButton = btnSave;
        CancelButton = btnCancel;

        Controls.AddRange(new Control[]
        {
            lblServerUrl, txtServerUrl,
            lblAuthKey,   txtAuthKey,
            lblHomePage,  txtHomePage,
            lblPort,      nudPort,
            lblHint,
            btnSave,      btnCancel
        });
    }
}
