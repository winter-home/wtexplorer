using System.Windows;
using Microsoft.Win32;
using WtExplorer.Interop;

namespace WtExplorer;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var dark = e.Args.Contains("--dark") || (!e.Args.Contains("--light") && SystemUsesDarkApps());
        var frames = e.Args.Contains("--frames");

        // 뷰 창이 만들어지기 전에 정해야 내장 뷰가 같은 모드로 생성된다.
        Native.SetPreferredAppMode(dark ? Native.APPMODE_FORCEDARK : Native.APPMODE_FORCELIGHT);
        Native.FlushMenuThemes();
        ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;

        new MainWindow(dark, frames).Show();
    }

    private static bool SystemUsesDarkApps()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
    }
}
