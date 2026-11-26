using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace WtExplorer.WindowFrame;

[TemplatePart(Name = ScrollPart, Type = typeof(ScrollViewer))]
[TemplatePart(Name = BackPart, Type = typeof(RepeatButton))]
[TemplatePart(Name = ForwardPart, Type = typeof(RepeatButton))]
internal sealed class StripList : ListBox
{
    private const string ScrollPart = "PART_Scroll";
    private const string BackPart = "PART_Back";
    private const string ForwardPart = "PART_Forward";

    // 배치가 내는 위치와 폭은 소수라 끝에 닿아도 딱 맞아떨어지지 않는다.
    private const double Tolerance = 0.5;

    private ScrollViewer? _scroll;

    // 스크롤 요청은 다음 배치에서 반영된다. 그 전에 이어 온 입력은 아직 반영되지 않은 이 위치에 더해야 사라지지 않는다.
    private double? _pendingOffset;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild(ScrollPart) is not ScrollViewer scroll
            || GetTemplateChild(BackPart) is not RepeatButton back
            || GetTemplateChild(ForwardPart) is not RepeatButton forward)
        {
            Debug.Fail("StripList의 템플릿에는 스크롤 영역과 스크롤 버튼 두 개가 있어야 한다.");
            return;
        }

        _scroll = scroll;
        scroll.ScrollChanged += (_, e) =>
        {
            // 항목 안의 입력 칸도 스크롤 영역을 갖고 있고 그 알림이 여기까지 올라온다.
            if (e.OriginalSource != scroll)
            {
                return;
            }

            _pendingOffset = null;
            UpdateButtons(scroll, back, forward);
        };

        // 버튼 한 번은 휠 한 칸과 같은 거리를 간다.
        back.Click += (_, _) => ScrollBy(-Mouse.MouseWheelDeltaForOneLine);
        forward.Click += (_, _) => ScrollBy(Mouse.MouseWheelDeltaForOneLine);
    }

    // 줄은 가로로만 넘친다. 세로 휠을 가로 스크롤로 쓴다. 안쪽 스크롤 영역이 휠을 먼저 삼키므로 내려가는 길에 받는다.
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        ScrollBy(-e.Delta);
        e.Handled = true;
    }

    protected override void OnSelectionChanged(SelectionChangedEventArgs e)
    {
        base.OnSelectionChanged(e);

        // 방금 넣은 항목은 배치가 끝나야 자리가 정해진다.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (SelectedItem is { } item && ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement container)
            {
                // 항목 끝에 딱 맞추면 선택된 탭이 줄의 여백으로 뻗는 곡선이 잘린다. 여백까지 보이게 한다.
                container.BringIntoView(new Rect(
                    -Padding.Left, 0, container.ActualWidth + Padding.Left + Padding.Right, container.ActualHeight));
            }
        });
    }

    private void ScrollBy(double delta)
    {
        if (_scroll is null)
        {
            return;
        }

        _pendingOffset = Math.Clamp((_pendingOffset ?? _scroll.HorizontalOffset) + delta, 0, _scroll.ScrollableWidth);
        _scroll.ScrollToHorizontalOffset(_pendingOffset.Value);
    }

    private static void UpdateButtons(ScrollViewer scroll, RepeatButton back, RepeatButton forward)
    {
        // 버튼을 보이면 그만큼 보이는 폭이 줄어든다. 버튼이 차지한 폭까지 더해 판정해야 보였다 숨었다를 되풀이하지 않는다.
        var buttons = back.Visibility == Visibility.Visible ? back.ActualWidth + forward.ActualWidth : 0;
        var visibility = scroll.ExtentWidth > scroll.ViewportWidth + buttons + Tolerance ? Visibility.Visible : Visibility.Collapsed;
        back.Visibility = visibility;
        forward.Visibility = visibility;
        back.IsEnabled = scroll.HorizontalOffset > Tolerance;
        forward.IsEnabled = scroll.HorizontalOffset < scroll.ScrollableWidth - Tolerance;
    }
}
