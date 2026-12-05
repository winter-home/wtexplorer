using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using WtExplorer.Core;
using WtExplorer.Dialogs;
using WtExplorer.Hosting;
using WtExplorer.Interop;
using WtExplorer.WindowFrame;

namespace WtExplorer;

public partial class App : Application
{
    private SessionAutoSave? _autoSave;
    private ShellThreadRef? _shellRef;
    private SingleInstance? _instance;
    private MainWindow? _window;
    private ResourceDictionary? _colors;
    private bool _dark;
    private bool _isShown;
    private bool _isTold;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => ErrorLog.Write((Exception)e.ExceptionObject, "백그라운드 스레드");
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            ErrorLog.Write(e.Exception, "작업");
            e.SetObserved();
        };

        var args = LaunchArgs.Parse(e.Args, DefaultSessionDirectory(), Environment.CurrentDirectory);

        // 세션 폴더를 알 수 없는 실행은 저장하지 않으므로 다른 실행과 겹쳐도 된다.
        var sessionDirectory = args.SessionDirectory;
        var outcome = SingleInstance.Outcome.Unavailable;
        if (sessionDirectory is not null)
        {
            _instance = SingleInstance.Claim(sessionDirectory, args.Paths, out outcome);
        }

        if (outcome == SingleInstance.Outcome.Forwarded)
        {
            Shutdown();
            return;
        }

        // 맡지 못한 세션 폴더에는 쓰지 않는다. 오류 기록도 맡은 폴더에만 남긴다.
        if (outcome == SingleInstance.Outcome.Unavailable)
        {
            sessionDirectory = null;
        }

        ErrorLog.Start(outcome == SingleInstance.Outcome.Owned ? sessionDirectory : null);

        // 창을 만들기 전에 받기 시작한다. 받은 것은 이 시작 처리가 끝나 창이 있을 때 처리된다.
        // 시작이 오래 걸려도 보낸 쪽이 시간을 넘기지 않게 곧바로 받는다. 받은 뒤 시작이 실패하면 그 경로는 열리지 않는다.
        _instance?.Listen(paths => Dispatcher.BeginInvoke(() => _window?.Receive(paths)));

        // 키 포커스는 대개 내장 뷰(다른 창)에 있다. 기본값에서는 그때 연 메뉴가 키를 받지 못한다.
        // 창을 만들기 전에 정해야 한다. 메뉴의 창도 이 값을 따른다.
        HwndSource.DefaultAcquireHwndFocusInMenuMode = false;

        // 실행 인자로 모드를 정했으면 시스템을 따라가지 않는다.
        if (args.Dark is not { } dark)
        {
            // 값을 읽기 전에 구독해야 시작하는 사이에 바뀐 모드를 놓치지 않는다.
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            dark = SystemUsesDarkApps();
        }

        // 뷰 창이 만들어지기 전에 정해야 내장 뷰가 같은 모드로 생성된다.
        ApplyMode(dark);

        if (outcome == SingleInstance.Outcome.Refused)
        {
            ConfirmDialog.Tell(null, "WtExplorer", "같은 세션을 쓰는 WtExplorer가 이미 실행 중이지만 응답하지 않거나 다른 권한·다른 로그인 세션에서 실행되어 넘기지 못했습니다.");
            Shutdown();
            return;
        }

        // 기본 탭 경로는 뷰가 탐색을 마치고 알려 주는 경로와 같은 표기여야 한다. 모델이 기본 위치의 탭을 경로로 알아본다.
        // 프로필 폴더를 찾지 못하면 빈 문자열이 온다. 기본 탭 경로가 비면 작업 공간을 만들 수 없으므로 항상 있는 내 PC로 대신한다.
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var defaults = home.Length > 0
            ? new WorkspaceDefaults("그룹", GroupColor.Blue, home, Path.GetFileName(home))
            : new WorkspaceDefaults("그룹", GroupColor.Blue, "::{20D04FE0-3AEA-1069-A2D8-08002B30309D}", "내 PC");

        _shellRef = ShellThreadRef.Start();

        var store = OpenSessionStore(sessionDirectory, out var restored);
        var workspace = new Workspace(defaults, restored?.Workspace);
        _window = new MainWindow(_dark, workspace, restored?.Window, restored?.TreeWidth);
        if (store is not null)
        {
            _autoSave = new SessionAutoSave(workspace, store, _window.CapturePlacement, _window.ReadTreeWidth);
        }

        // 창이 닫힌 뒤에도 종료 처리 전에 대기하던 모드 알림이 처리될 수 있다. 닫힌 창에는 적용하지 않는다.
        _window.Closed += (_, _) =>
        {
            _window = null;
            _instance?.StopListening();
        };
        _window.Show();
        _isShown = true;

        // 경로는 복원한 세션 위에 새 탭으로 연다.
        _window.OpenPaths(args.Paths);
    }

    // UI 스레드의 예외는 남기고 계속 실행한다. 셸 연동 하나가 실패했다고 열린 탭과 저장을 잃지 않게 한다.
    // 창을 띄우기 전이면 이어 갈 수 없어 알리고 끝낸다. 알림은 실행마다 한 번이다. 같은 예외가 그릴 때마다 날 수 있다.
    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        var where = ErrorLog.Write(e.Exception, "UI 스레드") ? $"\n\n기록: {ErrorLog.FilePath}" : "";
        e.Handled = true;
        if (!_isShown)
        {
            // 알림이 떠 있는 동안 난 다음 예외는 다시 알리지 않는다(기록도 이미 멈춰 남지 않는다). 끝내면 사용자가 읽기 전에 알림이 닫힌다. 알림을 닫으면 끝낸다.
            if (_isTold)
            {
                return;
            }

            _isTold = true;

            // 받아 대기 중인 경로를 만들다 만 창이 처리하지 않게 먼저 끊는다. 폴더를 놓는 동안 받기 작업을 기다리며 메시지가 돌 수 있다.
            _window = null;

            // 알림이 떠 있는 동안 뜬 실행이 이 세션 폴더를 이어받아 넘기려던 경로를 열게 한다. 이 실행에는 열 창이 없다.
            // 저장하지 않는다. 이 실행은 복원한 세션을 바꾸지 않았다.
            ReleaseSessionFolder(save: false);

            // 알림이 유일한 창이라 닫힐 때 종료 코드 0으로 끝나지 않게 한다.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            ConfirmDialog.Tell(null, "WtExplorer", "시작하는 중에 예기치 못한 오류가 나서 끝냅니다." + where);
            Shutdown(1);
        }
        else if (!_isTold && _window is not null)
        {
            _isTold = true;
            ConfirmDialog.Tell(_window, "WtExplorer", "예기치 못한 오류가 났지만 계속 실행합니다." + where);
        }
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
        ReleaseSessionFolder(save: true);

        // 세션 폴더를 놓은 뒤에 기다린다. 기다리는 동안 새 실행이 세션을 이어받아 창을 띄울 수 있다.
        _shellRef?.WaitForRelease();
        base.OnExit(e);
    }

    // 저장과 오류 기록을 모두 멈춘 뒤에 잠금을 놓는다. 놓은 뒤에 쓰면 그 폴더를 이어받은 실행의 파일을 덮는다.
    private void ReleaseSessionFolder(bool save)
    {
        if (save)
        {
            _autoSave?.Save();
        }

        _autoSave?.Stop();
        _autoSave = null;
        ErrorLog.Stop();
        _instance?.Dispose();
        _instance = null;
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
    private static SessionStore? OpenSessionStore(string? directory, out SessionState? restored)
    {
        restored = null;
        try
        {
            return directory is not null ? SessionStore.Open(directory, out restored) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    // 찾지 못하면 null이다. 그 실행은 저장하지 않는다.
    private static string? DefaultSessionDirectory()
    {
        try
        {
            return SessionStore.DefaultDirectory;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static bool SystemUsesDarkApps()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
    }
}
