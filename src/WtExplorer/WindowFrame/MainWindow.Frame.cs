using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using WtExplorer.Interop;

namespace WtExplorer.WindowFrame;

// 제목 표시줄을 클라이언트 영역으로 되돌려 그 자리에 그룹·탭 줄을 그린다.
// 창 스타일과 좌우·아래 테두리는 기본 창 그대로 두어 이동·스냅·크기 조절을 윈도우가 처리하게 한다.
public partial class MainWindow
{
    // Mica 범위와 끌어서 옮기는 범위가 어긋나지 않게 띠의 아래 경계는 여기서만 계산한다.
    // 여백은 배치에 반영되기 전에도 읽히도록 따로 더한다.
    private double ChromeBottom =>
        FrameRoot.Margin.Top + ChromeRows.TranslatePoint(new Point(0, ChromeRows.ActualHeight), FrameRoot).Y;

    private void AttachFrame(IntPtr hwnd)
    {
        var source = HwndSource.FromHwnd(hwnd)!;
        source.CompositionTarget!.BackgroundColor = Colors.Transparent;
        source.AddHook(FrameProc);

        // 너비는 창 크기와 함께 바뀌어 창 크기 변경에서 이미 맞춘다.
        ChromeRows.SizeChanged += (_, e) =>
        {
            if (e.HeightChanged)
            {
                FitFrame();
            }
        };

        // 창은 훅을 붙이기 전에 이미 틀을 계산했으므로 WM_NCCALCSIZE를 다시 받게 한다.
        Native.SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
            Native.SWP_FRAMECHANGED | Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);

        // 탐색기와 같은 탭 창용 Mica를 쓴다. 기본 Mica는 옅어서 그룹 줄이 선택된 그룹과 구분되지 않는다.
        var backdrop = Native.DWMSBT_TABBEDWINDOW;
        Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
        ApplyFrameMode();
        FitFrame();
    }

    private void ApplyFrameMode()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            var darkFlag = _dark ? 1 : 0;
            Native.DwmSetWindowAttribute(hwnd, Native.DWMWA_USE_IMMERSIVE_DARK_MODE, ref darkFlag, sizeof(int));
        }
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        FitFrame();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        FitFrame();
    }

    private void FitFrame()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);

        // 최대화한 창은 위쪽이 테두리 두께만큼 화면 밖으로 나가 있으므로 그만큼 내용을 내린다.
        FrameRoot.Margin = new Thickness(0, Native.IsZoomed(hwnd) ? FrameThickness(hwnd) / dpi.DpiScaleY : 0, 0, 0);

        // Mica는 그룹·탭 줄까지만 확장한다. 내장 뷰 영역까지 확장하면 뷰의 글자가 투명하게 합성되어 보이지 않는다.
        var margins = new Native.MARGINS { Top = (int)Math.Ceiling(ChromeBottom * dpi.DpiScaleY) };
        Native.DwmExtendFrameIntoClientArea(hwnd, ref margins);

        // DWM이 그리는 캡션 버튼과 그룹 줄이 겹치지 않게 그 너비만큼 비워 둔다.
        // 창이 보이지 않는 동안에는 DWM이 빈 범위를 줄 수 있어 그때는 앞서 맞춘 너비를 그대로 둔다.
        if (Native.DwmGetWindowAttribute(hwnd, Native.DWMWA_CAPTION_BUTTON_BOUNDS, out var buttons, Marshal.SizeOf<RECT>()) == 0
            && buttons.Right > buttons.Left)
        {
            CaptionButtonSpace.Width = (buttons.Right - buttons.Left) / dpi.DpiScaleX;
        }
    }

    private IntPtr FrameProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // 캡션 버튼은 DWM이 그리고 처리한다. 버튼 위의 판정·강조·스냅 레이아웃이 기본 창과 같아진다.
        if (Native.DwmDefWindowProc(hwnd, msg, wParam, lParam, out var dwmResult))
        {
            handled = true;
            return dwmResult;
        }

        switch (msg)
        {
            case Native.WM_NCCALCSIZE when wParam != IntPtr.Zero:
            {
                // 최대화한 창도 top을 내리지 않는다. 내리면 DWM이 캡션 버튼을 그리기만 하고 판정하지 않는다.
                var top = Marshal.PtrToStructure<RECT>(lParam).Top;
                Native.DefWindowProc(hwnd, msg, wParam, lParam);
                var client = Marshal.PtrToStructure<RECT>(lParam);
                client.Top = top;
                if (Native.IsZoomed(hwnd))
                {
                    LeaveAutoHideEdges(ref client);
                }

                Marshal.StructureToPtr(client, lParam, false);
                handled = true;
                return IntPtr.Zero;
            }

            case Native.WM_NCHITTEST:
            {
                var hit = Native.DefWindowProc(hwnd, msg, wParam, lParam);
                handled = true;
                return hit == Native.HTCLIENT ? HitTestChrome(hwnd, lParam) : hit;
            }
        }

        return IntPtr.Zero;
    }

    // 최대화한 창의 클라이언트 영역이 모니터를 다 덮으면 셸이 전체 화면 창으로 보고 자동 숨김 작업 표시줄을 다시 띄우지 않는다.
    // 그래서 작업 표시줄이 숨어 있는 변을 한 픽셀 비운다. 위쪽 변은 내리면 캡션 버튼 판정이 사라지므로 위쪽에 숨어 있을 때는 아래쪽을 비운다.
    private static void LeaveAutoHideEdges(ref RECT client)
    {
        var monitor = new Native.MONITORINFO { Size = Marshal.SizeOf<Native.MONITORINFO>() };
        if (!Native.GetMonitorInfo(Native.MonitorFromRect(ref client, Native.MONITOR_DEFAULTTONEAREST), ref monitor))
        {
            return;
        }

        bool IsHiddenAt(uint edge)
        {
            var bar = new Native.APPBARDATA { Size = Marshal.SizeOf<Native.APPBARDATA>(), Edge = edge, Rect = monitor.Monitor };
            return Native.SHAppBarMessage(Native.ABM_GETAUTOHIDEBAREX, ref bar) != IntPtr.Zero;
        }

        if (IsHiddenAt(Native.ABE_LEFT))
        {
            client.Left++;
        }

        if (IsHiddenAt(Native.ABE_RIGHT))
        {
            client.Right--;
        }

        if (IsHiddenAt(Native.ABE_BOTTOM) || IsHiddenAt(Native.ABE_TOP))
        {
            client.Bottom--;
        }
    }

    private IntPtr HitTestChrome(IntPtr hwnd, IntPtr lParam)
    {
        var x = (short)(lParam.ToInt64() & 0xFFFF);
        var y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);

        // 위쪽 테두리는 클라이언트 영역이 됐으므로 크기 조절 판정을 직접 한다.
        if (!Native.IsZoomed(hwnd) && Native.GetWindowRect(hwnd, out var window) && y < window.Top + FrameThickness(hwnd))
        {
            var corner = FrameThickness(hwnd) * 2;
            return x < window.Left + corner ? Native.HTTOPLEFT
                : x >= window.Right - corner ? Native.HTTOPRIGHT
                : Native.HTTOP;
        }

        // 닫히는 창은 창 핸들이 사라지기 전에 화면 트리에서 먼저 떨어지고, 그 뒤의 좌표 변환은 예외를 던진다.
        if (PresentationSource.FromVisual(this) is null)
        {
            return Native.HTCLIENT;
        }

        var point = PointFromScreen(new Point(x, y));
        if (point.Y >= ChromeBottom)
        {
            return Native.HTCLIENT;
        }

        // 띠에서 눌러 쓰는 요소는 내용 쪽이 WindowChrome.IsHitTestVisibleInChrome으로 표시한다(상속되는 속성이다).
        // 틀이 컨트롤 종류를 알 필요가 없게 하기 위해서다. 표시가 없는 곳은 제목 표시줄처럼 끌어서 창을 옮긴다.
        return InputHitTest(point) is { } element && WindowChrome.GetIsHitTestVisibleInChrome(element)
            ? Native.HTCLIENT
            : Native.HTCAPTION;
    }

    private static int FrameThickness(IntPtr hwnd)
    {
        var dpi = Native.GetDpiForWindow(hwnd);
        return Native.GetSystemMetricsForDpi(Native.SM_CXSIZEFRAME, dpi) + Native.GetSystemMetricsForDpi(Native.SM_CXPADDEDBORDER, dpi);
    }
}
