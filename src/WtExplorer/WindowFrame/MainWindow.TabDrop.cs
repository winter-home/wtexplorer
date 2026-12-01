using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using WtExplorer.Core;
using WtExplorer.Hosting;
using WtExplorer.Interop;
using ComTypes = System.Runtime.InteropServices.ComTypes;

namespace WtExplorer.WindowFrame;

// 뷰나 다른 앱에서 끌어 온 것을 탭 머리글에 놓으면 그 탭의 폴더에 놓는다. 놓는 일은 그 폴더의 셸 대상에 맡겨, 옮기기·복사와 확인·진행 창이 탐색기 창에 놓을 때와 같다.
public partial class MainWindow
{
    // 끄는 것을 탭 위에 이만큼 머물게 하면 그 탭으로 바꾼다. 지나가기만 하는 탭으로는 바꾸지 않는다.
    private static readonly TimeSpan DropHoverDelay = TimeSpan.FromMilliseconds(500);

    private readonly DispatcherTimer _dropHoverTimer = new() { Interval = DropHoverDelay };
    private readonly IDropTargetHelper _dropHelper = (IDropTargetHelper)new DragDropHelper();
    private FolderTab? _dropTab;
    private ShellDrop? _shellDrop;

    // 받지 않은 위치다. 같은 위치를 DragOver마다 다시 묻지 않는다.
    private byte[]? _dropRefused;
    private uint _dropEffect;

    // 한 끌기 동안 뷰가 없는 탭의 경로 풀기와 해제한 탭의 이력 위치 확인이다. DragOver마다 셸 스레드로 다시 묻지 않고, 끌기마다 새로 묻는다.
    // 진행 중인 조회는 ShellPath가 다른 뷰·끌기와 함께 쓴다. ShellPath는 끝난 작업을 곧 버리므로 끌기가 끝날 때까지 작업을 여기서 쥔다. 탭의 경로·이력 위치가 바뀌면(이름 바뀜을 따라감) 새 것으로 다시 묻는다.
    // 경로는 대소문자까지 견준다(표시 이름 경로는 대소문자만 다른 기기를 가리킬 수 있다). 이력 위치는 배열로 가린다(TabTrail.Place).
    private readonly Dictionary<string, Task<ShellPath.Resolution>> _dropResolving = new(StringComparer.Ordinal);
    private readonly Dictionary<byte[], Task<bool>> _dropChecking = new(ReferenceEqualityComparer.Instance);
    private bool _isDropShown;
    private bool _isDropLeaving;

    private void AttachTabDrop()
    {
        TabList.AllowDrop = true;
        TabList.DragEnter += OnTabDragOver;
        TabList.DragOver += OnTabDragOver;
        TabList.DragLeave += OnTabDragLeave;
        TabList.Drop += OnTabDrop;
        _dropHoverTimer.Tick += (_, _) =>
        {
            _dropHoverTimer.Stop();
            if (_dropTab is { } tab && _workspace.ActiveGroup.Tabs.Contains(tab))
            {
                _workspace.ActivateTab(tab);
            }
        };
    }

    // 줄 안의 요소 사이를 지날 때도 DragEnter가 온다. 끄는 그림은 줄에 처음 들어올 때만 도우미에 맡기고 그 뒤로는 움직임만 알린다.
    private void OnTabDragOver(object sender, DragEventArgs e)
    {
        if (e.Data is not ComTypes.IDataObject data)
        {
            return;
        }

        // 셸은 포인터가 멈춰 있어도 DragOver를 주기적으로 보내 이것만으로 스크롤이 이어진다.
        // 스크롤하면 알림의 요소(스크롤 전에 찾은 것)가 포인터 밑의 탭이 아닐 수 있다. 놓을 때 WPF가 다시 찾는 요소와 맞도록 스크롤 뒤의 배치에서 찾는다.
        var position = e.GetPosition(TabList);
        TabList.ScrollAtEdge(DragScrollStep, position);
        var at = ScreenPoint(position);
        var effect = TrackTabDrop(e, (object?)TabList.InputHitTest(position) ?? e.OriginalSource, data, at);
        if (_isDropShown)
        {
            _dropHelper.DragOver(ref at, effect);
        }
        else
        {
            _dropHelper.DragEnter(new WindowInteropHelper(this).Handle, data, ref at, effect);
            _isDropShown = true;
        }
    }

    // 줄 안의 요소 사이를 지날 때도 이 알림이 올라오고, 그때는 같은 처리 안에서 다음 요소의 DragEnter가 잇따른다.
    // 포인터가 줄 밖에 있으면 곧바로 끝낸다. 미루면 다음 창(뷰)이 도우미에 들어온 뒤에 떠남을 알려 그 창의 끄는 그림을 지운다.
    // 알림의 위치는 실제 포인터가 아닐 수 있어(창을 떠날 때 WPF는 마지막 요소의 원점을 준다) 커서 위치로 본다.
    // 줄 안이면(놓을 수 없는 곳에서 버튼을 놓음, Esc) 잇따르는 알림이 없을 때 끝낸다.
    private void OnTabDragLeave(object sender, DragEventArgs e)
    {
        if (CursorOnStrip() is null)
        {
            EndTabDrop();
            return;
        }

        _isDropLeaving = true;
        Dispatcher.BeginInvoke(() =>
        {
            if (_isDropLeaving)
            {
                EndTabDrop();
            }
        });
    }

    // 대상은 마지막 DragOver가 고른 것이다. 놓는 순간의 키 상태로 다시 묻지 않는다. 버튼이 빠진 상태로 덮이면 오른쪽 버튼 끌기의 메뉴가 뜨지 않는다.
    // 다만 마지막 DragOver 뒤에 탭이 닫히거나 줄이 밀려 놓은 탭이 그 대상의 탭이 아니면 놓지 않는다.
    // 머물기와 끄는 그림은 셸에 넘기기 전에 끝낸다. 셸이 놓는 동안 메뉴·확인 창을 띄우고 메시지를 돌리면 그사이 탭이 바뀌거나 그림이 남는다.
    private void OnTabDrop(object sender, DragEventArgs e)
    {
        if (e.Data is not ComTypes.IDataObject data)
        {
            return;
        }

        var drop = _shellDrop;
        _shellDrop = null;
        if (drop is not null && (TabAt(e.OriginalSource) != _dropTab || PlaceOf(_dropTab) is not { } place || !Native.ILIsEqual(drop.Place, place)))
        {
            drop.Dispose();
            drop = null;
        }

        var at = ScreenPoint(e.GetPosition(TabList));
        if (_isDropShown)
        {
            _isDropShown = false;
            _dropHelper.Drop(data, ref at, drop is null ? 0 : _dropEffect);
        }

        EndTabDrop();

        e.Effects = (DragDropEffects)(drop?.Drop(data, (uint)e.KeyStates, at, (uint)e.AllowedEffects) ?? 0);
        e.Handled = true;
    }

    private uint TrackTabDrop(DragEventArgs e, object source, ComTypes.IDataObject data, POINT at)
    {
        _isDropLeaving = false;
        var tab = TabAt(source);
        if (tab != _dropTab)
        {
            LeaveDropTab();
            _dropTab = tab;
            if (tab is not null && tab != _workspace.ActiveGroup.ActiveTab)
            {
                _dropHoverTimer.Start();
            }
        }

        // 끄는 동안 탭의 위치가 바뀌면(이름 바뀜을 따라감, 머물러 연 탭의 탐색) 새 위치의 대상으로 바꾼다.
        var place = PlaceOf(tab);
        if (_shellDrop is { } stale && (place is null || !Native.ILIsEqual(stale.Place, place)))
        {
            stale.Dispose();
            _shellDrop = null;
        }

        var keys = (uint)e.KeyStates;
        var effect = 0u;
        if (_shellDrop is { } drop)
        {
            effect = drop.Over(keys, at, (uint)e.AllowedEffects);
        }
        else if (place is not null && (_dropRefused is null || !Native.ILIsEqual(_dropRefused, place)))
        {
            effect = (uint)e.AllowedEffects;
            _shellDrop = ShellDrop.Enter(place, new WindowInteropHelper(this).Handle, data, keys, at, ref effect);
            _dropRefused = _shellDrop is null ? place : null;
        }

        _dropEffect = effect;
        e.Effects = (DragDropEffects)effect;
        e.Handled = true;
        return effect;
    }

    // 놓을 위치다. 열지 못한 탭은 없다. 검색 결과를 보이는 탭은 검색한 폴더다.
    // 뷰가 없는 탭은 경로를 UI 스레드 밖에서 풀고 풀릴 때까지 받지 않는다. 응답 없는 네트워크 경로는 푸는 데 수십 초가 걸린다.
    // 셸이 포인터가 멈춰 있어도 DragOver를 보내므로 풀린 뒤의 알림에서 받는다.
    // 탭을 열 때와 달리 폴더가 없으면 상위로 물러나지 않는다. 물러나면 다른 폴더에 놓인다.
    // 뷰를 해제한 탭은 다시 열 때 보일 이력의 지금 위치에 놓는다. 머물러 다시 열면 이력 위치에 닿을 때까지 뷰의 위치가 없어 그동안도 이력의 것을 쓴다.
    // 뷰가 없는 동안 셸 밖에서 지워졌으면 알림이 오지 않아, 그 위치도 UI 스레드 밖에서 있는지 본 뒤에 받는다.
    private byte[]? PlaceOf(FolderTab? tab)
    {
        if (tab is null)
        {
            return null;
        }

        if (_hosts.TryGetValue(tab, out var host))
        {
            return host.Problem is not null ? null : host.Place ?? (host.ResumePlace is { } resume ? Checked(resume) : null);
        }

        if (_trails.GetValueOrDefault(tab)?.Place is { } last)
        {
            return Checked(last);
        }

        if (!_dropResolving.TryGetValue(tab.Path, out var resolving))
        {
            resolving = ShellPath.ResolveAsync(tab.Path, exact: true);
            _dropResolving[tab.Path] = resolving;
        }

        return resolving.IsCompletedSuccessfully ? resolving.Result.IdList : null;
    }

    private byte[]? Checked(byte[] place)
    {
        if (!_dropChecking.TryGetValue(place, out var checking))
        {
            checking = ShellPath.ExistsAsync(place);
            _dropChecking[place] = checking;
        }

        return checking.IsCompletedSuccessfully && checking.Result ? place : null;
    }

    // 줄이 바뀌면(탭 닫힘, 그룹 바뀜, 앞 탭이 닫혀 밀림) 머물던 탭이 포인터 밑에서 빠질 수 있다. 떨어진 요소의 DragLeave는 줄까지 오지 않고,
    // 다음 DragOver 전에 놓으면 다른 요소에 놓여 줄에는 알림이 없다. 그러면 대상·타이머·끄는 그림이 남는다.
    // 배치가 끝난 뒤 포인터 밑이 그 탭이 아니면 끝낸다. 포인터가 줄에 있으면 다음 DragOver가 다시 시작한다.
    private void CheckDropTab()
    {
        if (_dropTab is null)
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (_dropTab is { } tab && (CursorOnStrip() is not { } at || TabList.InputHitTest(at) is not { } hit || TabAt(hit) != tab))
            {
                EndTabDrop();
            }
        });
    }

    // 커서가 이 창의 탭 줄 위에 있으면 줄 기준 위치다. 다른 창이 줄을 가린 곳은 줄 밖이다.
    private Point? CursorOnStrip() =>
        Native.GetCursorPos(out var cursor)
        && Native.GetAncestor(Native.WindowFromPoint(cursor), Native.GA_ROOT) == new WindowInteropHelper(this).Handle
        && TabList.PointFromScreen(new Point(cursor.X, cursor.Y)) is { X: >= 0, Y: >= 0 } at
        && at.X < TabList.ActualWidth
        && at.Y < TabList.ActualHeight
            ? at
            : null;

    private void LeaveDropTab()
    {
        _dropHoverTimer.Stop();
        _dropTab = null;
        _dropRefused = null;
        _shellDrop?.Dispose();
        _shellDrop = null;
    }

    private void EndTabDrop()
    {
        _isDropLeaving = false;
        LeaveDropTab();
        _dropResolving.Clear();
        _dropChecking.Clear();

        if (_isDropShown)
        {
            _isDropShown = false;
            _dropHelper.DragLeave();
        }
    }

    private POINT ScreenPoint(Point position)
    {
        var at = TabList.PointToScreen(position);
        return new POINT { X = (int)at.X, Y = (int)at.Y };
    }
}
