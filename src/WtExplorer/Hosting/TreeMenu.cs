using System.Runtime.InteropServices;
using WtExplorer.Interop;

namespace WtExplorer.Hosting;

// 탐색 창 항목의 셸 메뉴를 감싸 「새 탭에서 열기」를 더한다. 그 밖의 일은 모두 감싼 메뉴에 넘겨, 트리가 띄우던 항목과 동작은 그대로다.
// 트리는 메뉴를 채운 뒤 여는 항목(open)과 「새 창에서 열기」를 지운다. 여는 항목 바로 다음에 넣으면 그것이 지워진 자리, 곧 「확장」 다음에 남는다.
// 감싼 메뉴는 트리가 이 메뉴를 놓은 뒤 수거될 때 놓인다. 트리가 언제 놓는지 알 길이 없다.
internal sealed class TreeMenu(IContextMenuPass inner, Action opened) : IContextMenuPass, IContextMenu2, IContextMenu3, IObjectWithSite, ICustomQueryInterface
{
    private const int E_NOTIMPL = unchecked((int)0x80004001);

    // 넣은 항목의 번호다(감싼 메뉴의 첫 번호에서 센다). 넣지 않았으면 없다.
    private uint? _added;

    // 감싼 메뉴가 채운 뒤에 항목을 넣다 실패하면 남기고 감싼 메뉴의 결과를 돌려준다. 「새 탭에서 열기」만 빠지고 메뉴는 뜬다.
    public int QueryContextMenu(IntPtr menu, uint index, uint firstId, uint lastId, uint flags)
    {
        var result = inner.QueryContextMenu(menu, index, firstId, lastId, flags);
        _added = null;
        try
        {
            return Add(menu, index, firstId, lastId, flags, result);
        }
        catch (Exception exception)
        {
            ErrorLog.Write(exception, nameof(TreeMenu));
            return result;
        }
    }

    private int Add(IntPtr menu, uint index, uint firstId, uint lastId, uint flags, int result)
    {
        // 결과의 아랫자리는 감싼 메뉴가 쓴 번호의 수다. 넣는 항목은 그다음 번호를 쓰고, 늘린 수도 아랫자리에 들어가야 한다.
        // 기본 항목만 채우라는 것이면 더하지 않는다.
        var count = (uint)(result & 0xffff);
        if (result < 0 || (flags & Native.CMF_DEFAULTONLY) != 0 || count >= 0xffff || (ulong)firstId + count > lastId)
        {
            return result;
        }

        // 여는 항목이 없으면(동작 이름을 내주지 않는 메뉴) 감싼 메뉴가 채운 자리의 맨 앞에 넣는다.
        var at = OpenItemOf(menu, firstId, count) is { } open ? (uint)open + 1 : index;
        if (!Native.InsertMenu(menu, at, Native.MF_BYPOSITION, (UIntPtr)(firstId + count), ShellMenu.OpenInNewTabText))
        {
            return result;
        }

        _added = count;
        return (int)(count + 1);
    }

    public int InvokeCommand(IntPtr info) => ErrorLog.Guard(() => Invoke(info), Native.E_FAIL);

    private int Invoke(IntPtr info)
    {
        // 번호는 언제나 Verb에 온다. 동작 이름이면 그 자리에 문자열의 주소가 와 번호보다 크다.
        // 유니코드로 시킨 늘린 실행 정보(셸이 보는 크기는 Invoke 앞까지)면 동작 이름은 VerbW에 오고 Verb는 비어 있을 수 있다.
        var size = Marshal.ReadInt32(info, (int)Marshal.OffsetOf<CMINVOKECOMMANDINFO>(nameof(CMINVOKECOMMANDINFO.Size)));
        var mask = (uint)Marshal.ReadInt32(info, (int)Marshal.OffsetOf<CMINVOKECOMMANDINFO>(nameof(CMINVOKECOMMANDINFO.Mask)));
        var isNamedW = size >= (int)Marshal.OffsetOf<CMINVOKECOMMANDINFOEX>(nameof(CMINVOKECOMMANDINFOEX.Invoke))
            && (mask & Native.CMIC_MASK_UNICODE) != 0
            && (ulong)Marshal.ReadIntPtr(info, (int)Marshal.OffsetOf<CMINVOKECOMMANDINFOEX>(nameof(CMINVOKECOMMANDINFOEX.VerbW))).ToInt64() > 0xffff;
        var verb = Marshal.ReadIntPtr(info, (int)Marshal.OffsetOf<CMINVOKECOMMANDINFO>(nameof(CMINVOKECOMMANDINFO.Verb)));
        if (!isNamedW && _added is { } added && (ulong)verb.ToInt64() == added)
        {
            opened();
            return 0;
        }

        return inner.InvokeCommand(info);
    }

    // 넣은 항목에는 동작 이름이 없다. 트리는 이름을 보고 지울 항목을 고른다. 있는지 묻는 것(GCS_VALIDATE)에는 있다고 답한다.
    public int GetCommandString(UIntPtr id, uint type, IntPtr reserved, IntPtr name, uint size) =>
        _added is { } added && (ulong)id == added
            ? type is Native.GCS_VALIDATEA or Native.GCS_VALIDATEW ? 0 : Native.E_FAIL
            : inner.GetCommandString(id, type, reserved, name, size);

    // IContextMenu3만 내주는 메뉴도 있다. 그 메뉴의 HandleMenuMsg는 IContextMenu3로 부른다.
    public int HandleMenuMsg(uint msg, IntPtr wParam, IntPtr lParam) =>
        inner is IContextMenu2 menu ? menu.HandleMenuMsg(msg, wParam, lParam)
        : inner is IContextMenu3 menu3 ? menu3.HandleMenuMsg(msg, wParam, lParam)
        : E_NOTIMPL;

    public int HandleMenuMsg2(uint msg, IntPtr wParam, IntPtr lParam, IntPtr result) =>
        inner is IContextMenu3 menu ? menu.HandleMenuMsg2(msg, wParam, lParam, result) : E_NOTIMPL;

    // 트리는 메뉴에 사이트(자신)를 준다. 셸 메뉴는 그것으로 새로 만든 항목의 이름 고치기 등을 트리에 시킨다.
    public int SetSite(object? site) => ((IObjectWithSite)inner).SetSite(site);

    public int GetSite(ref Guid iid, out IntPtr site) => ((IObjectWithSite)inner).GetSite(ref iid, out site);

    // 감싼 메뉴가 갖지 않은 인터페이스는 주지 않는다. 트리는 메뉴 인터페이스가 있는지로 메뉴에 메시지를 넘길지 정한다.
    // 감싼 메뉴의 포인터를 내주지 않는다. 그 포인터에서 다시 물으면 넣은 항목을 모르는 감싼 메뉴가 나온다.
    public CustomQueryInterfaceResult GetInterface(ref Guid iid, out IntPtr result)
    {
        result = IntPtr.Zero;
        var lacks = iid == typeof(IContextMenu2).GUID ? inner is not IContextMenu2
            : iid == typeof(IContextMenu3).GUID ? inner is not IContextMenu3
            : iid == typeof(IObjectWithSite).GUID && inner is not IObjectWithSite;
        return lacks ? CustomQueryInterfaceResult.Failed : CustomQueryInterfaceResult.NotHandled;
    }

    private int? OpenItemOf(IntPtr menu, uint firstId, uint count)
    {
        for (var at = 0; at < Native.GetMenuItemCount(menu); at++)
        {
            var id = Native.GetMenuItemID(menu, at);
            if (id >= firstId && id - firstId < count && ShellMenu.VerbOf((IContextMenu)inner, id - firstId) == "open")
            {
                return at;
            }
        }

        return null;
    }
}
