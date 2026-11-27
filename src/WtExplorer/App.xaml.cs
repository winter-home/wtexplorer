using System.IO;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using WtExplorer.Core;
using WtExplorer.Interop;
using WtExplorer.WindowFrame;

namespace WtExplorer;

public partial class App : Application
{
    private SessionAutoSave? _autoSave;
    private MainWindow? _window;
    private ResourceDictionary? _colors;
    private bool _dark;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 키 포커스는 대개 내장 뷰(다른 창)에 있다. 기본값에서는 그때 연 메뉴가 키를 받지 못한다.
        // 창을 만들기 전에 정해야 한다. 메뉴의 창도 이 값을 따른다.
        HwndSource.DefaultAcquireHwndFocusInMenuMode = false;

        // 실행 인자로 모드를 정했으면 시스템을 따라가지 않는다.
        var dark = e.Args.Contains("--dark");
        if (!dark && !e.Args.Contains("--light"))
        {
            // 값을 읽기 전에 구독해야 시작하는 사이에 바뀐 모드를 놓치지 않는다.
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            dark = SystemUsesDarkApps();
        }

        // 뷰 창이 만들어지기 전에 정해야 내장 뷰가 같은 모드로 생성된다.
        ApplyMode(dark);

        // 기본 탭 경로는 뷰가 탐색을 마치고 알려 주는 경로와 같은 표기여야 한다. 모델이 기본 위치의 탭을 경로로 알아본다.
        // 프로필 폴더를 찾지 못하면 빈 문자열이 온다. 기본 탭 경로가 비면 작업 공간을 만들 수 없으므로 항상 있는 내 PC로 대신한다.
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var defaults = home.Length > 0
            ? new WorkspaceDefaults("그룹", GroupColor.Blue, home, Path.GetFileName(home))
            : new WorkspaceDefaults("그룹", GroupColor.Blue, "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", "내 PC");

        var store = OpenSessionStore(e.Args, out var restored);
        var workspace = new Workspace(defaults, restored?.Workspace);
        _window = new MainWindow(_dark, workspace, restored?.Window, restored?.TreeWidth);
        if (store is not null)
        {
            _autoSave = new SessionAutoSave(workspace, store, _window.CapturePlacement, _window.ReadTreeWidth);
        }

        // 창이 닫힌 뒤에도 종료 처리 전에 대기하던 모드 알림이 처리될 수 있다. 닫힌 창에는 적용하지 않는다.
        _window.Closed += (_, _) => _window = null;
        _window.Show();
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        // 설정 변경을 알린 쪽이 응답을 기다리는 동안 불리므로 전환은 뒤로 미룬다.
        Dispatcher.BeginInvoke(() =>
        {
            var dark = SystemUsesDarkApps();
            if (dark != _dark)
            {
                ApplyMode(dark);
            }
        });
    }

    private void ApplyMode(bool dark)
    {
        _dark = dark;
        Native.SetPreferredAppMode(dark ? Native.APPMODE_FORCEDARK : Native.APPMODE_FORCELIGHT);
        Native.FlushMenuThemes();
        ThemeMode = dark ? ThemeMode.Dark : ThemeMode.Light;

        // 색 사전만 바꿔 끼운다. 앱 리소스에는 치수 사전과 Fluent 테마가 넣은 사전이 함께 있다.
        // 새 사전을 넣은 뒤에 이전 사전을 뺀다. 먼저 빼면 색 키가 비는 사이에 화면이 기본색으로 한 번 그려진다.
        var colors = new ResourceDictionary
        {
            Source = new Uri($"/WtExplorer;component/Theme/{(dark ? "Dark" : "Light")}.xaml", UriKind.Relative),
        };
        Resources.MergedDictionaries.Add(colors);
        if (_colors is not null)
        {
            Resources.MergedDictionaries.Remove(_colors);
        }

        _colors = colors;

        // 창은 프로세스의 모드를 바꾼 뒤에 맞춘다. 내장 뷰는 다시 그릴 때 프로세스의 모드를 읽는다.
        // 색 사전도 먼저 바뀌어 있어야 한다. 탐색 창은 이때 색 토큰을 읽어 트리에 넣는다.
        _window?.ApplyMode(dark);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _autoSave?.Save();
        base.OnExit(e);
    }

    // 로그오프·시스템 종료에서는 종료 처리가 끝나기 전에 프로세스가 끝날 수 있어 알림을 받은 자리에서 쓴다.
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        // 고치던 그룹 이름은 창이 닫힐 때 적용되는데, 여기서는 창이 닫히기 전에 쓴다.
        _window?.CommitRename();
        _autoSave?.Save();
        base.OnSessionEnding(e);
    }

    // 저장소를 열지 못하면 null을 돌려준다. 그 실행은 기본 작업 공간으로 시작하고 저장하지 않는다.
    // 읽어 보지 못한 세션을 기본 상태로 덮지 않기 위해서다(docs/wiki/session.md).
    private static SessionStore? OpenSessionStore(string[] args, out SessionState? restored)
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
