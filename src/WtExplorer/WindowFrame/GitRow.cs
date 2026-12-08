using WtExplorer.Core;

namespace WtExplorer.WindowFrame;

// 읽을 때마다 새로 만들고 값이 바뀌지 않아 변경 알림 없이 한 번만 바인딩한다.
internal sealed class GitRow(GitEntry entry)
{
    public GitEntry Entry { get; } = entry;

    // 묶음은 처음 나온 항목의 순서로 놓인다. 합친 목록은 미추적 항목을 끝에 둔다.
    public string Group => Entry.Change == GitChange.Untracked ? "미추적 파일" : "변경된 파일";

    public string PathText => Entry.OriginalPath is { } original ? $"{Entry.Path} ← {original}" : Entry.Path;

    public string Extension => Entry.Extension;

    public string ChangeText => Entry.Change switch
    {
        GitChange.Modified => "수정",
        GitChange.Added => "추가",
        GitChange.Deleted => "지움",
        GitChange.Renamed => "이름 바뀜",
        GitChange.Copied => "복사",
        GitChange.Conflicted => "충돌",
        _ => "미추적",
    };

    public string Added => Entry.Added?.ToString("N0") ?? "";

    public string Removed => Entry.Removed?.ToString("N0") ?? "";
}
