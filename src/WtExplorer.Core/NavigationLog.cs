namespace WtExplorer.Core;

// 결과 알림이 어느 탐색의 것인지다.
public enum NavigationEnd
{
    // 가장 뒤의 탐색의 결과다(가는 중인 탐색이 없을 때도).
    Latest,

    // 더 뒤의 탐색이 남았다. 이 결과는 그 탐색의 가는 곳을 고치지 않는다.
    Superseded,

    // 이미 끝난 탐색(뒤 탐색의 완료로 함께 끝난 것 포함)의 늦은 결과다. 지금 위치를 정하지 않는다.
    Late,
}

// 뷰가 셸에 시켰거나 셸이 시작을 알린 탐색을 차례대로 적는다. 셸의 알림은 위치만 주어 어느 탐색의 것인지 이 기록으로 가린다.
// 알림은 들어온 차례대로 하나씩 끝까지 처리해야 한다(부르는 쪽이 지킨다). 위치 비교(isSame)는 메시지를 돌려 그 사이 탐색을 시키거나(Begin)
// 거절될(Cancel) 수 있어, 알림마다 들어온 차례(Arrive)를 받아 그 뒤에 시킨 탐색은 그 알림의 짝에서 빼고, 비교 중에 거절된 탐색도 짝에서 뺀다.
public sealed class NavigationLog<T>(Func<T, T, bool> isSame) where T : class
{
    // 끝난 탐색의 늦은 결과를 알아보려고 남겨 두는 수다. 늦은 결과는 곧 오므로 최근 것만 둔다.
    private const int FinishedLimit = 16;

    private readonly List<Navigation> _entries = [];
    private readonly List<Navigation> _finished = [];
    private long _order;

    public sealed class Navigation
    {
        internal Navigation(T location, bool hasStarted, long order)
        {
            Location = location;
            HasStarted = hasStarted;
            Order = order;
        }

        internal T Location { get; }

        internal bool HasStarted { get; set; }

        internal long Order { get; }
    }

    public T? Pending => _entries.Count > 0 ? _entries[^1].Location : null;

    // 셸에 시키기 전에 적는다. 첫 탐색은 시작 알림과 결과가 시키는 호출 안에서 온다.
    public Navigation Begin(T location)
    {
        var navigation = new Navigation(location, hasStarted: false, ++_order);
        _entries.Add(navigation);
        return navigation;
    }

    // 셸이 받지 않았다. 셸이 바꿔 간 탐색은 새 항목으로 대신해 시킨 쪽의 항목은 기록에 없어, 그 호출이 거절돼도 셸이 시작한 탐색은 지우지 않는다.
    // 시키는 호출 안에서 뒤 탐색의 완료로 함께 끝났어도 지운다. 남기면 그곳의 결과를 늦은 것으로 본다.
    public void Cancel(Navigation navigation)
    {
        _entries.Remove(navigation);
        _finished.Remove(navigation);
    }

    // 알림이 들어온 차례다. 처리를 미룬 알림도 들어올 때 받아 둔다.
    public long Arrive() => ++_order;

    // 시작 알림이다. 끝난 탐색과는 짝짓지 않는다(최근 폴더로 다시 들어감). 짝이 없으면 셸이 스스로 시작한 탐색(뷰 안에서 연 폴더, 시킨 곳을 셸이 바꿔 간 것)이라 새로 적는다.
    // 셸은 받은 차례대로 시작하므로 시작을 알리지 않은 가장 앞의 탐색을 셸이 바꿔 간 것으로 보고 그 자리를 대신한다. 남겨 두면 뒤에 같은 곳으로 다시 시킨 탐색의 알림을 가져간다.
    // 그런 탐색이 없으면 그 알림 뒤에 시킨 탐색보다 앞에 적는다. 새로 적은 탐색이 가장 뒤의 것이면(새 가는 곳) 참을 돌려준다.
    public bool Start(T location, long arrival)
    {
        var unstarted = _entries.FindAll(navigation => !navigation.HasStarted && navigation.Order < arrival);
        // 앞 후보를 비교하는 사이 거절된 후보는 비교하지 않고, 비교하는 사이 거절된 후보는 짝짓지 않는다.
        if (unstarted.Find(navigation => IsKept(navigation) && isSame(navigation.Location, location) && IsKept(navigation)) is { } found)
        {
            found.HasStarted = true;
            return false;
        }

        var index = _entries.FindIndex(navigation => !navigation.HasStarted && navigation.Order < arrival);
        if (index >= 0)
            _entries[index] = new Navigation(location, hasStarted: true, _entries[index].Order);
        else
        {
            index = _entries.FindIndex(navigation => navigation.Order > arrival);
            index = index < 0 ? _entries.Count : index;
            _entries.Insert(index, new Navigation(location, hasStarted: true, arrival));
        }

        return index == _entries.Count - 1;
    }

    // 결과(완료·실패)다. 같은 곳의 후보는 시작을 알린 가장 뒤의 탐색, 최근 끝난 탐색, 시작을 알리지 않은 가장 뒤의 탐색 차례로 본다.
    // 결과는 시작 알림보다 늦어, 시작을 알리지 않은 탐색보다 끝난 탐색의 늦은 결과를 먼저 본다.
    // 위치를 모르거나 같은 곳이 없으면 셸이 위치를 바꿔 알린 것으로 보고 그 전에 있던 가장 뒤의 탐색의 결과로 본다.
    // 그런 탐색이 없으면 시작을 알리지 않은 셸의 탐색이라, 그 뒤에 시킨 탐색이 남았을 때만 밀려난 것이다.
    public NavigationEnd End(T? location, long arrival, bool isCompleted)
    {
        if (location is not null)
        {
            var candidates = Enumerable.Reverse(_entries.FindAll(navigation => navigation.HasStarted && navigation.Order < arrival))
                .Concat(Enumerable.Reverse(_finished))
                .Concat(Enumerable.Reverse(_entries.FindAll(navigation => !navigation.HasStarted && navigation.Order < arrival)))
                .ToList();
            // 앞 후보를 비교하는 사이 거절된 후보는 비교하지 않고, 비교하는 사이 거절된 후보는 짝짓지 않는다.
            if (candidates.Find(navigation => IsKept(navigation) && isSame(navigation.Location, location) && IsKept(navigation)) is { } found)
                return _entries.Contains(found) ? Finish(_entries.IndexOf(found), isCompleted) : NavigationEnd.Late;
        }

        var index = _entries.FindLastIndex(navigation => navigation.Order < arrival);
        if (index >= 0)
            return Finish(index, isCompleted);
        return _entries.Count > 0 ? NavigationEnd.Superseded : NavigationEnd.Latest;
    }

    private bool IsKept(Navigation navigation) => _entries.Contains(navigation) || _finished.Contains(navigation);

    // 완료는 뷰가 그곳에 닿아 앞의 탐색도 함께 끝낸다. 실패는 뷰를 옮기지 않아 그 탐색만 끝내고, 앞의 탐색은 결과를 기다린다.
    private NavigationEnd Finish(int index, bool isCompleted)
    {
        var isSuperseded = index < _entries.Count - 1;
        var start = isCompleted ? 0 : index;
        _finished.AddRange(_entries.GetRange(start, index + 1 - start));
        _entries.RemoveRange(start, index + 1 - start);
        if (_finished.Count > FinishedLimit)
            _finished.RemoveRange(0, _finished.Count - FinishedLimit);
        return isSuperseded ? NavigationEnd.Superseded : NavigationEnd.Latest;
    }
}
