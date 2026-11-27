using System.Windows.Input;

namespace WtExplorer.WindowFrame;

public partial class MainWindow
{
    private string ShownQuery => ActiveHost?.SearchQuery ?? "";

    // 검색 칸은 보이는 뷰의 검색어를 보인다. 검색 결과가 아니면 비운다.
    private void ShowSearch()
    {
        SearchBox.Text = ShownQuery;
        FrameInput.ForgetUndo(SearchBox);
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
        Submit(
            _searchInput,
            stays ? null : host => query.Length == 0 ? host.LeaveSearch() : host.SearchFor(query),
            "검색",
            query.Length == 0 ? "검색한 폴더로 돌아갈 수 없습니다." : $"검색할 수 없습니다.\n\n{query}");
    }
}
