using HultUI;
using HultUI.Core.Localization;

using var app = new Application("Controls", 1100, 960);
Strings.Language = "en";
app.SetRoot(new Walk().Mount());
app.Run();
