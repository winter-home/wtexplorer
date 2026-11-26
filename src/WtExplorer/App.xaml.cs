using System.IO;
using System.Windows;
using Microsoft.Win32;
using WtExplorer.Core;
using WtExplorer.Interop;
using WtExplorer.WindowFrame;

namespace WtExplorer;

public partial class App : Application
{
    private SessionAutoSave? _autoSave;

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
            ? new WorkspaceDefaults("기본", GroupColor.Blue, home, Path.GetFileName(home))
            : new WorkspaceDefaults("기본", GroupColor.Blue, "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", "내 PC");

        var store = OpenSessionStore(e.Args, out var restored);
        var workspace = new Workspace(defaults, restored);
        if (store is not null)
        {
            _autoSave = new SessionAutoSave(workspace, store);
        }

        new MainWindow(dark, workspace).Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _autoSave?.Save();
        base.OnExit(e);
    }

    // 로그오프·시스템 종료에서는 종료 처리가 끝나기 전에 프로세스가 끝날 수 있어 알림을 받은 자리에서 쓴다.
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _autoSave?.Save();
        base.OnSessionEnding(e);
    }

    // 저장소를 열지 못하면 null을 돌려준다. 그 실행은 기본 작업 공간으로 시작하고 저장하지 않는다.
    // 읽어 보지 못한 세션을 기본 상태로 덮지 않기 위해서다(docs/wiki/session.md).
    private static SessionStore? OpenSessionStore(string[] args, out WorkspaceState? restored)
    {
        restored = null;
        try
        {
            return SessionDirectory(args) is { } directory ? SessionStore.Open(directory, out restored) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    // 세션 폴더 인자를 줬는데 값을 알 수 없으면 null을 돌려준다.
    // 기본 폴더로 넘어가면 실제 세션을 건드리지 않으려고 준 인자가 실제 세션을 열게 된다.
    private static string? SessionDirectory(string[] args)
    {
        const string option = "--session-dir";
        var index = Array.FindIndex(args, arg => arg.StartsWith(option, StringComparison.Ordinal));
        if (index < 0)
        {
            return SessionStore.DefaultDirectory;
        }

        var value = args.ElementAtOrDefault(index + 1);
        return args[index] == option && value is not null && !value.StartsWith("--", StringComparison.Ordinal) ? value : null;
    }

    private static bool SystemUsesDarkApps()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
    }
}
