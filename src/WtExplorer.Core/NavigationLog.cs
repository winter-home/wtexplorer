namespace WtExplorer.Core;

// 결과 알림이 어느 탐색의 것인지다.
public enum NavigationEnd
{
    // 가장 뒤의 탐색의 결과다(가는 중인 탐색이 없을 때도).
    Latest,

    // 더 뒤의 탐색이 남았다. 이 결과는 그 탐색의 가는 곳을 고치지 않는다.
    Superseded,

    // 이미 끝난 탐색(뒤 탐색의 완료로 함께 끝난 것 포함)의 늦은 결과다. 지금 위치를 정하지 않는다.
    // 끝내 실패로 뺀 탐색의 늦은 실패도 이것이다(늦은 완료는 뷰가 닿은 곳이라 가장 뒤·밀려남으로 판정한다).
    Late,
}

// 뷰가 셸에 시켰거나 시킬 탐색, 셸이 시작을 알린 탐색을 차례대로 적는다. 셸의 알림은 위치만 주어 어느 탐색의 것인지 이 기록으로 가린다.
// 알림은 들어온 차례대로 하나씩 끝까지 처리해야 한다(부르는 쪽이 지킨다). 위치 비교(isSame)는 메시지를 돌려 그 사이 탐색을 시키거나(Send)
// 거절되거나(Cancel) 다시 시키기의 상태가 바뀔(Wait·Redirect·GiveUp) 수 있어, 알림마다 들어온 차례(Arrive)를 받아 그 뒤에 시킨 탐색은 그 알림의 짝에서 빼고,
// 비교 중에 후보에서 빠진 탐색도 짝에서 뺀다.
public sealed class NavigationLog<T>(Func<T, T, bool> isSame) where T : class
{
    // 끝난 탐색의 늦은 결과를 알아보려고 남겨 두는 수다. 늦은 결과는 곧 오므로 최근 것만 둔다.
    private const int FinishedLimit = 16;

    private readonly List<Navigation> _entries = [];
    private readonly List<Navigation> _finished = [];
    private long _order;

    // 결과 기다림이 끝난 수다(결과가 옴, 끝난 기록에서 밀려남). 위치 비교 중에 끝내 실패로 뺀 탐색의 기다림도 그 결과로 끝났음을 알아보려고 센다.
    private long _waitsEnded;

    // 셸에 아직 시키지 않은 탐색(시킬 준비 중, 셸이 받지 않아 다시 시킬 것)의 차례다. 어느 알림보다도 뒤라 알림의 짝·대신할 자리·위치 없는 결과의 대상에서 빠지고,
    // 그 사이 셸이 시작을 알린 탐색은 그 앞에 적는다. 셸에 시키는 때(Send)에 차례를 받는다.
    private const long Unsent = long.MaxValue;

    public sealed class Navigation
    {
        internal Navigation(T location, bool hasStarted, long order)
        {
            Location = location;
            HasStarted = hasStarted;
            Order = order;
        }

        public T Location { get; }

        internal bool HasStarted { get; set; }

        internal long Order { get; set; }

        // 셸이 받지 않아(바쁨) 다시 시킬 탐색이다. 셸이 받은 다른 탐색이 대신하면 기록에서 빠진다.
        internal bool IsWaiting { get; set; }

        // 처음 기다리기 시작한 차례다(갈 곳을 바꾸면 그때). 그 뒤에 들어온 알림만 다시 시키기를 그만두게 한다.
        internal long WaitingSince { get; set; } = Unsent;

        // 따라가기가 끝내 실패해 결과를 기다리지 않고 끝난 것으로 둔 탐색이다. 결과가 오면 지운다.
        internal bool IsGivenUp { get; set; }
    }

    public T? Pending => _entries.Count > 0 ? _entries[^1].Location : null;

    // 끝내 실패로 끝난 것으로 둔 탐색 중 셸이 아직 결과를 알리지 않은 것이 있다. 그동안 셸은 다음 탐색을 받지 않을 수 있다.
    public bool AwaitsGivenUp => _finished.Any(navigation => navigation.IsGivenUp);

    // 시킬 탐색을 가는 곳으로 적는다. 시키기 전에 메시지를 돌리는 일(떠남 알림)이 있으면 그 사이 들어온 알림과 짝짓지 않게 차례는 시킬 때 받는다.
    public Navigation Prepare(T location)
    {
        var navigation = new Navigation(location, hasStarted: false, Unsent);
        _entries.Add(navigation);
        return navigation;
    }

    // 셸에 시키기 바로 전이다(첫 탐색은 시작 알림과 결과가 시키는 호출 안에서 온다). 다시 시키는 탐색도 이때 새 차례를 받는다.
    // 자리도 시킨 탐색·기다리는 탐색의 뒤(시킬 준비 중인 탐색의 앞)로 옮긴다. 떠남 알림 중 끼어든 탐색이 먼저 시켜졌으면 기록의 자리와 시킨 차례가 다르다.
    public void Send(Navigation navigation)
    {
        if (!_entries.Remove(navigation))
            return;
        navigation.Order = ++_order;
        navigation.IsWaiting = false;
        _entries.Insert(_entries.FindLastIndex(entry => IsSent(entry) || entry.IsWaiting) + 1, navigation);
    }

    // 셸이 받았다. 그 앞에서 다시 시키기를 기다리던 탐색은 이 탐색이 대신한다.
    public void Accept(Navigation navigation)
    {
        var index = _entries.IndexOf(navigation);
        foreach (var waiting in _entries.Take(Math.Max(index, 0)).Where(entry => entry.IsWaiting).ToList())
            _entries.Remove(waiting);
    }

    // 셸이 앞 탐색 때문에 받지 않았다. 가는 곳으로 남겨 두고 다시 시킨다.
    public void Wait(Navigation navigation)
    {
        navigation.Order = Unsent;
        navigation.IsWaiting = true;
        if (navigation.WaitingSince == Unsent)
            navigation.WaitingSince = ++_order;
    }

    // 다시 시키기를 기다리는 가장 뒤의 탐색이 갈 곳을 바꾼다. 기다리는 중이 아니거나(시키는 중, 끝남) 뒤에 시킬 탐색이 있으면 바꾸지 않는다(null).
    // 위치 비교 중에 바뀐 것을 비교 뒤 확인이 가려내도록 새 항목으로 대신한다. 바꾼 뒤의 알림만 이것을 그만두게 하도록 적은 차례도 새로 받는다.
    public Navigation? Redirect(Navigation navigation, T location)
    {
        if (!IsWaiting(navigation) || !IsLatest(navigation))
            return null;
        var redirected = new Navigation(location, hasStarted: false, Unsent) { IsWaiting = true, WaitingSince = ++_order };
        _entries[^1] = redirected;
        return redirected;
    }

    // 따라가기가 끝내 실패했다. 결과를 기다리던 앞 탐색도 함께 끝난 것으로 두어 가는 곳에서 빼고(그 결과는 EndFinished가 판정한다), 앞에서 기다리던 다시 시키기도 그만둔다.
    public void GiveUp(Navigation navigation)
    {
        var index = _entries.IndexOf(navigation);
        if (index < 0)
            return;
        var earlier = _entries.Take(index).Where(entry => IsSent(entry) || entry.IsWaiting).ToList();
        _entries.Remove(navigation);
        _entries.RemoveAll(earlier.Contains);
        var sent = earlier.Where(IsSent).ToList();
        sent.ForEach(entry => entry.IsGivenUp = true);
        AddFinished(sent);
    }

    // 결과를 기다리거나 시킬 탐색으로 남았다. 끝났거나 거절됐거나 다른 탐색이 대신했으면 아니다.
    public bool Contains(Navigation navigation) => _entries.Contains(navigation);

    public bool IsWaiting(Navigation navigation) => navigation.IsWaiting && _entries.Contains(navigation);

    // 남아 있고 셸이 시작을 알리지 않았다(기다림, 시키는 중 포함).
    public bool IsUnstarted(Navigation navigation) => !navigation.HasStarted && _entries.Contains(navigation);

    public bool IsLatest(Navigation navigation) => _entries.Count > 0 && _entries[^1] == navigation;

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
    // 끝내 실패로 끝난 것으로 둔 탐색은 셸이 받았던 것이라 시작을 알리지 않은 탐색과 함께 시킨 차례로 보고, 짝이 되면 그 자리로 되살린다.
    // 셸은 받은 차례대로 시작하므로 시작을 알리지 않은 가장 앞의 탐색을 셸이 바꿔 간 것으로 보고 그 자리를 대신한다. 남겨 두면 뒤에 같은 곳으로 다시 시킨 탐색의 알림을 가져간다.
    // 그 전에 다시 시키기를 기다리는 같은 곳이 있으면 셸이 그리로 바로 간 것이라 그 탐색이 시작한 것으로 본다.
    // 그런 탐색도 없으면 그 알림 뒤에 시킨 탐색보다 앞에 적는다. 셸이 받은 새 탐색이라 알림 전부터 기다리던 다시 시키기는 그만둔다(앞 탐색의 자리를 대신한 것은 그대로 둔다).
    // 적은 탐색이 가장 뒤의 것이면(새 가는 곳) 참을 돌려준다.
    public bool Start(T location, long arrival)
    {
        // 비교 중에 기록에서 빠진 것은 뺀다(끝내 실패로 뺀 것은 결과를 기다리는 동안 후보로 남는다).
        bool IsUnstartedCandidate(Navigation navigation) =>
            !navigation.HasStarted && IsCandidate(navigation, arrival) && (_entries.Contains(navigation) || navigation.IsGivenUp);
        var unstarted = _entries.Concat(_finished).Where(IsUnstartedCandidate).OrderBy(navigation => navigation.Order).ToList();
        // 앞 후보를 비교하는 사이 후보에서 빠진 것은 비교하지 않고, 비교하는 사이 빠진 것은 짝짓지 않는다.
        if (unstarted.Find(navigation => IsUnstartedCandidate(navigation) && isSame(navigation.Location, location) && IsUnstartedCandidate(navigation)) is { } found)
            return MarkStarted(found, found);

        var waiting = _entries.FindAll(navigation => IsWaitingBefore(navigation, arrival));
        if (waiting.Find(navigation => IsWaitingBefore(navigation, arrival) && isSame(navigation.Location, location) && IsWaitingBefore(navigation, arrival)) is { } went)
        {
            went.IsWaiting = false;
            went.HasStarted = true;
            went.Order = arrival;
            return false;
        }

        if (unstarted.Find(IsUnstartedCandidate) is { } replaced)
            return MarkStarted(replaced, new Navigation(location, hasStarted: true, replaced.Order));

        var index = _entries.FindIndex(navigation => navigation.Order > arrival);
        var started = new Navigation(location, hasStarted: true, arrival);
        _entries.Insert(index < 0 ? _entries.Count : index, started);
        _entries.RemoveAll(navigation => IsWaitingBefore(navigation, arrival));
        return IsLatest(started);
    }

    // 시작을 알리지 않은 탐색이 시작했다(셸이 바꿔 갔으면 started가 그 자리를 대신함). 끝내 실패로 끝난 것으로 둔 탐색이면 시킨 차례의 자리로 되살린다.
    // 되살리면 결과 기다림은 그 탐색의 결과로 이어져 기다림이 끝났다고 알리지 않는다(실패하면 가장 뒤 탐색의 실패로 처리됨).
    // 시킨 탐색이 그대로 시작했으면 가는 곳은 이미 알렸다.
    private bool MarkStarted(Navigation unstarted, Navigation started)
    {
        started.HasStarted = true;
        var index = _entries.IndexOf(unstarted);
        if (index >= 0)
        {
            _entries[index] = started;
            return started != unstarted && IsLatest(started);
        }

        _finished.Remove(unstarted);
        unstarted.IsGivenUp = false;
        var at = _entries.FindIndex(navigation => navigation.Order > started.Order);
        _entries.Insert(at < 0 ? _entries.Count : at, started);
        return IsLatest(started);
    }

    // 결과(완료·실패)다. 같은 곳의 후보는 시작을 알린 가장 뒤의 탐색, 결과를 기다리는 끝내 실패한 탐색, 최근 끝난 탐색, 시작을 알리지 않은 가장 뒤의 탐색 차례로 본다.
    // 결과는 시작 알림보다 늦어, 시작을 알리지 않은 탐색보다 끝난 탐색의 늦은 결과를 먼저 본다.
    // 위치를 모르거나 같은 곳이 없으면 셸이 위치를 바꿔 알린 것으로 보고 그 전에 있던 가장 뒤의 탐색의 결과로 본다.
    // 그런 탐색이 없으면 시작을 알리지 않은 셸의 탐색이라, 그 뒤에 시킨 탐색이 남았을 때만 밀려난 것이다.
    // endedWait는 이 결과로(위치 비교 중에 끝내 실패로 뺀 탐색 포함) 결과를 기다리는 끝내 실패한 탐색이 남지 않게 됐다는 것이다.
    public NavigationEnd End(T? location, long arrival, bool isCompleted, out bool endedWait)
    {
        var ended = _waitsEnded;
        var end = EndCore(location, arrival, isCompleted);
        endedWait = _waitsEnded != ended && !AwaitsGivenUp;
        return end;
    }

    private NavigationEnd EndCore(T? location, long arrival, bool isCompleted)
    {
        if (location is not null)
        {
            var candidates = Enumerable.Reverse(_entries.FindAll(navigation => navigation.HasStarted && IsCandidate(navigation, arrival)))
                .Concat(Enumerable.Reverse(_finished.FindAll(navigation => navigation.IsGivenUp && IsCandidate(navigation, arrival))))
                .Concat(Enumerable.Reverse(_finished.FindAll(navigation => !navigation.IsGivenUp && IsCandidate(navigation, arrival))))
                .Concat(Enumerable.Reverse(_entries.FindAll(navigation => !navigation.HasStarted && IsCandidate(navigation, arrival))))
                .ToList();
            // 앞 후보를 비교하는 사이 후보에서 빠진 것은 비교하지 않고, 비교하는 사이 빠진 것은 짝짓지 않는다.
            if (candidates.Find(navigation => IsCandidate(navigation, arrival) && isSame(navigation.Location, location) && IsCandidate(navigation, arrival)) is { } found)
                return _entries.Contains(found) ? Finish(_entries.IndexOf(found), isCompleted) : EndFinished(found, isCompleted);
        }

        var index = _entries.FindLastIndex(navigation => IsCandidate(navigation, arrival));
        if (index >= 0)
            return Finish(index, isCompleted);

        // 위치 없는 결과도 결과를 기다리는 끝내 실패한 탐색이 있으면 그 탐색의 것으로 본다.
        if (_finished.FindLast(navigation => navigation.IsGivenUp && IsCandidate(navigation, arrival)) is { } givenUp)
            return EndFinished(givenUp, isCompleted);
        return _entries.Count > 0 ? NavigationEnd.Superseded : NavigationEnd.Latest;
    }

    // 그 알림의 짝이 될 수 있는 탐색이다. 알림이 들어오기 전에 셸에 시켰고(시키지 않은 것, 다시 시키기를 기다리는 것, 그 뒤 다시 시킨 것은 아님)
    // 기록에 남은 것이다(거절된 것은 아님). 끝난 탐색은 늦은 결과의 짝이다.
    private bool IsCandidate(Navigation navigation, long arrival) =>
        navigation.Order < arrival && (_entries.Contains(navigation) || _finished.Contains(navigation));

    // 끝내 실패로 끝난 것으로 둔 탐색의 첫 결과면, 완료는 뷰가 닿은 곳이라 남은 탐색이 있을 때만 밀려남이다. 그 밖에는 늦은 결과다.
    private NavigationEnd EndFinished(Navigation navigation, bool isCompleted)
    {
        var isGivenUp = navigation.IsGivenUp;
        navigation.IsGivenUp = false;
        if (isGivenUp)
            _waitsEnded++;
        if (!isGivenUp || !isCompleted)
            return NavigationEnd.Late;
        return _entries.Count > 0 ? NavigationEnd.Superseded : NavigationEnd.Latest;
    }

    private static bool IsSent(Navigation navigation) => navigation.Order != Unsent;

    private bool IsWaitingBefore(Navigation navigation, long arrival) => navigation.WaitingSince < arrival && IsWaiting(navigation);

    // 완료는 뷰가 그곳에 닿아 앞의 탐색도 함께 끝낸다. 실패는 뷰를 옮기지 않아 그 탐색만 끝내고, 앞의 탐색은 결과를 기다린다.
    // 아직 시키지 않은 탐색은 자리와 상관없이 뒤의 것이라 남기고 밀려남으로 본다(뒤 탐색의 호출이 돌아오기 전이라 그 앞에서 기다리는 다시 시키기).
    private NavigationEnd Finish(int index, bool isCompleted)
    {
        var navigation = _entries[index];
        var isSuperseded = index < _entries.Count - 1 || _entries.Take(index).Any(entry => !IsSent(entry));
        var ended = isCompleted ? _entries.Take(index + 1).Where(IsSent).ToList() : [navigation];
        _entries.RemoveAll(ended.Contains);
        AddFinished(ended);
        return isSuperseded ? NavigationEnd.Superseded : NavigationEnd.Latest;
    }

    private void AddFinished(IEnumerable<Navigation> ended)
    {
        _finished.AddRange(ended);
        if (_finished.Count <= FinishedLimit)
            return;
        var removed = _finished.Count - FinishedLimit;
        _waitsEnded += _finished.Take(removed).Count(navigation => navigation.IsGivenUp);
        _finished.RemoveRange(0, removed);
    }
}
