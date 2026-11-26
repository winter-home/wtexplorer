using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using WtExplorer.Core;
using WtExplorer.Interop;

namespace WtExplorer.WindowFrame;

public partial class MainWindow
{
    // 창에서 읽을 수 없을 때 돌려줄 자리다. 창을 만들기 전에는 복원할 자리, 그 뒤에는 마지막으로 읽은 자리다.
    private WindowPlacement? _placement;

    // 읽은 자리를 남겨 둔다. 종료할 때의 저장은 창이 닫힌 뒤에 실행되어 그때는 창에서 읽을 수 없다.
    public WindowPlacement? CapturePlacement() => _placement = ReadPlacement() ?? _placement;

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        CapturePlacement();
    }

    private WindowPlacement? ReadPlacement()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var native = new Native.WINDOWPLACEMENT { Length = Marshal.SizeOf<Native.WINDOWPLACEMENT>() };
        if (hwnd == IntPtr.Zero || !Native.GetWindowPlacement(hwnd, ref native))
        {
            return null;
        }

        // 최소화한 창은 되돌렸을 때의 상태로 남긴다.
        var isMinimized = native.ShowCmd == Native.SW_SHOWMINIMIZED;
        var isMaximized = native.ShowCmd == Native.SW_SHOWMAXIMIZED
            || (isMinimized && (native.Flags & Native.WPF_RESTORETOMAXIMIZED) != 0);

        // 보통 상태의 창은 보이는 자리를 읽는다. 화면 가장자리에 붙인 창은 되돌아갈 자리가 붙이기 전의 자리로 남아 있다.
        var bounds = native.NormalPosition;
        if (isMinimized || native.ShowCmd == Native.SW_SHOWMAXIMIZED)
        {
            var inset = WorkAreaInset(Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONEAREST));
            bounds.Left += inset.Left;
            bounds.Top += inset.Top;
            bounds.Right += inset.Left;
            bounds.Bottom += inset.Top;
        }
        else if (!Native.GetWindowRect(hwnd, out bounds))
        {
            return null;
        }

        return new WindowPlacement(bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top, isMaximized);
    }

    private void RestorePlacement(IntPtr hwnd)
    {
        if (_placement is not { } placement)
        {
            return;
        }

        // 세션 파일의 값은 무엇이든 올 수 있으므로 더하고 뺀 결과가 정수 범위를 벗어나지 않게 한다.
        static int Fit(long value) => (int)Math.Clamp(value, int.MinValue, int.MaxValue);
        var screen = new RECT
        {
            Left = placement.Left,
            Top = placement.Top,
            Right = Fit((long)placement.Left + placement.Width),
            Bottom = Fit((long)placement.Top + placement.Height),
        };
        var inset = WorkAreaInset(Native.MonitorFromRect(ref screen, Native.MONITOR_DEFAULTTONEAREST));

        // 창을 보이기 전에 자리만 정한다. 연결이 끊긴 모니터처럼 화면 밖인 자리는 시스템이 보이는 화면으로 옮긴다.
        var native = new Native.WINDOWPLACEMENT
        {
            Length = Marshal.SizeOf<Native.WINDOWPLACEMENT>(),
            ShowCmd = Native.SW_HIDE,
            NormalPosition = new RECT
            {
                Left = Fit((long)screen.Left - inset.Left),
                Top = Fit((long)screen.Top - inset.Top),
                Right = Fit((long)screen.Right - inset.Left),
                Bottom = Fit((long)screen.Bottom - inset.Top),
            },
        };
        var dpi = Native.GetDpiForWindow(hwnd);
        Native.SetWindowPlacement(hwnd, ref native);

        // 배율이 다른 모니터로 옮겨지면 창이 새 배율에 맞춰 크기를 바꾼다. 그대로 두면 실행할 때마다 그 비율만큼 커지거나 작아진다.
        if (Native.GetDpiForWindow(hwnd) != dpi)
        {
            Native.SetWindowPlacement(hwnd, ref native);
        }

        if (placement.IsMaximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    // 창 자리 API의 좌표는 화면 좌표에서 창이 놓인 모니터의 작업 영역 여백(작업 표시줄 등이 위·왼쪽에서 차지한 폭)을 뺀 값이다.
    // 세션에는 화면 좌표로 남기므로 그만큼 옮긴다.
    private static (int Left, int Top) WorkAreaInset(IntPtr monitor)
    {
        var info = new Native.MONITORINFO { Size = Marshal.SizeOf<Native.MONITORINFO>() };
        Native.GetMonitorInfo(monitor, ref info);
        return (info.Work.Left - info.Monitor.Left, info.Work.Top - info.Monitor.Top);
    }
}
