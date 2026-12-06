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
// 알림은 들어온 차례대로 하나씩 끝까지 처리해야 한다(부르는 쪽이 지킨다). 위치 비교(isSame)는 메시지를 돌려 그 사이 탐색을 시키거나(Send·Accept)
// 거절되거나(Cancel) 다시 시키기의 상태가 바뀔(Wait·Redirect·GiveUp) 수 있어, 알림마다 들어온 차례(Arrive)를 받아 그 뒤에 시킨 탐색은 그 알림의 짝에서 빼고,
// 비교 중에 후보에서 빠진 탐색도 짝에서 뺀다.
public sealed class NavigationLog<T>(Func<T, T, bool> isSame) where T : class
{
    private readonly List<Navigation> _entries = [];

    // 끝난 탐색(늦은 결과·미뤄진 알림의 짝)이다. 셸은 받은 탐색이 끝나기 전에는 다음 탐색을 받지 않아(ERROR_BUSY), 자기 결과로 끝난 기록은 그 뒤 셸이 다른 탐색을 받았으면
    // 지운다(가장 뒤에 받은 것은 남음). 결과 없이 끝난 기록(함께 끝남, 끝내 실패)은 셸이 그 순서를 어긴 경우의 방어라 결과가 올 때까지 두되 최근 것만 둔다.
    // 기록에서 뺀 것은 뺀 차례보다 늦게 들어온 알림을 처리하면 지운다(그 전 알림만 짝). 지우는 것은 알림을 처리할 때다(Prune).
    private readonly List<Navigation> _finished = [];
    private const int UnendedLimit = 16;
    private long _order;

    // 마지막으로 알림이 들어온(또는 호출이 돌아온) 차례다.
    private long _lastArrival;

    // 마지막으로 처리한 알림의 차례다(알림은 들어온 차례대로 처리한다).
    private long _lastHandled;

    // 셸에 아직 시키지 않은 탐색(시킬 준비 중, 셸이 받지 않아 다시 시킬 것)의 차례다. 어느 알림보다도 뒤라 알림의 짝·대신할 자리·위치 없는 결과의 대상에서 빠지고,
    // 그 사이 셸이 시작을 알린 탐색은 그 앞에 적는다. 셸에 시키는 때(Send)에 차례를 받는다.
    private const long Unsent = long.MaxValue;

    public sealed class Navigation
    {
        internal Navigation(T location, bool hasStarted, long order)
        {
            Location = location;
            HasStarted = hasStarted;
            IsRequested = !hasStarted;
            Order = order;
        }

        public T Location { get; }

        // 앱이 시킨 탐색이다. 셸이 시작했거나 바꿔 간 곳으로 대신한 항목은 셸이 알린 위치를 든다.
        internal bool IsRequested { get; }

        internal bool HasStarted { get; set; }

        internal long Order { get; set; }

        // 셸이 받지 않아(바쁨) 다시 시킬 탐색이다. 셸이 받은 다른 탐색이 대신하면 기록에서 빠진다.
        internal bool IsWaiting { get; set; }

        // 처음 기다리기 시작한 차례다(갈 곳을 바꾸면 그때). 그 뒤에 들어온 알림만 다시 시키기를 그만두게 한다.
        internal long WaitingSince { get; set; } = Unsent;

        // 따라가기가 끝내 실패해 결과를 기다리지 않고 끝난 것으로 둔 탐색이다. 결과가 오면 지운다.
        internal bool IsGivenUp { get; set; }

        // 셸이 알린 자기 결과로 끝났다(다른 탐색의 완료로 함께 끝났거나 끝내 실패로 뺀 것은 결과가 올 때까지 아님).
        internal bool HasEnded { get; set; }

        // 끝내 실패로 뺀 뒤 셸이 다른 탐색을 받은 적이 있다. 받은 그 탐색이 뒤에 거절된 호출 안 알림 탐색(HandlesNoticesInCall)이라 받은 것으로 세지 않게 돼도 기다림은 끝난 채다.
        internal bool IsWaitOver { get; set; }

        // 이 차례 뒤에 들어온 알림부터 이 탐색의 짝이 된다. 시킨 탐색은 셸이 받아 호출이 돌아온 차례다(호출 중·거절이면 Unsent).
        // 셸이 그 알림을 시키는 호출 안에서 보낼 수 있는 탐색(noticesInCall)과 셸이 스스로 시작한 탐색은 시킬 때부터 0이다(거절돼도 0).
        // 그 알림을 호출 안에서 처리하는 것은 HandlesNoticesInCall뿐이다(뷰 없이 다시 시키는 따라가기는 처리를 호출 뒤로 미룸).
        // 그 밖의 탐색은 시작 알림·결과가 호출이 돌아온 뒤 온다.
        internal long ReturnedAt { get; set; }

        // 거절되어, 또는 다른 탐색이 대신해(다시 시키기) 기록에서 뺀 차례다. 그 전에 들어온(호출 안에서 와 처리가 미뤄진) 알림만 짝이 된다.
        // 기록에서 뺀 탐색은 다른 탐색을 밀어내지 않는다(HasLater).
        internal long CancelledAt { get; set; } = Unsent;

        // 셸에 시킨 호출이 돌아오지 않았다(받음·거절 전). 그동안은 다른 탐색의 완료나 끝내 실패로 함께 끝내지 않는다(셸이 곧 받을 수 있음).
        // 호출 안에서 알림이 오는 탐색은 호출 안에서 자기 알림의 짝이 되어 ReturnedAt만으로는 가리지 못한다.
        internal bool IsCalling { get; set; }

        // 셸이 그 호출 안에서 알림을 보내는 탐색(HandlesNoticesInCall)의 호출이 돌아온 차례다(호출 중이면 Unsent). 시킨 차례부터 이때까지 들어온 알림은
        // 가장 안쪽(뒤에 시킨) 호출의 것이라, 그보다 앞에 시킨 탐색과 짝짓지 않는다. 그 밖의 탐색은 0이다(호출 구간 없음).
        internal long CalledUntil { get; set; }
    }

    public T? Pending => _entries.Count > 0 ? _entries[^1].Location : null;

    // 끝내 실패로 끝난 것으로 둔 탐색 중 셸이 아직 결과를 알리지 않은 것이 있다. 그동안 셸은 다음 탐색을 받지 않는다.
    // 셸이 그 뒤에 다른 탐색을 받았으면 셸은 다음 탐색을 받을 수 있으니(결과가 다른 탐색으로 판정됐어도) 기다리지 않는다(IsWaitOver).
    public bool AwaitsGivenUp => _finished.Any(navigation => navigation.IsGivenUp && !navigation.IsWaitOver);

    // 시킬 탐색을 가는 곳으로 적는다. 시키기 전에 메시지를 돌리는 일(떠남 알림)이 있으면 그 사이 들어온 알림과 짝짓지 않게 차례는 시킬 때 받는다.
    public Navigation Prepare(T location)
    {
        var navigation = new Navigation(location, hasStarted: false, Unsent);
        _entries.Add(navigation);
        return navigation;
    }

    // 셸에 시키기 바로 전이다. 다시 시키는 탐색도 이때 새 차례를 받는다. 셸이 받으면 Accept, 거절하면 Wait·Cancel·GiveUp으로 끝낸다.
    // 호출 중에는 셸이 메시지를 돌려 앞 탐색의 알림이 들어오는데, 호출 안에서 알림이 오는 탐색(noticesInCall)이 아니면 이 탐색의 것이 아니라 짝짓지 않는다.
    // 자리도 시킨 탐색·기다리는 탐색의 뒤(시킬 준비 중인 탐색의 앞)로 옮긴다. 떠남 알림 중 끼어든 탐색이 먼저 시켜졌으면 기록의 자리와 시킨 차례가 다르다.
    // 그 앞에서 기다리는 다시 시키기는 이 탐색이 받아지면 빠지고(Accept), 거절되면 이 탐색이 빠져(Cancel) 시키지 않은 탐색이 시킨 탐색 앞에 남지 않는다.
    // 시키기 전에 메시지가 돌아 그 사이 기록에서 빠졌거나(갈 곳을 바꾼 다시 시키기 등) 셸이 그리로 갔으면(기다리던 곳) 거짓이라 셸에 시키지 않는다.
    public bool Send(Navigation navigation, bool noticesInCall)
    {
        if (navigation.HasStarted || !_entries.Remove(navigation))
            return false;
        navigation.Order = ++_order;
        navigation.IsWaiting = false;
        navigation.IsCalling = true;
        navigation.ReturnedAt = noticesInCall ? 0 : Unsent;
        navigation.CalledUntil = HandlesNoticesInCall(navigation) ? Unsent : 0;
        _entries.Insert(_entries.FindLastIndex(entry => IsSent(entry) || entry.IsWaiting) + 1, navigation);
        return true;
    }

    // 셸이 받아 호출이 돌아왔다. 시키기 전부터 다시 시키기를 기다리던 탐색은 이 탐색이 대신한다(호출 안에서 이 탐색이 끝났어도).
    // 호출 안에서 새로 기다리게 된 다시 시키기(겹쳐 시킨 따라가기)는 이 탐색보다 뒤라 둔다. returnedAt은 호출이 돌아온 때 받은 차례(Arrive)다.
    // 호출 안에서 겹쳐 시켜 셸이 먼저 받은 탐색은 이 탐색보다 앞으로 둔다(그 결과가 이 탐색을 함께 끝내거나 가장 뒤로 판정되지 않게).
    // 호출 결과(받음·기다림·거절)는 호출이 돌아오면 곧바로 적고, 그 호출 안에서 들어온 알림은 그 뒤에 처리한다(부르는 쪽이 지킴).
    public void Accept(Navigation navigation, long returnedAt)
    {
        if (navigation.ReturnedAt == Unsent)
            navigation.ReturnedAt = returnedAt;
        var called = EndCall(navigation, returnedAt);
        Take(called ?? navigation);
        if (called is not null)
        {
            var index = _entries.IndexOf(called);
            var acceptedInCall = _entries.FindLastIndex(entry => IsSent(entry) && !entry.IsCalling && entry.ReturnedAt > navigation.Order && entry.ReturnedAt < returnedAt);
            if (acceptedInCall > index)
            {
                _entries.RemoveAt(index);
                _entries.Insert(acceptedInCall, called);
            }
        }

        EndWaits(entry => entry.WaitingSince < navigation.Order);
    }

    // 시키는 호출이 거절됐을 때, 그 호출 안에서 셸이 다른 탐색을 시작했거나 받았거나(그 뒤 끝났어도) 겹쳐 시킨 따라가기가 기다리게 됐거나
    // 그 탐색이 기록에서 빠졌다. 그 호출은 밀려난 것이라 가는 곳을 되돌리거나 실패를 알리지 않는다.
    public bool IsOvertaken(Navigation navigation) => !_entries.Contains(navigation) || HasLater(navigation);

    // 그 탐색을 시킨 뒤 셸이 시작했거나 시켜졌거나 기다리게 된 다른 탐색이 있다. 시킬 준비만 된 탐색(떠남 알림 중)과 거절된 탐색은 세지 않는다.
    // 실패로 끝낸 뒤에도 물을 수 있어, 처리가 미뤄졌던 셸의 새 탐색이 그 실패를 밀어냈는지 넘겨 알리기 전에 본다. 기다리던 탐색은 처음 기다리기 시작한 차례로 본다.
    public bool HasLater(Navigation navigation)
    {
        var since = Math.Min(navigation.Order, navigation.WaitingSince);
        return _entries.Concat(_finished).Any(other => other != navigation && other.CancelledAt == Unsent
            && (IsSent(other) && other.Order > since || other.IsWaiting && other.WaitingSince > since));
    }

    // 셸이 앞 탐색 때문에 받지 않았다. 가는 곳으로 남겨 두고 다시 시킨다. 앞에서 기다리던 다시 시키기는 이 탐색이 대신한다.
    // 밀려나지 않았을 때만 부른다(IsOvertaken이면 Cancel). 기다림은 처음 시킨 때부터로 보아, 그 호출 안에서 들어와 처리가 미뤄진 셸의 새 탐색이 그만두게 한다.
    // 다시 시킬 따라가기가 바뀌었으면(처음 기다림, 앞의 다시 시키기를 대신함) 참이다. 그만 시킬 때는 그때부터 잡는다.
    public bool Wait(Navigation navigation)
    {
        var isNewRetry = Retry != navigation;
        if (navigation.WaitingSince == Unsent)
            navigation.WaitingSince = navigation.Order;
        EndCall(navigation, ++_order);
        navigation.Order = Unsent;
        navigation.IsWaiting = true;
        EndWaits(entry => entry != navigation);
        return isNewRetry;
    }

    // 다른 탐색이 대신한 다시 시키기를 그만둔다. 그 전에 들어와 처리가 미뤄진 시작 알림(셸이 그리로 바로 감)은 아직 그 탐색과 짝지을 수 있게,
    // 기다리는 동안 알림이 들어왔으면 끝난 기록에 둔다.
    private void EndWaits(Predicate<Navigation> isEnded)
    {
        var ended = _entries.FindAll(entry => entry.IsWaiting && isEnded(entry));
        _entries.RemoveAll(ended.Contains);
        ended.ForEach(entry => entry.CancelledAt = ++_order);
        AddFinished(ended.Where(entry => _lastArrival > entry.WaitingSince));
    }

    // 다시 시키기를 기다리는 가장 뒤의 탐색이 갈 곳을 바꾼다. 기다리는 중이 아니거나(시키는 중, 끝남) 뒤에 시킬 탐색이 있으면 바꾸지 않는다(null).
    // 위치 비교 중에 바뀐 것을 비교 뒤 확인이 가려내도록 새 항목으로 대신한다. 바꾼 뒤의 알림만 이것을 그만두게 하도록 적은 차례도 새로 받는다.
    public Navigation? Redirect(Navigation navigation, T location)
    {
        if (!IsWaiting(navigation) || !IsLatest(navigation))
            return null;
        // 바꾸기 전 항목은 다른 탐색이 대신한 다시 시키기처럼 그만둬, 바꾸기 전에 들어와 처리가 미뤄진 그곳의 시작 알림(셸이 그리로 바로 감)과 짝짓는다.
        EndWaits(entry => entry == navigation);
        var redirected = new Navigation(location, hasStarted: false, Unsent) { IsWaiting = true, WaitingSince = ++_order };
        _entries.Add(redirected);
        return redirected;
    }

    // 따라가기가 끝내 실패했다(기다리던 다시 시키기, 거절되어 이미 뺀 따라가기). 그보다 앞에 시켜 결과를 기다리던 탐색도 함께 끝난 것으로 두어 가는 곳에서 빼고
    // (그 결과는 EndFinished가 판정한다), 기다리던 다시 시키기도 그만둔다. 호출 중인 탐색은 그 호출의 결과(받음·거절)에 맡긴다.
    public void GiveUp(Navigation navigation)
    {
        var since = Math.Min(navigation.Order, navigation.WaitingSince);
        _entries.Remove(navigation);
        var earlier = _entries.FindAll(entry => IsSent(entry) && !entry.IsCalling && entry.Order < since || entry.IsWaiting);
        _entries.RemoveAll(earlier.Contains);
        var sent = earlier.Where(IsSent).ToList();
        sent.ForEach(entry => entry.IsGivenUp = true);
        AddFinished(sent);
        sent.ForEach(entry => entry.IsWaitOver |= IsTakenAfter(entry));
    }

    // 결과를 기다리거나 시킬 탐색으로 남았다. 끝났거나 거절됐거나 다른 탐색이 대신했으면 아니다.
    public bool Contains(Navigation navigation) => _entries.Contains(navigation);

    // 아직 늦은 결과가 아닌 결과를 받을 수 있는 탐색이다. 기록에 남은 것, 끝내 실패로 빼 첫 결과를 기다리는 것, 그만둔 다시 시키기 중 그 사이(기다린 뒤, 그만두기 전)
    // 들어와 아직 처리하지 않은 시작 알림이 되살릴 수 있는 것이다(함께 끝난 탐색의 결과는 늦은 결과다).
    public List<Navigation> Unended() =>
        [.. _entries, .. _finished.Where(navigation => navigation.IsGivenUp
            || navigation.IsWaiting && Math.Max(_lastHandled, navigation.WaitingSince) < Math.Min(_lastArrival, navigation.CancelledAt - 1))];

    // 결과를 기다리거나 시킬 탐색으로 남았다. 셸이 바꿔 간 곳으로 대신한 항목으로 남은 것도 그렇다.
    public bool Remains(Navigation navigation) => Current(navigation) is not null;

    // 그곳에 닿을 수 있는 탐색이 있다. 가는 중인 탐색과, 끝내 실패로 뺐지만 결과가 아직 오지 않은 탐색이다(그 늦은 완료는 닿은 곳으로 적힘).
    // 함께 끝난 탐색의 늦은 완료와 거절된 탐색은 닿은 곳으로 적히지 않아 세지 않는다. 비교는 메시지를 돌려 그 사이 기록이 바뀔 수 있어 후보를 먼저 정한다.
    public bool MayArrive(Predicate<T> match) =>
        _entries.Concat(_finished.Where(navigation => navigation.IsGivenUp)).Select(navigation => navigation.Location).ToList().Exists(match);

    public bool IsWaiting(Navigation navigation) => navigation.IsWaiting && _entries.Contains(navigation);

    // 남아 있고 셸이 시작을 알리지 않았다(기다림, 시키는 중 포함).
    public bool IsUnstarted(Navigation navigation) => !navigation.HasStarted && _entries.Contains(navigation);

    public bool IsLatest(Navigation navigation) => _entries.Count > 0 && _entries[^1] == navigation;

    // 그 탐색이 가장 뒤의 탐색으로 남았다. 셸이 바꿔 간 곳으로 대신한 항목으로 남은 것도 그렇다.
    public bool Leads(Navigation navigation) => Current(navigation) is { } current && IsLatest(current);

    // 기록의 항목(결과의 짝 등)이 그 탐색을 나타낸다. 셸이 바꿔 간 곳으로 대신한 항목은 시킨 차례를 이어 그 탐색이다.
    public static bool Represents(Navigation entry, Navigation navigation) => entry == navigation || IsSent(navigation) && entry.Order == navigation.Order;

    // 그 탐색을 지금 기록에서 나타내는 항목이다. 셸이 바꿔 간 곳으로 대신한 항목은 시킨 차례를 잇는다(MarkStarted).
    private Navigation? Current(Navigation navigation) =>
        _entries.Contains(navigation) ? navigation : IsSent(navigation) ? _entries.Find(entry => entry.Order == navigation.Order) : null;

    // 셸이 받았거나 스스로 시작한 탐색 중 가장 뒤에 받은 것이고 아직 끝나지 않았다. 셸이 바꿔 간 곳으로 대신한 항목도 그 탐색으로 본다.
    // 가장 뒤에 받은 탐색의 기록은 자기 결과로 끝나도 지우지 않아(Prune) 끝난 기록까지 보면 그 뒤에 받았다 끝난 탐색을 놓치지 않는다.
    public bool IsLatestTaken(Navigation navigation)
    {
        var taken = Current(navigation);
        return taken is not null && IsTaken(taken) && !IsTakenAfter(taken);
    }

    // 다시 시킬 따라가기다(기다림, 다시 시키는 호출 중). 셸이 받았거나 그리로 갔거나 다른 탐색이 대신했거나 끝내 실패했으면 없다.
    public Navigation? Retry => _entries.FindLast(navigation => !navigation.HasStarted && navigation.WaitingSince != Unsent && (navigation.IsWaiting || navigation.IsCalling));

    // 셸이 받지 않았다. 셸이 바꿔 간 탐색은 새 항목으로 대신해 시킨 쪽의 항목은 기록에 없어, 그 호출이 거절돼도 셸이 시작한 탐색은 지우지 않는다.
    // 호출 안에서 이 탐색의 알림이 왔을 수 있으면(호출 안에서 알림이 오는 탐색) 끝난 기록으로 남겨, 호출 뒤로 미뤄진 그 알림을 늦은 것으로 본다(이미 실패로 알림).
    public void Cancel(Navigation navigation)
    {
        navigation.CancelledAt = ++_order;
        EndCall(navigation, navigation.CancelledAt);
        _entries.Remove(navigation);
        if (IsSent(navigation) && HandlesNoticesInCall(navigation) && _lastArrival > navigation.Order && !_finished.Contains(navigation))
            AddFinished([navigation]);
    }

    // 셸이 그 호출 안에서 보내는 알림을 그 탐색의 것으로 본다(뷰가 없을 때 시킨 첫 탐색과 그 호출 안에서 겹쳐 시킨 탐색, 부르는 쪽이 noticesInCall로 정함). 부르는 쪽은 그 알림을 호출 안에서 처리하고,
    // 그 밖의 탐색은 호출 결과를 적은 뒤에 처리한다. 다시 시키기는 뷰가 없어도 아니다. 거절된 그 기록이 미뤄진 알림과 짝지어지면 따라가기의 끝내 실패를 건너뛴다
    // (받아지면 받은 차례가 0이라 미뤄진 자기 알림과 짝지음).
    public bool HandlesNoticesInCall(Navigation navigation) => navigation.ReturnedAt == 0 && navigation.WaitingSince == Unsent;

    // 알림이 들어온 차례다. 처리를 미룬 알림도 들어올 때 받아 둔다.
    public long Arrive() => _lastArrival = ++_order;

    // 시킨 호출이 돌아왔다(받음·기다림·거절). 셸이 바꿔 간 곳으로 대신한 항목(시킨 차례가 같음)도 호출 중에서 풀고, 기록에 남은 쪽을 돌려준다.
    // 호출 안에서 알림이 오는 탐색이면 그 호출 구간을 at(호출이 돌아온 차례)에서 닫는다.
    private Navigation? EndCall(Navigation navigation, long at)
    {
        var current = Current(navigation) ?? _finished.Find(entry => IsSent(navigation) && entry.Order == navigation.Order);
        var called = current == navigation || current is { IsCalling: true } ? current : null;
        foreach (var entry in new[] { navigation, called })
        {
            if (entry is null)
                continue;
            entry.IsCalling = false;
            if (entry.CalledUntil == Unsent)
                entry.CalledUntil = at;
        }

        return called is not null && _entries.Contains(called) ? called : null;
    }

    // 그 알림이 들어온 가장 안쪽의, 호출 안에서 알림이 오는 호출이다. 셸은 첫 탐색 호출 안에서 그 탐색이 끝난 뒤 겹쳐 시킨 탐색을 받아
    // 그 알림도 그 호출 안에서 보낸다(시작 알림 전에 겹쳐 시킨 것은 바빠 거절).
    private Navigation? InnermostCall(long arrival) =>
        _entries.Concat(_finished).Where(navigation => navigation.Order < arrival && arrival < navigation.CalledUntil).MaxBy(navigation => navigation.Order);

    // 시작 알림이다. 끝난 탐색과는 짝짓지 않는다(최근 폴더로 다시 들어감). 짝이 없으면 셸이 스스로 시작한 탐색(뷰 안에서 연 폴더, 시킨 곳을 셸이 바꿔 간 것)이라 새로 적는다.
    // 끝내 실패로 끝난 것으로 둔 탐색은 셸이 받았던 것이라 시작을 알리지 않은 탐색과 함께 셸이 받은 차례로 보고, 짝이 되면 그 자리로 되살린다.
    // 셸은 받은 차례대로 시작하므로 시작을 알리지 않은 가장 앞의 탐색을 셸이 바꿔 간 것으로 보고 그 자리를 대신한다. 남겨 두면 뒤에 같은 곳으로 다시 시킨 탐색의 알림을 가져간다.
    // 그 전에 다시 시키기를 기다리는 같은 곳이 있으면 셸이 그리로 바로 간 것이라 그 탐색이 시작한 것으로 본다.
    // 그런 탐색도 없으면 그 알림 전에 셸이 받은 가장 뒤의 탐색 바로 뒤에 적는다(그 알림 뒤에 시킨 탐색, 호출 안에서 알림이 온 탐색, 시키지 않은 탐색보다 앞).
    // 셸이 받은 새 탐색이라 알림 전부터 기다리던 다시 시키기는 그만둔다(앞 탐색의 자리를 대신한 것은 그대로 둔다).
    // 적은 탐색이 가장 뒤의 것이면(새 가는 곳) 참을 돌려준다.
    public bool Start(T location, long arrival)
    {
        Prune(arrival);
        // 비교 중에 기록에서 빠진 것은 뺀다(끝내 실패로 뺀 것은 결과를 기다리는 동안, 거절된 호출 안 알림 탐색은 그 호출 안에서 온 알림에 후보로 남는다).
        bool IsUnstartedCandidate(Navigation navigation) =>
            !navigation.HasStarted && IsCandidate(navigation, arrival)
            && (_entries.Contains(navigation) || navigation.IsGivenUp || navigation.CancelledAt != Unsent);
        // 겹친 호출은 나중에 시킨 것이 먼저 받아질 수 있어 셸이 받은 차례로 본다.
        var unstarted = _entries.Concat(_finished).Where(IsUnstartedCandidate).OrderBy(TakenAt).ToList();

        // 호출 안에서 알림이 오는 탐색의 호출 안에서 온 시작 알림은 그 탐색의 것이다(셸이 바꿔 간 곳이어도, 거절됐어도). 앞 탐색은 후보가 아니다(IsCandidate).
        // 그 탐색이 이미 시작을 알렸으면 셸이 그 뒤 스스로 시작한 탐색이다.
        if (InnermostCall(arrival) is { } call && unstarted.Contains(call))
        {
            var isSameAsCall = isSame(call.Location, location);
            if (IsUnstartedCandidate(call))
                return MarkStarted(call, isSameAsCall ? call : new Navigation(location, hasStarted: true, call.Order));
        }

        // 앞 후보를 비교하는 사이 후보에서 빠진 것은 비교하지 않고, 비교하는 사이 빠진 것은 짝짓지 않는다.
        if (unstarted.Find(navigation => IsUnstartedCandidate(navigation) && isSame(navigation.Location, location) && IsUnstartedCandidate(navigation)) is { } found)
            return MarkStarted(found, found);

        // 그 알림 뒤에 다른 탐색이 대신한 다시 시키기도 본다.
        bool IsWentCandidate(Navigation navigation) =>
            navigation.IsWaiting && navigation.WaitingSince < arrival && arrival < navigation.CancelledAt
            && (_entries.Contains(navigation) || _finished.Contains(navigation));
        var waiting = _entries.Concat(_finished).Where(IsWentCandidate).ToList();
        if (waiting.Find(navigation => IsWentCandidate(navigation) && isSame(navigation.Location, location) && IsWentCandidate(navigation)) is { } went)
        {
            went.IsWaiting = false;
            went.HasStarted = true;
            went.Order = arrival;
            went.ReturnedAt = 0;
            went.CancelledAt = Unsent;
            _entries.Remove(went);
            _finished.Remove(went);
            InsertStarted(went);
            EndWaitsBefore();
            return false;
        }

        if (unstarted.Find(IsUnstartedCandidate) is { } replaced)
            return MarkStarted(replaced, new Navigation(location, hasStarted: true, replaced.Order));

        var started = new Navigation(location, hasStarted: true, arrival);
        InsertStarted(started);
        EndWaitsBefore();
        return IsLatest(started);

        // 셸이 받은 새 탐색이라 이 알림 전부터 기다리던 다시 시키기는 그만둔다. 다른 탐색이 대신해 끝난 기록에 둔 다시 시키기도 그 뒤 알림과는 짝짓지 않는다.
        void EndWaitsBefore()
        {
            _entries.RemoveAll(navigation => IsWaitingBefore(navigation, arrival));
            _finished.FindAll(navigation => navigation.IsWaiting && navigation.WaitingSince < arrival && arrival < navigation.CancelledAt)
                .ForEach(navigation => navigation.CancelledAt = arrival);
        }

        // 호출 안에서 시작한 탐색은 셸이 그 호출을 받기 전에 시작한 것이라 그 호출의 탐색 앞이다(거절되면 그 탐색이 빠져 그대로 맞음).
        // 호출 안에서 시작을 알린 호출 중인 탐색(호출 안에서 알림이 오는 탐색)은 셸이 이미 그리로 갔으니 그 뒤다.
        void InsertStarted(Navigation navigation)
        {
            _entries.Insert(_entries.FindLastIndex(entry => IsSent(entry) && entry.Order < arrival && entry.ReturnedAt < arrival && (entry.HasStarted || !entry.IsCalling)) + 1, navigation);
            Take(navigation);
        }
    }

    // 시작을 알리지 않은 탐색이 시작했다(셸이 바꿔 갔으면 started가 그 자리와 받은 차례·호출 중 표시를 잇는다). 끝내 실패로 끝난 것으로 둔 탐색이면 셸이 받은 차례의 자리로 되살린다.
    // 되살리면 결과 기다림은 그 탐색의 결과로 이어져 기다림이 끝났다고 알리지 않는다(실패하면 가장 뒤 탐색의 실패로 처리됨).
    // 시킨 탐색이 그대로 시작했으면 가는 곳은 이미 알렸다.
    // 거절된 호출 안 알림 탐색의 호출 안에서 온(처리가 미뤄진) 시작 알림은 그 탐색이 받아 기록에 되돌리지 않는다(셸이 바꿔 간 곳이면 그 위치로 남겨 그 결과의 짝이 됨).
    private bool MarkStarted(Navigation unstarted, Navigation started)
    {
        started.CalledUntil = unstarted.CalledUntil;
        started.IsWaitOver = unstarted.IsWaitOver;
        if (unstarted.CancelledAt != Unsent)
        {
            started.HasStarted = true;
            started.CancelledAt = unstarted.CancelledAt;
            _finished[_finished.IndexOf(unstarted)] = started;
            EndGivenUpWaits(started);
            return false;
        }

        started.HasStarted = true;
        started.ReturnedAt = unstarted.ReturnedAt;
        var index = _entries.IndexOf(unstarted);
        if (index >= 0)
        {
            started.IsCalling = unstarted.IsCalling;
            _entries[index] = started;
            Take(started);
            return started != unstarted && IsLatest(started);
        }

        _finished.Remove(unstarted);
        unstarted.IsGivenUp = false;
        var at = _entries.FindIndex(navigation => TakenAt(navigation) > TakenAt(started));
        _entries.Insert(at < 0 ? _entries.Count : at, started);
        Take(started);
        return IsLatest(started);
    }

    // 결과(완료·실패)다. 같은 곳의 후보는 시작을 알린 가장 뒤의 탐색, 결과를 기다리는 끝내 실패한 탐색, 최근 끝난 탐색, 시작을 알리지 않은 가장 뒤의 탐색 차례로 본다.
    // 결과는 시작 알림보다 늦어, 시작을 알리지 않은 탐색보다 끝난 탐색의 늦은 결과를 먼저 본다.
    // 위치를 모르거나 같은 곳이 없으면 셸이 위치를 바꿔 알린 것으로 보고 그 전에 있던 가장 뒤의 탐색의 결과로 본다.
    // 그런 탐색이 없으면 시작을 알리지 않은 셸의 탐색이라, 그 뒤에 시킨 탐색이 남았을 때만 밀려난 것이다.
    public NavigationEnd End(T? location, long arrival, bool isCompleted) => End(location, arrival, isCompleted, out _, out _);

    // ended는 그 결과의 짝으로 본 탐색이다(셸이 바꿔 간 곳으로 대신한 항목이면 그 항목, 짝이 없으면 null). 시킨 탐색인지는 Represents로 가린다.
    // isRequested는 앱이 시킨 그곳에 닿았는지다(짝을 위치 비교로 찾았고 셸이 시작하거나 바꿔 간 탐색이 아님).
    public NavigationEnd End(T? location, long arrival, bool isCompleted, out Navigation? ended, out bool isRequested)
    {
        ended = null;
        isRequested = false;
        Prune(arrival);
        if (location is not null)
        {
            // 시작을 알린 탐색은 기록의 자리로 뒤부터 본다. 시작이 그 호출 안에서 온 거절된 호출 안 알림 탐색은 그 호출 안에서 온 결과의 짝이라 먼저(뒤에 시킨 것부터) 본다.
            var candidates = _finished.Where(navigation => navigation.HasStarted && navigation.CancelledAt != Unsent && IsCandidate(navigation, arrival))
                .OrderByDescending(navigation => navigation.Order)
                .Concat(Enumerable.Reverse(_entries.FindAll(navigation => navigation.HasStarted && IsCandidate(navigation, arrival))))
                .Concat(Enumerable.Reverse(_finished.FindAll(navigation => navigation.IsGivenUp && IsCandidate(navigation, arrival))))
                .Concat(Enumerable.Reverse(_finished.FindAll(navigation => !navigation.IsGivenUp && IsCandidate(navigation, arrival))))
                .Concat(Enumerable.Reverse(_entries.FindAll(navigation => !navigation.HasStarted && IsCandidate(navigation, arrival))))
                .ToList();
            // 앞 후보를 비교하는 사이 후보에서 빠진 것은 비교하지 않고, 비교하는 사이 빠진 것은 짝짓지 않는다.
            if (candidates.Find(navigation => IsCandidate(navigation, arrival) && isSame(navigation.Location, location) && IsCandidate(navigation, arrival)) is { } found)
            {
                ended = found;
                isRequested = found.IsRequested;
                return _entries.Contains(found) ? Finish(_entries.IndexOf(found), isCompleted) : EndFinished(found, isCompleted);
            }
        }

        var index = _entries.FindLastIndex(navigation => IsCandidate(navigation, arrival));
        // 거절된 탐색이 그보다 뒤에 시킨 것이면 호출 안에서 온 그 탐색의 결과다.
        if (_finished.Where(navigation => navigation.CancelledAt != Unsent && IsCandidate(navigation, arrival)).MaxBy(navigation => navigation.Order) is { } cancelled
            && (index < 0 || cancelled.Order > _entries[index].Order))
        {
            ended = cancelled;
            return EndFinished(cancelled, isCompleted);
        }

        if (index >= 0)
        {
            ended = _entries[index];
            return Finish(index, isCompleted);
        }

        // 위치 없는 결과도 결과를 기다리는 끝내 실패한 탐색이 있으면 그 탐색의 것으로 본다.
        ended = _finished.FindLast(navigation => navigation.IsGivenUp && IsCandidate(navigation, arrival));
        if (ended is not null)
            return EndFinished(ended, isCompleted);
        return _entries.Count > 0 ? NavigationEnd.Superseded : NavigationEnd.Latest;
    }

    // 그 알림의 짝이 될 수 있는 탐색이다. 알림이 들어오기 전에 셸에 시켰고(시키지 않은 것, 다시 시키기를 기다리는 것, 그 뒤 다시 시킨 것은 아님)
    // 시키는 호출 안에서 온 알림이 아니며(호출 안에서 알림이 오는 탐색은 예외) 기록에 남은 것이다(거절된 것은 그 전에 들어온 알림만). 끝난 탐색은 늦은 결과의 짝이다.
    // 호출 안에서 알림이 오는 호출의 구간에 들어온 알림은 그 호출보다 앞에 시킨 탐색의 것이 아니다.
    private bool IsCandidate(Navigation navigation, long arrival) =>
        navigation.Order < arrival && navigation.ReturnedAt < arrival && arrival < navigation.CancelledAt
        && (_entries.Contains(navigation) || _finished.Contains(navigation))
        && !(InnermostCall(arrival) is { } call && call.Order > navigation.Order);

    // 끝내 실패로 끝난 것으로 둔 탐색의 첫 결과면, 완료는 뷰가 닿은 곳이라 남은 탐색이 있을 때만 밀려남이다. 그 밖에는 늦은 결과다.
    private NavigationEnd EndFinished(Navigation navigation, bool isCompleted)
    {
        var isGivenUp = navigation.IsGivenUp;
        navigation.IsGivenUp = false;
        navigation.HasEnded = true;
        if (!isGivenUp || !isCompleted)
            return NavigationEnd.Late;
        return _entries.Count > 0 ? NavigationEnd.Superseded : NavigationEnd.Latest;
    }

    private static bool IsSent(Navigation navigation) => navigation.Order != Unsent;

    // 셸이 그 탐색을 받은 차례다(셸이 받아 호출이 돌아온 차례, 셸이 시작했거나 호출 안에서 알림을 보낸 탐색은 시작·시킨 차례). 기록의 자리는 이 차례를 따른다.
    private static long TakenAt(Navigation navigation) => Math.Max(navigation.Order, navigation.ReturnedAt);

    // 셸이 받았거나 스스로 시작했고 기록에서 빼지 않았다. 호출 안에서 알림이 오는 탐색은 받은 차례가 시킬 때부터 0이라, 호출 중이면 시작을 알렸을 때만이다.
    private static bool IsTaken(Navigation navigation) =>
        navigation.CancelledAt == Unsent && IsSent(navigation) && navigation.ReturnedAt != Unsent && (!navigation.IsCalling || navigation.HasStarted);

    // 셸이 그 탐색을 받았다(그 뒤 거절돼 받은 것으로 세지 않게 돼도). 그 앞에 끝내 실패로 뺀 탐색의 기다림은 끝난 채다.
    private void EndGivenUpWaits(Navigation taken) =>
        _finished.FindAll(finished => finished.IsGivenUp && TakenAt(finished) < TakenAt(taken)).ForEach(finished => finished.IsWaitOver = true);

    // 받은 것이 된 곳(호출이 받아짐, 시작 알림)에서 부른다. 결과 기다림은 이 표시 하나로 끝난다.
    private void Take(Navigation navigation)
    {
        if (IsTaken(navigation))
            EndGivenUpWaits(navigation);
    }

    // settled면 호출이 돌아오지 않은 탐색(시작을 알린 호출 안 알림 탐색)은 세지 않는다. 그 호출이 거절되면 받은 것이 아니게 된다.
    private bool IsTakenAfter(Navigation navigation, bool settled = false) =>
        _entries.Concat(_finished).Any(other => other != navigation && IsTaken(other) && !(settled && other.IsCalling) && TakenAt(other) > TakenAt(navigation));

    // 이 알림보다 먼저 들어온 알림은 모두 처리했다(들어온 차례대로 처리). 호출 구간이 이 알림 뒤까지인 기록은 그 구간의 알림 짝이라 둔다.
    // 지운 기록은 밀려남(HasLater)의 근거에서도 빠진다. 셸이 순서를 지키면(받은 탐색이 끝나야 다음을 받음) 지운 기록보다 뒤에 시킨 탐색이 남아 판정이 같고,
    // 다르게 되는 것은 겹친 두 호출이 둘 다 받아진 경우뿐이라 방어 범위 밖으로 둔다.
    private void Prune(long arrival)
    {
        _lastHandled = Math.Max(_lastHandled, arrival);
        var dead = _finished.FindAll(navigation => navigation.CancelledAt < arrival
            || navigation.CancelledAt == Unsent && navigation.HasEnded && navigation.CalledUntil < arrival && IsTakenAfter(navigation, settled: true));
        _finished.RemoveAll(dead.Contains);
    }

    private bool IsWaitingBefore(Navigation navigation, long arrival) => navigation.WaitingSince < arrival && IsWaiting(navigation);

    // 완료는 뷰가 그곳에 닿아 앞의 탐색도 함께 끝낸다. 실패는 뷰를 옮기지 않아 그 탐색만 끝내고, 앞의 탐색은 결과를 기다린다.
    // 아직 시키지 않은 탐색은 남긴다(그 앞의 것은 시키는 호출이 받아지면 빠지는 다시 시키기). 호출 중인 탐색도 셸이 곧 받을 수 있어 남긴다. 가장 뒤인지는 자리로만 본다.
    private NavigationEnd Finish(int index, bool isCompleted)
    {
        var navigation = _entries[index];
        navigation.HasEnded = true;
        var isSuperseded = index < _entries.Count - 1;
        var ended = isCompleted ? _entries.Take(index + 1).Where(entry => entry == navigation || IsSent(entry) && !entry.IsCalling).ToList() : [navigation];
        _entries.RemoveAll(ended.Contains);
        AddFinished(ended);
        return isSuperseded ? NavigationEnd.Superseded : NavigationEnd.Latest;
    }

    private void AddFinished(IEnumerable<Navigation> ended)
    {
        _finished.AddRange(ended);
        var unended = _finished.FindAll(navigation => !navigation.HasEnded && navigation.CancelledAt == Unsent);
        var removed = unended.Take(unended.Count - UnendedLimit).ToList();
        _finished.RemoveAll(removed.Contains);
    }
}
