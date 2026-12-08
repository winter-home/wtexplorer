using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;
using WtExplorer.Interop;

namespace WtExplorer.Hosting;

internal static class ItemMenu
{
    private const uint AppId = ShellMenu.LastId + 1;

    // 셸 확장은 메뉴를 얻고 채우는 동안 메시지를 돌릴 수 있어, 띄우기 직전에 아직 띄울지(isWanted)와 창이 남았는지를 다시 본다.
    public static async Task<bool> ShowAsync(HwndSource owner, byte[]? idList, POINT at, bool isExtended, string appItem, Func<bool> isWanted)
    {
        var menu = idList is null ? null : ShellMenu.Bind(idList);
        var handle = Native.CreatePopupMenu();
        if (handle == IntPtr.Zero)
        {
            Release(menu);
            return false;
        }

        HwndSourceHook hook = (IntPtr _, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) => Pass(menu, (uint)msg, wParam, lParam, ref handled);
        try
        {
            Native.InsertMenu(handle, 0, Native.MF_BYPOSITION | Native.MF_STRING, (UIntPtr)AppId, appItem);
            if (menu is not null)
            {
                Native.InsertMenu(handle, 1, Native.MF_BYPOSITION | Native.MF_SEPARATOR, UIntPtr.Zero, null);
                if (menu.QueryContextMenu(handle, 2, ShellMenu.FirstId, ShellMenu.LastId, Native.CMF_NORMAL | (isExtended ? Native.CMF_EXTENDEDVERBS : 0)) < 0)
                {
                    Native.DeleteMenu(handle, 1, Native.MF_BYPOSITION);
                    Release(menu);
                    menu = null;
                }
            }

            // 셸 확장이 메뉴를 채우는 동안 쌓인 입력(화살표·Enter)이 팝업에 먹히지 않게, 입력보다 낮은 우선순위로 미뤄 그 입력이 먼저 처리되게 한다.
            await Dispatcher.Yield(DispatcherPriority.Background);
            if (owner.IsDisposed || !isWanted())
            {
                return false;
            }

            // 하위 메뉴(보내기, TortoiseGit 등)와 직접 그리는 항목은 띄운 창이 받은 메뉴 메시지를 셸 메뉴에 넘겨야 채워진다.
            owner.AddHook(hook);
            uint chosen;
            try
            {
                chosen = (uint)Native.TrackPopupMenuEx(handle, Native.TPM_RETURNCMD | Native.TPM_RIGHTBUTTON, at.X, at.Y, owner.Handle, IntPtr.Zero);
            }
            finally
            {
                owner.RemoveHook(hook);
            }

            if (chosen == AppId)
            {
                return true;
            }

            // 파일 작업(삭제 등)이 끝날 때까지 화면이 멈추지 않게 늦게 끝나도 된다고 알린다(ShellMenu.Invoke와 같은 이유).
            if (menu is not null && chosen is >= ShellMenu.FirstId and <= ShellMenu.LastId)
            {
                ShellMenu.Invoke(menu, (IntPtr)(chosen - ShellMenu.FirstId), Native.CMIC_MASK_ASYNCOK, owner.Handle);
            }

            return false;
        }
        finally
        {
            Native.DestroyMenu(handle);
            Release(menu);
        }
    }

    private static IntPtr Pass(IContextMenu? menu, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg is not (Native.WM_INITMENUPOPUP or Native.WM_DRAWITEM or Native.WM_MEASUREITEM or Native.WM_MENUCHAR))
        {
            return IntPtr.Zero;
        }

        // 그리기·크기 메시지는 메뉴의 것(ODT_MENU)만 넘긴다. 창의 다른 직접 그리는 컨트롤 것일 수 있다.
        if (msg is Native.WM_DRAWITEM or Native.WM_MEASUREITEM && Marshal.ReadInt32(lParam) != Native.ODT_MENU)
        {
            return IntPtr.Zero;
        }

        if (menu is IContextMenu3 menu3)
        {
            var result = Marshal.AllocHGlobal(IntPtr.Size);
            try
            {
                Marshal.WriteIntPtr(result, IntPtr.Zero);
                if (menu3.HandleMenuMsg2(msg, wParam, lParam, result) == 0)
                {
                    handled = true;
                    return Marshal.ReadIntPtr(result);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(result);
            }
        }
        else if (menu is IContextMenu2 menu2 && msg != Native.WM_MENUCHAR && menu2.HandleMenuMsg(msg, wParam, lParam) == 0)
        {
            handled = true;
            return msg == Native.WM_INITMENUPOPUP ? IntPtr.Zero : 1;
        }

        return IntPtr.Zero;
    }

    private static void Release(IContextMenu? menu)
    {
        if (menu is not null)
        {
            Marshal.ReleaseComObject(menu);
        }
    }
}
