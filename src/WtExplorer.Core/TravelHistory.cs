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

// 한 탭이 지나온 위치다. 내장한 탐색기 뷰는 자기 이력을 밖에 알려 주지 않아, 뒤로·앞으로 갈 수 있는지 알려면 따로 적어야 한다.
public sealed class TravelHistory<T>(Func<T, T, bool> isSame)
{
    private readonly List<T> _entries = [];
    private int _at = -1;
    private int? _target;

    // 뒤로·앞으로를 시킨 탐색이 아직 끝나지 않았다. 가려던 칸이 새 이동으로 지워져도(_target이 없음) 그 탐색이 끝날 때까지 다음 이동을 주지 않는다.
    private bool _isTraveling;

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

    // 위치를 고쳐 적는다. 지나온 폴더의 이름이 바뀌어도 뒤로·앞으로 그 폴더에 갈 수 있다.
    // 고친 뒤 이웃한 칸이 같은 위치가 되면(검색 결과 칸을 검색한 폴더로 바꾼 경우 등) 합친다. 뒤로·앞으로가 제자리에 머물지 않게 한다.
    public void Rewrite(Func<T, T> map)
    {
        var entries = new List<T>();
        var at = -1;
        int? target = null;
        for (var index = 0; index < _entries.Count; index++)
        {
            var entry = map(_entries[index]);
            if (entries.Count == 0 || !isSame(entries[^1], entry))
            {
                entries.Add(entry);
            }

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

    // 새 이동으로 적었으면 참이다(뒤로·앞으로나 같은 곳에 다시 닿은 것은 아님).
    // 가려던 이동을 시킨 탐색이 가려던 곳에 닿았을 때만 이력의 자리를 옮긴다. 다른 탐색이 닿은 것은 가려던 곳이어도 보통 이동이다.
    // 그 탐색이 아직 가는 중이면 그 이동을 남긴다. 새 이동이 그 칸을 지우면 가려던 칸은 없어지되 그 탐색이 끝날 때까지 다음 이동은 주지 않는다.
    // 그 밖에는(그 탐색이 끝남) 가려던 곳에 닿지 않았으면 버린다.
    // 위치 비교는 메시지를 돌려 그 사이 이력을 고쳐 적을 수 있어(Rewrite가 칸을 합침) 가려던 칸은 비교 뒤에 다시 읽는다.
    public bool Arrive(T location, Traveler traveler)
    {
        if (traveler == Traveler.Arrived && _target is { } to && isSame(_entries[to], location))
        {
            _at = _target ?? to;
            Abandon();
            return false;
        }

        if (traveler != Traveler.Going)
        {
            Abandon();
        }

        if (_at >= 0 && isSame(_entries[_at], location))
        {
            return false;
        }

        // 가려던 곳이 아니면 새 이동이다. 같은 곳에 다시 닿은 것은 적지 않는다.
        Append(location);
        return true;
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
        _entries.RemoveRange(_at + 1, _entries.Count - _at - 1);
        if (_target > _at)
        {
            _target = null;
        }

        _entries.Add(location);
        _at = _entries.Count - 1;
    }
}
