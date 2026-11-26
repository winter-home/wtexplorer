using System.Windows;
using System.Windows.Controls;

namespace WtExplorer.WindowFrame;

// 경로 단계 목록의 첫 항목이다. 접힌 단계를 여는 버튼으로 그려진다.
internal sealed class CrumbOverflow
{
    // 목록 컨트롤의 UI 자동화가 항목의 이름으로 읽는다.
    public override string ToString() => "접힌 경로 단계";
}

// 경로 단계를 한 줄에 놓는다. 첫 자식은 접힌 단계를 여는 버튼이고 나머지가 뿌리 쪽부터의 단계다.
// 너비가 모자라면 뿌리 쪽 단계부터 접고, 마지막 단계는 항상 보인다.
internal sealed class CrumbPanel : Panel
{
    // 접힌 단계의 수다. 목록 컨트롤에 적어 두어, 접힌 단계를 여는 쪽이 패널을 찾지 않고 읽는다.
    public static readonly DependencyProperty HiddenCountProperty = DependencyProperty.RegisterAttached(
        "HiddenCount", typeof(int), typeof(CrumbPanel), new PropertyMetadata(0));

    private int _firstShown = 1;

    public static int GetHiddenCount(DependencyObject owner) => (int)owner.GetValue(HiddenCountProperty);

    protected override Size MeasureOverride(Size availableSize)
    {
        var children = InternalChildren;
        if (children.Count == 0)
        {
            return default;
        }

        var unbounded = new Size(double.PositiveInfinity, availableSize.Height);
        foreach (UIElement child in children)
        {
            child.Measure(unbounded);
        }

        var total = 0.0;
        for (var i = 1; i < children.Count; i++)
        {
            total += children[i].DesiredSize.Width;
        }

        // 다 들어가지 않을 때만 여는 버튼의 자리를 둔다.
        var reserved = total > availableSize.Width ? children[0].DesiredSize.Width : 0;
        var width = 0.0;
        _firstShown = children.Count;
        for (var i = children.Count - 1; i >= 1; i--)
        {
            if (i < children.Count - 1 && width + children[i].DesiredSize.Width + reserved > availableSize.Width)
            {
                break;
            }

            width += children[i].DesiredSize.Width;
            _firstShown = i;
        }

        if (_firstShown > 1)
        {
            width += children[0].DesiredSize.Width;
        }

        if (width > availableSize.Width)
        {
            // 마지막 단계 하나도 다 들어가지 않는다. 남은 너비 안에서 이름을 줄여 보이게 다시 잰다.
            var last = children[^1];
            var rest = Math.Max(0, availableSize.Width - (width - last.DesiredSize.Width));
            last.Measure(new Size(rest, availableSize.Height));
            width = availableSize.Width;
        }

        var height = 0.0;
        foreach (UIElement child in children)
        {
            height = Math.Max(height, child.DesiredSize.Height);
        }

        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var children = InternalChildren;
        var x = 0.0;
        for (var i = 0; i < children.Count; i++)
        {
            var shown = i == 0 ? _firstShown > 1 : i >= _firstShown;
            var width = shown ? children[i].DesiredSize.Width : 0;
            children[i].Arrange(new Rect(x, 0, width, shown ? finalSize.Height : 0));
            x += width;
        }

        if (ItemsControl.GetItemsOwner(this) is { } owner)
        {
            owner.SetValue(HiddenCountProperty, _firstShown - 1);
        }

        return finalSize;
    }
}
