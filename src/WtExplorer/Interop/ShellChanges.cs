using System.Runtime.InteropServices;

namespace WtExplorer.Interop;

// 셸이 알리는 폴더의 이름 바뀜·지워짐을 창의 메시지로 받는다. 내장한 뷰는 보던 폴더가 바뀌어도 밖에 알리지 않는다.
internal sealed class ShellChanges : IDisposable
{
    private const int SHCNRF_InterruptLevel = 0x0001;
    private const int SHCNRF_ShellLevel = 0x0002;
    private const int SHCNRF_RecursiveInterrupt = 0x1000;
    private const int SHCNRF_NewDelivery = 0x8000;
    private const int SHCNE_RMDIR = 0x00000010;
    private const int SHCNE_RENAMEFOLDER = 0x00020000;

    private readonly IntPtr _root;
    private readonly uint _id;

    // 뿌리(바탕 화면) 아래 전체에서 셸을 거친 변경을 받는다. 보는 탭의 폴더가 어디에 있든 그 상위의 변경까지 받아야 한다.
    // 다른 프로그램(명령 줄 등)이 한 변경은 셸이 감시하는 폴더(뷰가 보이는 폴더, 탐색 창에서 펼친 폴더)의 것만 오고, 그것도 함께 받는다.
    // 이 등록이 드라이브 전체를 감시하지는 않는다(실행으로 확인). 아무도 보지 않는 폴더를 다른 프로그램이 바꾸면 놓친다.
    public ShellChanges(IntPtr hwnd, uint message)
    {
        _root = Marshal.AllocCoTaskMem(sizeof(ushort));
        Marshal.WriteInt16(_root, 0);
        var entry = new SHChangeNotifyEntry { Pidl = _root, Recursive = true };
        _id = SHChangeNotifyRegister(hwnd, SHCNRF_ShellLevel | SHCNRF_NewDelivery | SHCNRF_InterruptLevel | SHCNRF_RecursiveInterrupt, SHCNE_RMDIR | SHCNE_RENAMEFOLDER, message, 1, ref entry);
    }

    // 받은 메시지가 알린 변경이다. 이름이 바뀌었으면 To가 새 위치이고, 지워졌으면 To가 null이다.
    public static (byte[] From, byte[]? To)? Read(IntPtr wParam, IntPtr lParam)
    {
        var locked = SHChangeNotification_Lock(wParam, (uint)(long)lParam, out var pidls, out var kind);
        if (locked == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var from = Copy(Marshal.ReadIntPtr(pidls));
            return (kind & SHCNE_RENAMEFOLDER) != 0 ? (from, Copy(Marshal.ReadIntPtr(pidls, IntPtr.Size)))
                : (kind & SHCNE_RMDIR) != 0 ? (from, null)
                : null;
        }
        finally
        {
            SHChangeNotification_Unlock(locked);
        }
    }

    public void Dispose()
    {
        if (_id != 0)
        {
            SHChangeNotifyDeregister(_id);
        }

        Marshal.FreeCoTaskMem(_root);
    }

    private static byte[] Copy(IntPtr pidl)
    {
        var idList = new byte[Native.ILGetSize(pidl)];
        Marshal.Copy(pidl, idList, 0, idList.Length);
        return idList;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SHChangeNotifyEntry
    {
        public IntPtr Pidl;
        [MarshalAs(UnmanagedType.Bool)] public bool Recursive;
    }

    [DllImport("shell32.dll")]
    private static extern uint SHChangeNotifyRegister(IntPtr hwnd, int sources, int events, uint message, int count, ref SHChangeNotifyEntry entry);

    [DllImport("shell32.dll")]
    private static extern bool SHChangeNotifyDeregister(uint id);

    [DllImport("shell32.dll")]
    private static extern IntPtr SHChangeNotification_Lock(IntPtr change, uint process, out IntPtr pidls, out int kind);

    [DllImport("shell32.dll")]
    private static extern bool SHChangeNotification_Unlock(IntPtr locked);
}
