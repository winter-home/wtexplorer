using System.Windows;
using WtExplorer.Interop;

namespace WtExplorer.WindowFrame;

public partial class MainWindow
{
    // 탐색기의 「큰 아이콘」이다.
    private const int LargeIconSize = 96;
    private const int DetailsIconSize = 16;

    private void ShowStatus()
    {
        // 상태를 읽을 수 없으면(뷰가 없는 탭 등) 비워 둔다. 「0개 항목」은 빈 폴더다.
        var status = ActiveHost?.Status;
        Status.Text = status is { } view ? $"{view.ItemCount:N0}개 항목" : "";
        SelectionStatus.Text = status is { SelectedCount: > 0 } selection
            ? $"{selection.SelectedCount:N0}개 항목 선택함" + (selection.SelectedBytes is { } bytes ? "  " + Native.FormatBytes(bytes) : "")
            : "";
        DetailsButton.IsEnabled = LargeIconsButton.IsEnabled = status is not null;
        DetailsButton.IsChecked = status is { Mode: Native.FVM_DETAILS };
        LargeIconsButton.IsChecked = status is { Mode: Native.FVM_ICON, IconSize: LargeIconSize };
        ShowCommands();
    }

    private void OnDetailsClick(object sender, RoutedEventArgs e) => SetViewMode(Native.FVM_DETAILS, DetailsIconSize);

    private void OnLargeIconsClick(object sender, RoutedEventArgs e) => SetViewMode(Native.FVM_ICON, LargeIconSize);

    private void SetViewMode(uint mode, int iconSize)
    {
        ActiveHost?.SetViewMode(mode, iconSize);

        // 버튼은 누르면 스스로 켜짐을 뒤집는다. 이미 켜진 보기를 다시 누른 것이면 뷰의 알림이 없어 꺼진 채 남는다.
        ShowStatus();
    }
}
