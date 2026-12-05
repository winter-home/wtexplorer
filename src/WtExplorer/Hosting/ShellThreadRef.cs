using System.Runtime.InteropServices;
using System.Windows.Threading;
using WtExplorer.Interop;

namespace WtExplorer.Hosting;

// 셸은 부른 스레드에 스레드 참조가 있어야 파일 작업(뷰의 삭제 등)을 다른 스레드에서 한다. 없으면 부른 스레드에서 끝까지 돌려 그동안 화면이 멈춘다.
// 작업 스레드는 이 참조를 쥐고 일한다. 쥔 채 프로세스가 끝나면 작업이 중간에 끊기므로 끝내기 전에 놓기를 기다린다.
internal sealed class ShellThreadRef
{
    private readonly IntPtr _count;
    private readonly int _idle;

    private ShellThreadRef(IntPtr count)
    {
        _count = count;
        _idle = Marshal.ReadInt32(count);
    }

    // 셸 뷰를 만들 스레드에서 부른다. 만들지 못하면 null이며 그 실행은 파일 작업 동안 멈춘다.
    // 참조 수를 담는 메모리와 참조는 놓지 않는다. 셸이 스레드에 둔 참조를 언제까지 쓸지 알 수 없다.
    public static ShellThreadRef? Start()
    {
        var count = Marshal.AllocHGlobal(sizeof(int));
        Marshal.WriteInt32(count, 0);
        if (Native.SHCreateThreadRef(count, out var reference) != 0 || Native.SHSetThreadRef(reference) != 0)
        {
            return null;
        }

        return new ShellThreadRef(count);
    }

    // 작업 스레드가 이 스레드에 맡기는 일(COM 호출, 창 메시지)을 처리하며 기다린다. 막고 기다리면 작업 스레드가 그 일을 기다리느라 참조를 놓지 못한다.
    public void WaitForRelease()
    {
        if (Marshal.ReadInt32(_count) <= _idle)
        {
            return;
        }

        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) =>
        {
            if (Marshal.ReadInt32(_count) <= _idle)
            {
                frame.Continue = false;
            }
        }, Dispatcher.CurrentDispatcher);
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }
}
