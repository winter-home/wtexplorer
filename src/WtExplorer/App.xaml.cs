using System.Windows;
using Microsoft.Win32;
using WtExplorer.Core;
using WtExplorer.Interop;
using WtExplorer.WindowFrame;

namespace WtExplorer;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var dark = e.Args.Contains("--dark") || (!e.Args.Contains("--light") && SystemUsesDarkApps());

        // 뷰 창이 만들어지기 전에 정해야 내장 뷰가 같은 모드로 생성된다.
        Native.SetPreferredAppMode(dark ? Native.APPMODE_FORCEDARK : Native.APPMODE_FORCELIGHT);
        Native.FlushMenuThemes();
        ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri($"/WtExplorer;component/Theme/{(dark ? "Dark" : "Light")}.xaml", UriKind.Relative),
        });

        // 프로필 폴더를 찾지 못하면 빈 문자열이 온다. 기본 탭 경로가 비면 작업 공간을 만들 수 없으므로 항상 있는 내 PC로 대신한다.
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var defaults = home.Length > 0
            ? new WorkspaceDefaults("기본", GroupColor.Blue, home, System.IO.Path.GetFileName(home))
            : new WorkspaceDefaults("기본", GroupColor.Blue, "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", "내 PC");
        new MainWindow(dark, new Workspace(defaults)).Show();
    }

    private static bool SystemUsesDarkApps()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
    }
}
