using System.Windows;
using System.Windows.Controls;

namespace WtExplorer.WindowFrame;

internal sealed class FitPanel : Panel
{
    // 줄이지 않을 항목은 항목의 상태(선택·이름 고치기 등)로 정해지므로 항목 쪽에서 켠다.
    public static readonly DependencyProperty KeepProperty = DependencyProperty.RegisterAttached(
        "Keep", typeof(bool), typeof(FitPanel),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static readonly DependencyProperty MinItemWidthProperty = DependencyProperty.Register(
        nameof(MinItemWidth), typeof(double), typeof(FitPanel),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    private double[] _widths = [];

    public static bool GetKeep(DependencyObject element) => (bool)element.GetValue(KeepProperty);

    public static void SetKeep(DependencyObject element, bool value) => element.SetValue(KeepProperty, value);

    public double MinItemWidth
    {
        get => (double)GetValue(MinItemWidthProperty);
        set => SetValue(MinItemWidthProperty, value);
    }

    // 가로로 놓는다는 것을 알려야 목록의 페이지 이동(PageUp·PageDown)이 가로로 간다.
    protected override bool HasLogicalOrientation => true;

    protected override Orientation LogicalOrientation => Orientation.Horizontal;

    protected override Size MeasureOverride(Size availableSize)
    {
        // 첫 측정부터 등록해야, 화면에 붙기 전에 줄의 폭이 바뀌어도 줄이 이 패널까지 다시 재게 할 수 있다.
        var owner = Owner;
        owner?.FitHost = this;

        var children = InternalChildren;
        var unbounded = new Size(double.PositiveInfinity, availableSize.Height);
        var desired = new double[children.Count];
        var kept = new bool[children.Count];
        var height = 0.0;
        for (var i = 0; i < children.Count; i++)
        {
            children[i].Measure(unbounded);
            desired[i] = children[i].DesiredSize.Width;
            kept[i] = GetKeep(children[i]);
            height = Math.Max(height, children[i].DesiredSize.Height);
        }

        _widths = Fit(desired, kept, MinItemWidth, owner?.ItemsWidth ?? double.PositiveInfinity);
        for (var i = 0; i < children.Count; i++)
        {
            if (_widths[i] < desired[i])
            {
                children[i].Measure(new Size(_widths[i], availableSize.Height));
            }
        }

        return new Size(_widths.Sum(), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var children = InternalChildren;
        var x = 0.0;
        for (var i = 0; i < children.Count && i < _widths.Length; i++)
        {
            children[i].Arrange(new Rect(x, 0, _widths[i], finalSize.Height));
            x += _widths[i];
        }

        return finalSize;
    }

    // 짧은 항목은 제 폭을 지키고 넓은 항목만 같은 상한까지 낮춰야 이름이 고르게 줄어든다.
    private static double[] Fit(double[] desired, bool[] kept, double minWidth, double available)
    {
        if (desired.Sum() <= available)
        {
            return desired;
        }

        var floors = desired.Select((width, i) => kept[i] ? width : Math.Min(width, minWidth)).ToArray();
        if (floors.Sum() >= available)
        {
            return floors;
        }

        double WidthAt(int i, double cap) => Math.Max(floors[i], Math.Min(desired[i], cap));
        double low = 0, high = desired.Max();
        for (var step = 0; step < 32; step++)
        {
            var cap = (low + high) / 2;
            if (Enumerable.Range(0, desired.Length).Sum(i => WidthAt(i, cap)) > available)
            {
                high = cap;
            }
            else
            {
                low = cap;
            }
        }

        return [.. Enumerable.Range(0, desired.Length).Select(i => WidthAt(i, low))];
    }

    private StripList? Owner => ItemsControl.GetItemsOwner(this) as StripList;
}
