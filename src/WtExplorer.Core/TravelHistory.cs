using System.Diagnostics.CodeAnalysis;

namespace WtExplorer.Core;

// 기본값을 두지 않아 이력에 닿음을 적는 곳마다 정한다. 빠뜨리면 다른 탐색의 완료가 예약을 써 버린다.
public enum Traveler
{
    // 뒤로·앞으로를 시킨 탐색이 끝났을 때도 이것이다.
    None,

    Arrived,

    // 다른 탐색이 먼저 닿았고 뒤로·앞으로를 시킨 탐색은 아직 가는 중이다.
    Going,
}

public enum TravelArrival
{
    Appended,

    Revisited,

    // 이 닿음은 지금 위치가 아니라 적지 않았다.
    Superseded,
}

// 내장한 탐색기 뷰는 자기 이력을 밖에 알려 주지 않아, 뒤로·앞으로 갈 수 있는지 알려면 따로 적어야 한다.
public sealed class TravelHistory<T>(Func<T, T, bool> isSame)
    where T : class
{
    private readonly List<T> _entries = [];
    private int _at = -1;
    private int? _target;

    // 가려던 칸이 새 이동으로 지워져도(_target이 없음) 그 탐색이 끝날 때까지 다음 이동을 주지 않는다.
    private bool _isTraveling;

    // 닿음의 위치 비교가 메시지를 돌리는 사이 뒤의 닿음이 먼저 자리를 옮겼는지 가린다.
    private int _moves;

    // 닿음의 위치 비교 사이 끝난 이동 뒤에 새로 준 이동을 그 닿음이 버리지 않게 한다.
    private int _travels;

    public bool CanGoBack => _at > 0;

    public bool CanGoForward => _at < _entries.Count - 1;

    // 칸마다 견주는 쪽은 비교가 메시지를 돌려 그 사이 이력을 고쳐 적을 수 있어(Rewrite) 복사본을 돈다.
    public List<T> Snapshot() => [.. _entries];

    public T? Current => _at >= 0 ? _entries[_at] : default;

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

    public void Abandon()
    {
        _target = null;
        _isTraveling = false;
    }

    // 복사본 없이 칸을 바로 돌아, 메시지를 돌리지 않는 바꾸기만 넘긴다.
    public void Update(Func<T, T> change)
    {
        for (var index = 0; index < _entries.Count; index++)
        {
            _entries[index] = change(_entries[index]);
        }
    }

    // 고친 뒤 이웃한 칸이 같은 위치가 되면(검색 결과 칸을 검색한 폴더로 바꾼 경우 등) 합쳐 뒤로·앞으로가 제자리에 머물지 않게 한다.
    // 고치기·비교가 메시지를 돌려 그사이 칸이 바뀌면(닿음, 겹친 고쳐 적기) 바뀐 칸도 고치고 다시 견준다.
    // 남기면 옛 경로 아래 늦은 닿음이 옛 경로로 남고, 새 이름에 닿은 칸이 고친 앞 칸과 이어져 뒤로 가기가 제자리에 머문다.
    public void Rewrite(Func<T, T> map)
    {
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

    // 다른 탐색이 닿은 것은 가려던 곳이어도 보통 이동이다.
    // 위치 비교는 메시지를 돌려 그 사이 이력을 고쳐 적을 수 있어(Rewrite가 칸을 합침) 가려던 칸은 비교 뒤에 다시 읽는다.
    // 그 사이 뒤의 닿음이 먼저 자리를 옮겼으면 이 닿음은 이미 지난 곳이라, 지금 위치를 앞 곳으로 되돌리지 않게 적지 않는다.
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

            // 그 사이 이동이 버려졌으면(실패 알림 등) 비교한 칸이 같은 객체로 그 자리에 남았을 때만 간다. 고쳐 적기가 칸을 합쳤으면 비교 전 번호는 다른 칸이나 범위 밖을 가리킨다.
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

        Append(location);
        return TravelArrival.Appended;
    }

    // 지금 위치와 다른 곳임을 부르는 쪽이 알고(지워진 곳의 남은 상위) 메시지를 돌리면 안 되는 곳에서 견주지 않고 적는다.
    public void Push(T location)
    {
        Abandon();
        Append(location);
    }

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
