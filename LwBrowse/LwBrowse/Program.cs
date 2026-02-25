using LwBrowse;

// Enable Windows visual styles and set default font
Application.EnableVisualStyles();
Application.SetCompatibleTextRenderingDefault(false);
Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);

var settings = BrowserSettings.Load();
var form = new MainForm(settings);
Application.Run(form);
