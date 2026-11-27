using System.Windows;
using System.Windows.Controls;

namespace WtExplorer.WindowFrame;

// 탐색 창, 경계, 뷰의 세 열을 나란히 둔다. 창이 좁아지면 탐색 창 열을 줄여 뷰 열의 최소 너비를 남기고, 정한 너비(열의 Width)는 두어 창이 넓어지면 돌아온다.
// 격자는 픽셀 너비의 열을 스스로 줄이지 않는다. 넘친 요소는 원하는 크기대로 배치되므로 제 크기나 상위 요소의 크기로는 좁아진 것을 알 수 없어, 부모가 주는 제약에서 읽는다.
internal sealed class PaneGrid : Grid
{
    protected override Size MeasureOverride(Size constraint)
    {
        if (ColumnDefinitions is [var tree, var splitter, var view])
        {
            tree.MaxWidth = Math.Max(tree.MinWidth, constraint.Width - splitter.Width.Value - view.MinWidth);
        }

        return base.MeasureOverride(constraint);
    }
}
