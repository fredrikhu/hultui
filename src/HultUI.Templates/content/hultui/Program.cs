using HultUI;
using HultUI.Core.Styling;
using HultUIApp._1;

using var app = new Application("HultUIApp.1", 800, 600);

// Light or dark, and high contrast, as the desktop is set, also when that changes.
void FollowDesktop() => app.Theme = Theme.For(app.DesktopColorScheme, app.DesktopContrast);
FollowDesktop();
app.DesktopSettingsChanged += FollowDesktop;

app.SetRoot(new MainView().Mount());
app.Run();
