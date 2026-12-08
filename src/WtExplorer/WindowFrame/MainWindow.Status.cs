using System.Windows;
using WtExplorer.Core;
using WtExplorer.Interop;

namespace WtExplorer.WindowFrame;

public partial class MainWindow
{
    private void ShowStatus()
    {
        // 상태를 읽을 수 없으면(뷰가 없는 탭 등) 비워 둔다. 「0개 항목」은 빈 폴더다.
        var status = ActiveHost?.Status;
        Status.Text = status is { } view ? $"{view.ItemCount:N0}개 항목" : "";
        SelectionStatus.Text = status is { SelectedCount: > 0 } selection
            ? $"{selection.SelectedCount:N0}개 항목 선택함" + (selection.SelectedBytes is { } bytes ? "  " + Native.FormatBytes(bytes) : "")
            : "";
        DetailsButton.IsEnabled = LargeIconsButton.IsEnabled = ViewButton.IsEnabled = status is not null;
        SortButton.IsEnabled = status is not null && ActiveHost!.CanSort;
        DetailsButton.IsChecked = status is { Kind: ViewKind.Details };
        LargeIconsButton.IsChecked = status is { Kind: ViewKind.LargeIcons };
        ShowCommands();
    }

    // 보기 메뉴의 Git 패널 항목의 누름도 메뉴를 거쳐 여기로 온다.
    private void OnViewKindClick(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)e.OriginalSource).Tag is not ViewKind kind)
        {
            return;
        }

        ActiveHost?.Show(kind);

        // 버튼은 누르면 스스로 켜짐을 뒤집는다. 이미 켜진 보기를 다시 누른 것이면 뷰의 알림이 없어 꺼진 채 남는다.
        ShowStatus();
    }
}
