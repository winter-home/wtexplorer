using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WtExplorer.Interop;

internal static class ShellIcons
{
    // 아직 열지 않은 탭과 열지 못한 탭에 쓴다. 폴더의 실제 아이콘을 구하려면 그 위치를 읽어야 해서, 끊긴 네트워크 경로의 탭 하나가 탭 줄을 멈출 수 있다.
    public static ImageSource? Folder { get; } = LoadFolder();

    // 탐색을 마친 위치와 그 조상, 단계 메뉴의 항목에 쓴다. 메뉴의 하위 폴더에는 닿지 않는 위치(내 PC 아래의 끊긴 네트워크 드라이브,
    // 홈에 고정한 오프라인 네트워크 폴더)도 있어, 그 아이콘을 구하는 동안 창이 멈출 수 있다.
    public static ImageSource? Of(byte[] pidl)
    {
        var info = new Native.SHFILEINFO();
        var flags = Native.SHGFI_PIDL | Native.SHGFI_ICON | Native.SHGFI_SMALLICON;
        return Native.SHGetFileInfo(pidl, 0, ref info, (uint)Marshal.SizeOf<Native.SHFILEINFO>(), flags) != IntPtr.Zero ? Take(info.Icon) : null;
    }

    private static ImageSource? LoadFolder()
    {
        var info = new Native.SHSTOCKICONINFO { Size = (uint)Marshal.SizeOf<Native.SHSTOCKICONINFO>() };
        return Native.SHGetStockIconInfo(Native.SIID_FOLDER, Native.SHGSI_ICON | Native.SHGSI_SMALLICON, ref info) == 0 ? Take(info.Icon) : null;
    }

    // 셸 메뉴 항목의 비트맵이다. 메뉴의 것이라 없애지 않는다. 비트맵이 아닌 표시 값이면 null이다.
    public static ImageSource? OfMenuBitmap(IntPtr bitmap)
    {
        // 작은 값과 -1은 비트맵이 아니라 시스템이 그리는 표시를 가리키는 번호다.
        if ((long)bitmap is >= -1 and <= 11)
        {
            return null;
        }

        try
        {
            var source = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            if (source.Format != PixelFormats.Bgr32)
            {
                source.Freeze();
                return source;
            }

            // 셸은 알파가 든 32비트 비트맵을 주는데 위 호출은 알파가 없는 형식으로 읽는다. 같은 바이트를 알파가 있는 형식으로 다시 읽는다.
            var stride = source.PixelWidth * 4;
            var pixels = new byte[stride * source.PixelHeight];
            source.CopyPixels(pixels, stride, 0);
            var image = BitmapSource.Create(source.PixelWidth, source.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is COMException or ArgumentException)
        {
            return null;
        }
    }

    // 셸이 준 아이콘은 사본이라 받은 쪽이 없애야 한다.
    private static ImageSource Take(IntPtr icon)
    {
        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        finally
        {
            Native.DestroyIcon(icon);
        }
    }
}
