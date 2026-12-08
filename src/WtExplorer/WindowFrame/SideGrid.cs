using System.Windows;
using System.Windows.Controls;

namespace WtExplorer.WindowFrame;

// PaneGrid와 같은 까닭으로 창이 좁거나 낮아지면 패널 칸의 크기가 아니라 최대 크기를 줄여, 정한 크기가 남아 창이 커지면 돌아온다.
// 뷰 칸에는 최소 크기를 걸지 않는다. 뷰의 최소 크기를 지킬 자리가 없으면 패널이 머리글이 보이는 최소 크기에 머물고 뷰가 줄어 머리글의 버튼에 닿게 한다.
internal sealed class SideGrid : Grid
{
    public double ViewMinWidth { get; set; }

    public double ViewMinHeight { get; set; }

    protected override Size MeasureOverride(Size constraint)
    {
        if (RowDefinitions is [_, var rowSplitter, var bottom])
        {
            bottom.MaxHeight = Math.Max(bottom.MinHeight, constraint.Height - rowSplitter.Height.Value - ViewMinHeight);
        }

        if (ColumnDefinitions is [_, var columnSplitter, var right])
        {
            right.MaxWidth = Math.Max(right.MinWidth, constraint.Width - columnSplitter.Width.Value - ViewMinWidth);
        }

        return base.MeasureOverride(constraint);
    }
}
