namespace WtExplorer.Hosting;

// UI 스레드에서 셸 호출·알림 처리·따라가기 판정이 진행 중인 수다. 창과 뷰는 모두 UI 스레드 하나에 있어 프로세스에 하나다.
// 셸 호출은 메시지를 돌려 그 사이 다른 뷰의 따라가기 다시 시키기가 돌 수 있고, 그때 옛 곳을 시키면 셸이 상자를 한 번 더 띄운다.
internal static class ShellWork
{
    private static int _depth;

    public static bool IsBusy => _depth > 0;

    public static void Enter() => _depth++;

    public static void Exit() => _depth--;

    public static void Run(Action action)
    {
        Enter();
        try
        {
            action();
        }
        finally
        {
            Exit();
        }
    }
}
