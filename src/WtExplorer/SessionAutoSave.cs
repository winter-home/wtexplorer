using System.IO;
using System.Windows.Threading;
using WtExplorer.Core;

namespace WtExplorer;

internal sealed class SessionAutoSave
{
    private static readonly TimeSpan QuietTime = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Period = TimeSpan.FromMinutes(1);

    private readonly Workspace _workspace;
    private readonly SessionStore _store;
    private readonly Func<WindowPlacement?> _window;
    private readonly Func<int> _treeWidth;
    private readonly Func<GitPanelState> _gitPanel;
    private readonly DispatcherTimer _afterChange = new() { Interval = QuietTime };
    private readonly DispatcherTimer _periodic = new() { Interval = Period };
    private bool _isStopped;

    public SessionAutoSave(Workspace workspace, SessionStore store, Func<WindowPlacement?> window, Func<int> treeWidth, Func<GitPanelState> gitPanel)
    {
        _workspace = workspace;
        _store = store;
        _window = window;
        _treeWidth = treeWidth;
        _gitPanel = gitPanel;

        // 탐색 한 번에도 변경 알림이 여러 번 오므로 잠잠해진 뒤에 한 번 쓴다.
        _afterChange.Tick += (_, _) =>
        {
            _afterChange.Stop();
            Save();
        };
        workspace.Changed += (_, _) =>
        {
            _afterChange.Stop();
            if (!_isStopped)
            {
                _afterChange.Start();
            }
        };

        // 주기 저장은 직전 쓰기가 실패했거나 변경 알림을 놓친 경우를 메운다. 내용이 같으면 저장소가 쓰지 않는다.
        _periodic.Tick += (_, _) => Save();
        _periodic.Start();
    }

    // 세션 폴더의 잠금을 놓기 전에 부른다. 시작한 타이머는 디스패처가 쥐고 있어 참조를 버려도 계속 돈다.
    public void Stop()
    {
        _isStopped = true;
        _afterChange.Stop();
        _periodic.Stop();
    }

    // 저장 실패는 여기서 삼킨다. 저장이 안 돼도 앱은 계속 쓸 수 있어야 하고, 다음 저장이 다시 시도한다.
    public void Save()
    {
        try
        {
            _store.Save(new SessionState(_workspace.ToState(), _window(), _treeWidth(), _gitPanel()));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
