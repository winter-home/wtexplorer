using System.Diagnostics.CodeAnalysis;

namespace WtExplorer.Core;

// 한 탭이 지나온 위치다. 내장한 탐색기 뷰는 자기 이력을 밖에 알려 주지 않아, 뒤로·앞으로 갈 수 있는지 알려면 따로 적어야 한다.
public sealed class TravelHistory<T>(Func<T, T, bool> isSame)
{
    private readonly List<T> _entries = [];
    private int _at = -1;
    private int? _target;

    public bool CanGoBack => _at > 0;

    public bool CanGoForward => _at < _entries.Count - 1;

    public bool Exists(Predicate<T> match) => _entries.Exists(match);

    // 마지막으로 닿은 위치다. 닿은 곳이 없으면 기본값이다.
    public T? Current => _at >= 0 ? _entries[_at] : default;

    // 뒤로(-1)·앞으로(+1) 갈 위치를 준다. 다음에 닿은 곳이 그 위치이면 이력의 자리만 옮긴다.
    // 앞선 이동이 끝나지 않았으면 주지 않는다. 겹쳐 받으면 둘 다 지금 자리에서 세어 같은 곳을 가리키고, 어느 쪽이 닿거나 실패했는지 가릴 수 없다.
    public bool TryTarget(int step, [MaybeNullWhen(false)] out T location)
    {
        var to = _at + step;
        if (_target is not null || to < 0 || to >= _entries.Count)
        {
            location = default;
            return false;
        }

        _target = to;
        location = _entries[to];
        return true;
    }

    // 가려던 이동이 실패했다. 나중에 그 위치에 닿더라도 새 이동으로 본다.
    public void Abandon() => _target = null;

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
    // keepsTarget은 가려던 이동을 시킨 탐색이 아직 가는 중이라는 것이다(다른 탐색이 먼저 닿음). 그곳에 닿은 것이 아니면 그 이동을 남긴다(새 이동이 그 칸을 지우면 버림).
    // 위치 비교는 메시지를 돌려 그 사이 이력을 고쳐 적을 수 있어(Rewrite가 칸을 합침) 가려던 칸은 비교 뒤에 다시 읽는다.
    public bool Arrive(T location, bool keepsTarget = false)
    {
        if (_target is { } to && isSame(_entries[to], location))
        {
            _at = _target ?? to;
            _target = null;
            return false;
        }

        if (!keepsTarget)
        {
            _target = null;
        }

        if (_at >= 0 && isSame(_entries[_at], location))
        {
            return false;
        }

        // 가려던 곳이 아니면 새 이동이다. 지금 자리에서 앞으로 갈 곳은 없어진다. 같은 곳에 다시 닿은 것은 적지 않는다.
        _entries.RemoveRange(_at + 1, _entries.Count - _at - 1);
        if (_target > _at)
        {
            _target = null;
        }

        _entries.Add(location);
        _at = _entries.Count - 1;
        return true;
    }
}
