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

    // 닿는 것을 아는 위치(탐색을 마친 위치와 그 조상, 방금 열거한 폴더)에만 쓴다.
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
