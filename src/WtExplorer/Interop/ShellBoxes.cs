using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace WtExplorer.Interop;

internal static partial class Native
{
    public const uint GW_OWNER = 4;
    public const uint BM_CLICK = 0x00F5;
    public const int GWL_STYLE = -16;

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern IntPtr GetWindow(IntPtr hwnd, uint command);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    public static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    public static extern int GetDlgCtrlID(IntPtr hwnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    public static extern int GetWindowLong(IntPtr hwnd, int index);

    [DllImport("user32.dll")]
    public static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
}

// 셸이 탐색 중에 띄우는 오류 상자(가던 폴더가 없어짐 등)다. 셸은 그 상자가 닫힐 때까지 그 탐색을 끝내지 않는다.
// 문구는 언어·셸 버전마다 달라 보지 않고 창의 모양으로만 가린다.
internal static class ShellBoxes
{
    private const int IDOK = 1;
    private const int BS_TYPEMASK = 0xF;
    private const int BS_DEFPUSHBUTTON = 1;
    private const string CommandButton = "CommandButton_";

    // owner 창이 소유하고 이 프로세스의 UI 스레드가 아닌 스레드(셸의 작업 스레드)가 띄운 대화 상자다. 주인 창이 최소화되면 함께 숨어 보이는지는 보지 않는다.
    public static List<IntPtr> Find(IntPtr owner, uint uiThread)
    {
        var boxes = new List<IntPtr>();
        Native.EnumWindows((hwnd, _) =>
        {
            if (IsBox(hwnd, owner, uiThread))
            {
                boxes.Add(hwnd);
            }

            return true;
        }, IntPtr.Zero);
        return boxes;
    }

    public static bool IsBox(IntPtr hwnd, IntPtr owner, uint uiThread) =>
        Native.GetWindowThreadProcessId(hwnd, out var process) is var thread && thread != 0 && thread != uiThread && process == (uint)Environment.ProcessId
        && Native.GetWindow(hwnd, Native.GW_OWNER) == owner && Native.ClassNameOf(hwnd) == "#32770";

    // 보이는 상자에 보이는 단추가 하나뿐이고(Button 클래스의 체크 상자·분할 단추 등은 고를 것이라 누름 단추만) 진행 표시가 없다(진행 중인 창은 셸의 작업 창이라 닫으면 작업이 멈춤).
    // 창 클래스·ID·스타일만 보아 상자의 스레드를 기다리지 않는다.
    // 그 단추는 확인 단추여야 한다. 같은 창의 다른 셸 작업이 띄운 다시 시도 단추 하나짜리 상자(Esc로 취소할 수 있음)는 누르면 그 작업을 다시 한다.
    // 일반 대화 상자는 단추 창 ID로 본다(읽지 못하면 아님). 작업 대화 상자는 단추 창 ID가 단추 종류를 나타내지 않아 needsAutomation이 참이다.
    // button은 그 단추 창이다. 작업 대화 상자는 페이지를 바꾸면 단추를 새로 만들어, 가린 뒤 단추 창이 같은지로 바뀌지 않았음을 본다.
    public static bool HasCloseButton(IntPtr box, out IntPtr button, out bool needsAutomation)
    {
        var buttons = new List<IntPtr>();
        var hasProgress = false;
        var isTaskDialog = false;
        Native.EnumChildWindows(box, (child, _) =>
        {
            var name = Native.ClassNameOf(child);
            isTaskDialog |= name == "DirectUIHWND";
            if (Native.IsWindowVisible(child))
            {
                hasProgress |= name == "msctls_progress32";
                if (name == "Button")
                {
                    buttons.Add(child);
                }
            }

            return true;
        }, IntPtr.Zero);
        needsAutomation = isTaskDialog;
        button = buttons.Count == 1 ? buttons[0] : IntPtr.Zero;
        return Native.IsWindowVisible(box) && !hasProgress && buttons.Count == 1 && (Native.GetWindowLong(button, Native.GWL_STYLE) & BS_TYPEMASK) <= BS_DEFPUSHBUTTON
            && (isTaskDialog || Native.GetDlgCtrlID(buttons[0]) == IDOK);
    }

    // 확인 단추 하나뿐인 상자면 그 단추 창이고 아니면 0이다. UI 자동화의 응답은 상자의 스레드가 하므로 UI 스레드에서 부르지 않는다.
    public static IntPtr ClosableButton(IntPtr box) =>
        HasCloseButton(box, out var button, out var needsAutomation) && (!needsAutomation || HasCommandButton(box)) ? button : IntPtr.Zero;

    // 작업 대화 상자의 단추 AutomationId는 CommandButton_ 뒤에 단추 ID가 붙는다. 그 꼴이 아니거나 UI 자동화가 답하지 못하면(상자가 닫힘, 시간 초과 등) 아니다.
    private static bool HasCommandButton(IntPtr box)
    {
        try
        {
            var pushButtons = AutomationElement.FromHandle(box)?.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ClassNameProperty, "CCPushButton"));
            return pushButtons is { Count: 1 } && pushButtons[0].Current.AutomationId is { } id && id.StartsWith(CommandButton, StringComparison.Ordinal)
                && int.TryParse(id.AsSpan(CommandButton.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var button) && button == IDOK;
        }
        catch (Exception)
        {
            return false;
        }
    }

    // 가린 단추를 누른다. 상자에 닫기를 보내면 처리되기 전에 상자가 다른 페이지(취소·진행)로 바뀌어도 그 페이지가 받지만, 단추 창은 페이지와 함께 없어져 누름도 버려진다.
    public static bool Press(IntPtr button) => Native.PostMessage(button, Native.BM_CLICK, IntPtr.Zero, IntPtr.Zero);
}
