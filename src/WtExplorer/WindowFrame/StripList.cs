using System.Collections.Specialized;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using WtExplorer.Interop;

namespace WtExplorer.WindowFrame;

[TemplatePart(Name = ScrollPart, Type = typeof(ScrollViewer))]
[TemplatePart(Name = BackPart, Type = typeof(RepeatButton))]
[TemplatePart(Name = ForwardPart, Type = typeof(RepeatButton))]
[TemplatePart(Name = DropMarkPart, Type = typeof(FrameworkElement))]
internal sealed class StripList : ListBox
{
    private const string ScrollPart = "PART_Scroll";
    private const string BackPart = "PART_Back";
    private const string ForwardPart = "PART_Forward";
    private const string DropMarkPart = "PART_DropMark";

    // 배치가 내는 위치와 폭은 소수라 끝에 닿아도 딱 맞아떨어지지 않는다.
    private const double Tolerance = 0.5;

    private const double EdgeZone = 24;

    // 탐색기처럼 강조된 항목의 양옆에는 구분선을 그리지 않는다. 항목은 이웃의 상태를 모르므로 줄이 정해 준다.
    private static readonly DependencyPropertyKey SeparatedPropertyKey = DependencyProperty.RegisterAttachedReadOnly(
        "Separated", typeof(bool), typeof(StripList), new FrameworkPropertyMetadata(false));

    public static readonly DependencyProperty SeparatedProperty = SeparatedPropertyKey.DependencyProperty;

    // 강조(포인터가 올라감·선택·끌어 온 것을 놓을 대상)는 항목 템플릿이 켠다. 놓을 대상은 끄는 동안 포인터를 잡고 있어 IsMouseOver로 알 수 없다.
    public static readonly DependencyProperty HighlightedProperty = DependencyProperty.RegisterAttached(
        "Highlighted", typeof(bool), typeof(StripList), new FrameworkPropertyMetadata(false, OnHighlightedChanged));

    private readonly TranslateTransform _dropMarkShift = new();
    private ScrollViewer? _scroll;
    private FrameworkElement? _dropMark;
    private Drag? _drag;
    private HwndSource? _source;
    private bool _separatorsPending;

    // 스크롤 요청은 다음 배치에서 반영된다. 그 전에 이어 온 입력은 아직 반영되지 않은 이 위치에 더해야 사라지지 않는다.
    private double? _pendingOffset;

    // 항목이 넘치는지 가릴 폭이다. 스크롤 영역은 내용을 폭 제한 없이 재고, 보이는 폭은 줄인 내용에 맞춰 함께 줄어 다시 늘지 않는다.
    // 그래서 줄이 받은 폭에서 여백을 뺀 값을 쓴다.
    internal double ItemsWidth { get; private set; } = double.PositiveInfinity;

    internal FitPanel? FitHost { get; set; }

    public static bool GetSeparated(DependencyObject element) => (bool)element.GetValue(SeparatedProperty);

    public static bool GetHighlighted(DependencyObject element) => (bool)element.GetValue(HighlightedProperty);

    public static void SetHighlighted(DependencyObject element, bool value) => element.SetValue(HighlightedProperty, value);

    public StripList()
    {
        // 켜 두면 글자 키와 Esc가 탭이나 그룹을 바꾼다. 항목의 찾을 글자가 따로 없어 형식 이름과 견주고, Esc 같은 제어 글자는 모든 항목에 맞는다.
        IsTextSearchEnabled = false;

        // 누른 항목이 누름을 처리한 뒤에 받는다. 그때 목록이 포인터를 잡았는지로 항목을 누른 것인지 가린다.
        AddHandler(MouseLeftButtonDownEvent, new MouseButtonEventHandler(OnPressed), handledEventsToo: true);

        Loaded += (_, _) => (_source = PresentationSource.FromVisual(this) as HwndSource)?.AddHook(HorizontalWheelProc);
        Unloaded += (_, _) =>
        {
            _source?.RemoveHook(HorizontalWheelProc);
            _source = null;
        };
    }

    // 터치패드의 가로 제스처와 가로 휠은 WM_MOUSEHWHEEL로 온다. WPF는 이것을 휠 이벤트로 올리지 않아 창 메시지에서 받는다.
    private IntPtr HorizontalWheelProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // 닫히는 창은 창 핸들이 사라지기 전에 화면 트리에서 먼저 떨어지고, 그 뒤의 좌표 변환은 예외를 던진다.
        if (msg != Native.WM_MOUSEHWHEEL || PresentationSource.FromVisual(this) is null)
        {
            return IntPtr.Zero;
        }

        // 포인터가 이 줄 위에 있는지는 메시지의 화면 좌표로 본다. 끄는 중에는 끌기를 시작한 줄이 포인터를 잡아 다른 줄 위에서도 IsMouseOver가 참이다.
        var pointer = PointFromScreen(new Point((short)(long)lParam, (short)((long)lParam >> 16)));
        if (pointer.X >= 0 && pointer.X < ActualWidth && pointer.Y >= 0 && pointer.Y < ActualHeight)
        {
            // 양수가 오른쪽이다.
            ScrollBy((short)((long)wParam >> 16));
            handled = true;
        }

        return IntPtr.Zero;
    }

    // 항목을 끌기 시작할 때와 끄는 포인터가 움직일 때 끄는 항목을 알린다.
    public event Action<object>? DragMoved;

    // 끌기가 끝나면 끌던 항목과, 놓았는지(취소가 아닌지)를 알린다.
    public event Action<object, bool>? DragEnded;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild(ScrollPart) is not ScrollViewer scroll
            || GetTemplateChild(BackPart) is not RepeatButton back
            || GetTemplateChild(ForwardPart) is not RepeatButton forward
            || GetTemplateChild(DropMarkPart) is not FrameworkElement dropMark)
        {
            Debug.Fail("StripList의 템플릿에는 스크롤 영역과 스크롤 버튼 두 개, 놓을 자리의 표시가 있어야 한다.");
            return;
        }

        _scroll = scroll;
        _dropMark = dropMark;
        dropMark.RenderTransform = _dropMarkShift;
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

    protected override Size MeasureOverride(Size constraint)
    {
        var width = Math.Max(0, constraint.Width - Padding.Left - Padding.Right);
        if (width != ItemsWidth)
        {
            ItemsWidth = width;

            // 패널만 무효로 하면 스크롤 영역이 앞서 잰 내용 폭을 그대로 써서 줄이 다시 넓어지지 않는다. 이번 잼에서 패널까지 다시 재게 한다.
            for (DependencyObject? node = FitHost; node is not null && node != this; node = VisualTreeHelper.GetParent(node))
            {
                (node as UIElement)?.InvalidateMeasure();
            }

            // 창이 좁아지면 선택된 항목이 가려질 수 있다. 보이는 폭은 스크롤 버튼이 나타날 때도 바뀌므로 줄이 받은 폭이 바뀔 때만 맞춘다.
            BringSelectedIntoView();
        }

        return base.MeasureOverride(constraint);
    }

    protected override void OnSelectionChanged(SelectionChangedEventArgs e)
    {
        base.OnSelectionChanged(e);
        BringSelectedIntoView();
    }

    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        base.PrepareContainerForItemOverride(element, item);
        ScheduleSeparators();
    }

    private static void OnHighlightedChanged(DependencyObject container, DependencyPropertyChangedEventArgs e) =>
        (ItemsControlFromItemContainer(container) as StripList)?.ScheduleSeparators();

    // 그룹을 바꾸면 탭이 하나씩 빠지고 들어와 알림이 몰린다. 한 번만 계산하도록 모은다.
    // 항목을 빼거나 옮기면 항목 상자는 그 알림의 처리가 다 끝난 뒤에야 새 순서로 맞춰지므로 그 뒤에 계산한다. 그리기보다 먼저 돈다.
    private void ScheduleSeparators()
    {
        if (_separatorsPending)
        {
            return;
        }

        _separatorsPending = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Normal, UpdateSeparators);
    }

    private void UpdateSeparators()
    {
        _separatorsPending = false;
        DependencyObject? previous = null;
        for (var index = 0; index < Items.Count; index++)
        {
            var container = ItemContainerGenerator.ContainerFromIndex(index);
            container?.SetValue(SeparatedPropertyKey, Separates(previous, container));
            previous = container;
        }
    }

    private static bool Separates(DependencyObject? previous, DependencyObject container) =>
        previous is not null && !GetHighlighted(previous) && !GetHighlighted(container);

    private void BringSelectedIntoView()
    {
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

    // 포인터 자리에 놓으면 항목이 갈 자리를 돌려주고 거기에 표시를 둔다. 포인터가 이 줄의 높이를 벗어났거나 자리가 그대로면 null을 돌려주고 표시를 지운다.
    public int? ShowDropIndex(object item)
    {
        var index = FindDropIndex(item, out var edge);
        if (_scroll is not null && _dropMark is not null)
        {
            _dropMark.Visibility = index is null ? Visibility.Collapsed : Visibility.Visible;

            // 놓을 자리가 스크롤되어 보이는 범위 밖이면 표시는 그쪽 끝에 둔다.
            _dropMarkShift.X = Math.Clamp(edge - _dropMark.Width / 2, 0, Math.Max(0, _scroll.ActualWidth - _dropMark.Width));
        }

        return index;
    }

    public void HideDropMark() => _dropMark?.Visibility = Visibility.Collapsed;

    // 다른 줄에서 끌어 온 포인터 밑의 항목을 찾는다. 포인터를 잡고 있는 동안에는 포인터 밑의 요소를 입력 시스템에 물을 수 없어 자리로 찾는다.
    public object? ItemUnderPointer()
    {
        if (PointerInRow() is not { } pointer || pointer.X < 0 || pointer.X >= _scroll!.ActualWidth)
        {
            return null;
        }

        // 이웃한 항목이 만나는 경계는 뒤 항목의 것으로 친다. 양쪽에 다 넣으면 보이는 범위의 첫 자리에서 스크롤되어 가려진 앞 항목이 잡힌다.
        var at = ItemBounds().FindIndex(bounds =>
            pointer.X >= bounds.Left && pointer.X < bounds.Right && pointer.Y >= bounds.Top && pointer.Y < bounds.Bottom);
        return at < 0 ? null : Items[at];
    }

    // 한 번 부르면 한 걸음만 간다. 끄는 동안 주기적으로 불러야 스크롤이 이어진다.
    // OLE 끌기 중에는 Mouse 위치가 갱신되지 않아 알림이 준 위치(이 줄 기준)를 받는다.
    public void ScrollAtEdge(double step, Point? at = null)
    {
        if (PointerInRow(at) is not { } pointer)
        {
            return;
        }

        if (pointer.X < EdgeZone)
        {
            ScrollBy(-step);
        }
        else if (pointer.X >= _scroll!.ActualWidth - EdgeZone)
        {
            ScrollBy(step);
        }

        // 스크롤 요청은 다음 배치에서 반영된다. 지금 반영해야 이어서 찾는 놓을 자리가 스크롤된 뒤의 항목 위치로 정해진다.
        _scroll!.UpdateLayout();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag is not { } drag)
        {
            return;
        }

        if (!drag.Started)
        {
            // 누른 항목이 아니라 줄을 기준으로 잰다. 일부만 보이던 항목은 누르면 선택을 따라 스크롤되어 포인터 밑에서 움직인다.
            var moved = e.GetPosition(this) - drag.Origin;
            if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            _drag = drag with { Started = true };
            ComponentDispatcher.ThreadPreprocessMessage += OnThreadMessage;
        }

        DragMoved?.Invoke(drag.Item);
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        EndDrag(dropped: true);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (e.OriginalSource == _scroll)
        {
            EndDrag(dropped: false);
        }
    }

    protected override void OnItemsChanged(NotifyCollectionChangedEventArgs e)
    {
        base.OnItemsChanged(e);

        ScheduleSeparators();

        // 끄는 동안에도 모델은 바뀐다. 끌던 항목이 줄에서 빠지면 놓을 것이 없다.
        if (_drag is { } drag && !Items.Contains(drag.Item))
        {
            EndDrag(dropped: false);
        }
    }

    private void OnPressed(object sender, MouseButtonEventArgs e)
    {
        // 닫기 버튼과 이름을 고치는 칸은 누름을 스스로 쓰고, 그때는 목록이 포인터를 잡지 않는다.
        if (_scroll is null || Mouse.Captured != this
            || e.OriginalSource is not DependencyObject source || ContainerFromElement(source) is not ListBoxItem container)
        {
            return;
        }

        // 포인터를 목록 대신 스크롤 영역이 잡게 한다. 목록이 잡고 있으면 누른 채 지나가는 항목마다 선택된다.
        // 누를 때부터 잡아 두어야 줄 밖으로 빠르게 나간 끌기를 놓치지 않는다.
        if (_scroll.CaptureMouse())
        {
            _drag = new Drag(container.Content, e.GetPosition(this), Started: false);
        }
    }

    // 끄는 동안의 Esc는 키 입력이 가는 곳과 상관없이 받는다. 끄는 중에도 포커스는 Tab으로 줄 밖에 나가거나 내장 뷰로 넘어갈 수 있다.
    private void OnThreadMessage(ref MSG message, ref bool handled)
    {
        if (message.message == Native.WM_KEYDOWN && message.wParam == Native.VK_ESCAPE)
        {
            EndDrag(dropped: false);
            handled = true;
        }
    }

    private void EndDrag(bool dropped)
    {
        if (_drag is not { } drag)
        {
            return;
        }

        // 포인터를 놓아 주면 그 알림으로 여기에 다시 들어온다. 먼저 비워 한 번만 끝낸다.
        _drag = null;
        _scroll?.ReleaseMouseCapture();
        if (drag.Started)
        {
            ComponentDispatcher.ThreadPreprocessMessage -= OnThreadMessage;
            DragEnded?.Invoke(drag.Item, dropped);
        }
    }

    private int? FindDropIndex(object item, out double edge)
    {
        edge = 0;
        var from = Items.IndexOf(item);
        if (from < 0 || PointerInRow() is not { } pointer)
        {
            return null;
        }

        // 포인터가 줄의 좌우 밖에 있으면 보이는 범위의 그쪽 끝에 있는 것으로 본다.
        var x = Math.Clamp(pointer.X, 0, _scroll!.ActualWidth);
        var bounds = ItemBounds();
        var gap = bounds.TakeWhile(each => x >= each.Left + each.Width / 2).Count();
        edge = gap < bounds.Count ? bounds[gap].Left : bounds[^1].Right;

        // 항목 사이의 틈을 항목을 빼낸 뒤의 자리로 바꾼다. 자기 앞뒤의 틈은 옮겨도 제자리다.
        var index = gap > from ? gap - 1 : gap;
        return index == from ? null : index;
    }

    // 끌어 놓기는 포인터가 이 줄의 높이 안에 있을 때만 받는다. 좌우로는 줄 밖이어도 받는다. 위치는 스크롤 영역 기준이다.
    private Point? PointerInRow(Point? at = null) =>
        _scroll is { } scroll && (at is { } given ? TranslatePoint(given, scroll) : Mouse.GetPosition(scroll)) is var pointer
        && pointer.Y >= 0 && pointer.Y < scroll.ActualHeight
            ? pointer
            : null;

    private List<Rect> ItemBounds() =>
    [
        .. Enumerable.Range(0, Items.Count).Select(index =>
            ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement container
                ? new Rect(container.TranslatePoint(default, _scroll), container.RenderSize)
                : Rect.Empty),
    ];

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

    private readonly record struct Drag(object Item, Point Origin, bool Started);
}
