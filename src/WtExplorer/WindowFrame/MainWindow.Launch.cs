using System.Windows;
using System.Windows.Interop;
using WtExplorer.Interop;

namespace WtExplorer.WindowFrame;

public partial class MainWindow
{
    // 다른 실행이 넘긴 경로다. 창을 먼저 앞으로 가져온다. 찾지 못한 경로만 넘어왔어도 창은 나와야 한다.
    public void Receive(IReadOnlyList<string> paths)
    {
        // 최소화 전에 최대화돼 있었으면 최대화로 되돌린다. WindowState를 Normal로 두면 보통 크기가 된다.
        if (WindowState == WindowState.Minimized)
        {
            Native.ShowWindow(new WindowInteropHelper(this).Handle, Native.SW_RESTORE);
        }

        Activate();
        OpenPaths(paths);
    }

    // 경로들을 지금 그룹의 새 탭으로 열고 마지막 것을 보인다. 파일은 그것이 든 폴더를 연다.
    // 찾지 못했거나 탭 경로가 없는 것은 알리지 않고 넘긴다.
    // 찾기가 끝나기 전에 창이 닫혀 앱이 끝나면 그 경로들은 열리지 않는다. 넘긴 실행은 받았다는 답을 듣고 이미 끝났다.
    public async void OpenPaths(IReadOnlyList<string> paths)
    {
        var group = _workspace.ActiveGroup;
        var folders = new List<(string Name, string? Path)>();
        foreach (var path in paths)
        {
            if (await ShellPath.FindNewTabAsync(path) is { } found)
            {
                folders.Add((found.Folder.Name, ShellPath.TabPathOf(found.Folder)));
            }
        }

        // 찾는 사이 그 그룹이 지워졌으면 지금 그룹에 더한다. 넘긴 실행은 이미 끝나 다시 보내지 않는다.
        AddFolderTabs(folders, _workspace.Groups.Contains(group) ? group : _workspace.ActiveGroup);
    }
}
