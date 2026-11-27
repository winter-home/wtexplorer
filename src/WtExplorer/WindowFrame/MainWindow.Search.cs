using System.Windows.Controls;
using System.Windows.Input;
using WtExplorer.Dialogs;

namespace WtExplorer.WindowFrame;

public partial class MainWindow
{
    private string ShownQuery => ActiveHost?.SearchQuery ?? "";

    // 칸이 창 안에서 포커스를 가진 요소인 동안이다. 칸 자신의 편집 메뉴가 열렸거나 다른 앱에 가 있는 동안에도 그렇다.
    private bool IsEditingSearch => FocusManager.GetFocusedElement(this) == SearchBox;

    // 검색 칸은 보이는 뷰의 검색어를 보인다. 검색 결과가 아니면 비운다.
    private void ShowSearch()
    {
        SearchBox.Text = ShownQuery;

        // 주소 칸과 같다. 실행 취소 기록을 비우지 않으면 Ctrl+Z가 앞서 보이던 글자(다른 탭의 검색어)를 되살린다.
        SearchBox.IsUndoEnabled = false;
        SearchBox.IsUndoEnabled = true;
    }

    private void OnSearchLostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        // 주소 칸과 같다. 칸 자신의 편집 메뉴가 포커스를 가져간 것과 창이 비활성이 된 것은 입력을 끝낸 것이 아니다.
        if (IsActive && !(e.NewFocus is ContextMenu menu && menu.PlacementTarget == SearchBox))
        {
            EndSearchEdit();
        }
    }

    private void EndSearchEdit()
    {
        ShowSearch();

        // 주소 칸과 같다. 칸이 창 안에서 마지막으로 포커스를 가졌던 요소로 남으면 창이 포커스를 되찾을 때 칸이 다시 입력을 받는다.
        if (IsEditingSearch)
        {
            FocusManager.SetFocusedElement(this, null);
        }
    }

    private void OnSearchKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape))
        {
            return;
        }

        e.Handled = true;
        var query = SearchBox.Text.Trim();
        var stays = e.Key == Key.Escape || query == ShownQuery;

        // 주소 칸과 같다. 검색 폴더를 만드는 동안 창이 비활성이 되면 칸이 포커스를 잃어도 입력이 끝나지 않는다.
        EndSearchEdit();
        if (stays)
        {
            ActiveHost?.FocusView();
            return;
        }

        if (!Travel(host => query.Length == 0 ? host.LeaveSearch() : host.SearchFor(query)))
        {
            ActiveHost?.FocusView();
            ConfirmDialog.Tell(this, "검색", query.Length == 0 ? "검색한 폴더로 돌아갈 수 없습니다." : $"검색할 수 없습니다.\n\n{query}");
        }
    }
}
