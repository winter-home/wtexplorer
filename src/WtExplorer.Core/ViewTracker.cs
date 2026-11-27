namespace WtExplorer.Core;

// 탭의 보기와 정렬을 뷰에 넣은 뒤, 뷰에서 읽은 값으로 사용자가 바꾼 것을 가려낸다.
// 넣은 직후에 뷰가 가진 것과 달라진 것만 사용자가 바꾼 것으로 본다. 뷰가 탭의 값을 받지 않고 제 보기나 정렬을 쓰더라도 그것으로 탭의 값을 덮지 않는다.
public sealed class ViewTracker(ViewKind view, SortOrder? sort)
{
    private ViewKind? _shownView;
    private SortOrder? _shownSort;

    public ViewKind View { get; private set; } = view;

    // null이면 폴더의 기본 정렬이다.
    public SortOrder? Sort { get; private set; } = sort;

    // 탭의 값을 넣었거나 보던 뷰에 다시 이은 직후에 뷰에서 읽은 것이다. 읽지 못한 것은 null이다.
    public void Start(ViewKind? shownView, SortOrder? shownSort)
    {
        _shownView = shownView;
        _shownSort = shownSort;
    }

    // 뷰가 바뀌었다고 알린 뒤에 뷰에서 읽은 것이다. 탭의 값이 바뀌었으면 true다.
    // 시작할 때 읽지 못한 것은 처음 읽힌 값을 기억하기만 한다. 그것은 뷰가 처음부터 갖고 있던 값이다.
    public bool Observe(ViewKind? shownView, SortOrder? shownSort)
    {
        var isChanged = false;
        if (shownView is { } kind)
        {
            if (_shownView is { } before && kind != before && kind != View)
            {
                View = kind;
                isChanged = true;
            }

            _shownView = kind;
        }

        if (shownSort is not null)
        {
            if (_shownSort is not null && shownSort != _shownSort && shownSort != Sort)
            {
                Sort = shownSort;
                isChanged = true;
            }

            _shownSort = shownSort;
        }

        return isChanged;
    }
}
