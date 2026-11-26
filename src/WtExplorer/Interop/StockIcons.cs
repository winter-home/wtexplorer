using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace WtExplorer.Interop;

internal static class StockIcons
{
    // 폴더마다 실제 아이콘을 구하려면 그 위치를 읽어야 한다. 끊긴 네트워크 경로의 탭 하나가 탭 줄을 멈추지 않도록 모든 탭에 같은 아이콘을 쓴다.
    public static ImageSource? Folder { get; } = Load(Native.SIID_FOLDER);

    private static ImageSource? Load(int id)
    {
        var info = new Native.SHSTOCKICONINFO { Size = (uint)Marshal.SizeOf<Native.SHSTOCKICONINFO>() };
        if (Native.SHGetStockIconInfo(id, Native.SHGSI_ICON | Native.SHGSI_SMALLICON, ref info) != 0)
        {
            return null;
        }

        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        finally
        {
            Native.DestroyIcon(info.Icon);
        }
    }
}
