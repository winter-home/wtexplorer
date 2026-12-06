using System.Diagnostics.CodeAnalysis;

namespace WtExplorer.Core;

// 닿은 탐색과 뒤로·앞으로를 시킨 탐색의 관계다. 기본값을 두지 않아 이력에 닿음을 적는 곳마다 정한다(빠뜨리면 다른 탐색의 완료가 예약을 써 버림).
public enum Traveler
{
    // 뒤로·앞으로를 시킨 탐색이 없거나 끝났다.
    None,

    // 닿은 것이 뒤로·앞으로를 시킨 탐색이다.
    Arrived,

    // 다른 탐색이 먼저 닿았고 뒤로·앞으로를 시킨 탐색은 아직 가는 중이다.
    Going,
}

// 닿음을 이력에 어떻게 적었는지다.
public enum TravelArrival
{
    // 새 이동으로 적었다.
    Appended,

    // 지금 칸이나 가려던 칸에 다시 닿아 그 칸이 지금 위치다.
    Revisited,

    // 지금 칸으로 적지 못했다. 견주는 사이 뒤의 닿음이 먼저 자리를 옮겼거나 새 뒤로·앞으로를 받았거나, 가려던 칸을 잃었다.
    Superseded,
}

// 한 탭이 지나온 위치다. 내장한 탐색기 뷰는 자기 이력을 밖에 알려 주지 않아, 뒤로·앞으로 갈 수 있는지 알려면 따로 적어야 한다.
public sealed class TravelHistory<T>(Func<T, T, bool> isSame)
    where T : class
{
    private readonly List<T> _entries = [];
    private int _at = -1;
    private int? _target;

    // 뒤로·앞으로를 시킨 탐색이 아직 끝나지 않았다. 가려던 칸이 새 이동으로 지워져도(_target이 없음) 그 탐색이 끝날 때까지 다음 이동을 주지 않는다.
    private bool _isTraveling;

    // 지금 자리를 옮긴 차례다(새 이동, 가려던 곳에 닿음). 닿음의 위치 비교가 메시지를 돌리는 사이 뒤의 닿음이 먼저 적혔는지 본다.
    private int _moves;

    // 뒤로·앞으로를 준 차례다. 닿음의 위치 비교 사이 끝난 이동 뒤에 새로 준 이동을 그 닿음이 버리지 않게 한다.
    private int _travels;

    public bool CanGoBack => _at > 0;

    public bool CanGoForward => _at < _entries.Count - 1;

    // 칸의 복사본이다. 칸마다 견주는 쪽은 비교가 메시지를 돌려 그 사이 이력을 고쳐 적을 수 있어(Rewrite) 복사본을 돈다.
    public List<T> Snapshot() => [.. _entries];

    // 마지막으로 닿은 위치다. 닿은 곳이 없으면 기본값이다.
    public T? Current => _at >= 0 ? _entries[_at] : default;

    // 뒤로(-1)·앞으로(+1) 갈 위치를 준다. 다음에 닿은 곳이 그 위치이면 이력의 자리만 옮긴다.
    // 앞선 이동이 끝나지 않았으면 주지 않는다. 겹쳐 받으면 둘 다 지금 자리에서 세어 같은 곳을 가리키고, 어느 쪽이 닿거나 실패했는지 가릴 수 없다.
    public bool TryTarget(int step, [MaybeNullWhen(false)] out T location)
    {
        var to = _at + step;
        if (_isTraveling || to < 0 || to >= _entries.Count)
        {
            location = default;
            return false;
        }

        _isTraveling = true;
        _travels++;
        _target = to;
        location = _entries[to];
        return true;
    }

    // 가려던 이동이 실패했다. 나중에 그 위치에 닿더라도 새 이동으로 본다.
    public void Abandon()
    {
        _target = null;
        _isTraveling = false;
    }

    // 칸을 견주지 않고 곧바로 바꾼다(메시지를 돌리지 않는 바꾸기만 넘긴다). 자리와 가려던 이동은 그대로다.
    public void Update(Func<T, T> change)
    {
        for (var index = 0; index < _entries.Count; index++)
        {
            _entries[index] = change(_entries[index]);
        }
    }

    // 위치를 고쳐 적는다. 지나온 폴더의 이름이 바뀌어도 뒤로·앞으로 그 폴더에 갈 수 있다.
    // 고친 뒤 이웃한 칸이 같은 위치가 되면(검색 결과 칸을 검색한 폴더로 바꾼 경우 등) 합친다. 뒤로·앞으로가 제자리에 머물지 않게 한다.
    // 고칠 값과 합칠 칸은 칸의 복사본에서 정한다(고치기·비교가 메시지를 돌려 그사이 이력이 바뀔 수 있음). 그사이 칸이 바뀌면(닿음, 겹친 고쳐 적기)
    // 바뀐 칸도 고치고 다시 견준다. 남기면 옛 경로 아래 늦은 닿음이 옛 경로로 남고, 새 이름에 닿은 칸이 고친 앞 칸과 이어져 뒤로 가기가 제자리에 머문다.
    // 적용은 칸이 바뀌지 않은 복사본으로 메시지를 돌리지 않고 하며, 그사이 옮긴 자리와 가려던 이동은 그대로 둔다.
    public void Rewrite(Func<T, T> map)
    {
        // 칸은 값(같은 객체)으로 알아본다. 같은 값이 여러 칸에 있으면 고친 값도 같다.
        var mapped = new Dictionary<T, T>(ReferenceEqualityComparer.Instance);
        Dictionary<T, HashSet<T>> joins;
        List<T> before;
        do
        {
            before = Snapshot();
            foreach (var entry in before)
            {
                if (!mapped.ContainsKey(entry))
                {
                    mapped[entry] = map(entry);
                }
            }

            // 복사본에서 이웃한 두 칸(앞 → 뒤)이 고친 뒤 같은 위치이면 합칠 짝이다.
            joins = new(ReferenceEqualityComparer.Instance);
            for (var index = 1; index < before.Count; index++)
            {
                if (isSame(mapped[before[index - 1]], mapped[before[index]]))
                {
                    if (!joins.TryGetValue(before[index - 1], out var next))
                    {
                        joins[before[index - 1]] = next = new(ReferenceEqualityComparer.Instance);
                    }

                    next.Add(before[index]);
                }
            }
        }
        while (!before.SequenceEqual(_entries, ReferenceEqualityComparer.Instance));

        var entries = new List<T>();
        var at = -1;
        int? target = null;
        T? previous = null;
        for (var index = 0; index < _entries.Count; index++)
        {
            var entry = _entries[index];
            if (previous is null || !joins.TryGetValue(previous, out var next) || !next.Contains(entry))
            {
                entries.Add(mapped[entry]);
            }

            previous = entry;

            if (index == _at)
            {
                at = entries.Count - 1;
            }

            if (index == _target)
            {
                target = entries.Count - 1;
            }
        }

        _entries.Clear();
        _entries.AddRange(entries);
        _at = at;
        _target = target;
    }

    // 가려던 이동을 시킨 탐색이 가려던 곳에 닿았을 때만 이력의 자리를 옮긴다. 다른 탐색이 닿은 것은 가려던 곳이어도 보통 이동이다.
    // 그 탐색이 아직 가는 중이면 그 이동을 남긴다. 새 이동이 그 칸을 지우면 가려던 칸은 없어지되 그 탐색이 끝날 때까지 다음 이동은 주지 않는다.
    // 그 밖에는(그 탐색이 끝남) 가려던 곳에 닿지 않았으면 버린다.
    // 위치 비교는 메시지를 돌려 그 사이 이력을 고쳐 적을 수 있어(Rewrite가 칸을 합침) 가려던 칸은 비교 뒤에 다시 읽는다.
    // 그 사이 뒤의 닿음이 먼저 자리를 옮겼으면 이 닿음은 이미 지난 곳이라 자리를 옮기거나 적지 않는다(지금 위치를 앞 곳으로 되돌리지 않음).
    // 그 사이 새로 준 뒤로·앞으로는 이 닿음과 무관해 버리지 않는다.
    public TravelArrival Arrive(T location, Traveler traveler)
    {
        var moves = _moves;
        var travels = _travels;
        if (traveler == Traveler.Arrived && _target is { } to && _entries[to] is var aimed && isSame(aimed, location))
        {
            if (travels != _travels)
            {
                return TravelArrival.Superseded;
            }

            // 가려던 이동이 남았으면 고쳐 적기가 옮긴 그 칸으로 간다. 그 사이 버려졌으면(실패 알림 등) 비교한 칸이 같은 객체로 그 자리에 남았을 때만 간다.
            // 고쳐 적기가 칸을 합친 뒤라면 비교 전의 번호는 다른 칸이나 범위 밖을 가리킨다.
            var arrived = moves != _moves ? null : _target ?? (to < _entries.Count && ReferenceEquals(_entries[to], aimed) ? to : null);
            Abandon();
            if (arrived is not { } at)
            {
                return TravelArrival.Superseded;
            }

            _at = at;
            _moves++;
            return TravelArrival.Revisited;
        }

        if (traveler != Traveler.Going && travels == _travels)
        {
            Abandon();
        }

        var isCurrent = _at >= 0 && isSame(_entries[_at], location);
        if (moves != _moves)
        {
            return TravelArrival.Superseded;
        }

        if (isCurrent)
        {
            return TravelArrival.Revisited;
        }

        // 가려던 곳이 아니면 새 이동이다. 같은 곳에 다시 닿은 것은 적지 않는다.
        Append(location);
        return TravelArrival.Appended;
    }

    // 견주지 않고 새 이동으로 적는다(가려던 이동은 버림). 지금 위치와 다른 곳임을 부르는 쪽이 알고(지워진 곳의 남은 상위), 메시지를 돌리면 안 되는 곳에서 쓴다.
    public void Push(T location)
    {
        Abandon();
        Append(location);
    }

    // 지금 자리에서 앞으로 갈 곳은 없어진다.
    private void Append(T location)
    {
        _moves++;
        _entries.RemoveRange(_at + 1, _entries.Count - _at - 1);
        if (_target > _at)
        {
            _target = null;
        }

        _entries.Add(location);
        _at = _entries.Count - 1;
    }
}
