using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using WtExplorer.Core;
using WtExplorer.Interop;

namespace WtExplorer.WindowFrame;

// 줄의 항목이 바인딩하는 표시용 객체다. 모델은 변경 알림을 내지 않는다. 항목을 모델에 바로 바인딩하면 값이 바뀌어도 화면이 그대로이고,
// WPF가 값 변경 감시를 걸어 닫힌 탭·그룹을 붙잡는다. 그래서 창이 모델 변경 알림마다 여기에 값을 옮겨 적는다.
// 달라진 속성만 알리므로 항목을 다시 만들지 않고 고칠 수 있고, 포인터 강조 같은 항목의 화면 상태가 유지된다.
internal abstract class StripEntry : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Set<T>(ref T field, T value, [CallerMemberName] string? property = null)
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
        }
    }
}

internal sealed class GroupEntry(TabGroup group) : StripEntry
{
    public TabGroup Group { get; } = group;

    public string Name { get; private set => Set(ref field, value); } = "";

    public GroupColor Color { get; private set => Set(ref field, value); }

    public bool IsPinned { get; private set => Set(ref field, value); }

    public bool IsRenaming { get; set => Set(ref field, value); }

    // 고치는 중인 이름이다. 편집을 끝낼 때만 모델에 적용한다.
    public string EditName { get; set => Set(ref field, value); } = "";

    public bool IsDropTarget { get; set => Set(ref field, value); }

    public void Update()
    {
        Name = Group.Name;
        Color = Group.Color;
        IsPinned = Group.IsPinned;
    }
}

internal sealed class TabEntry(FolderTab tab) : StripEntry
{
    public FolderTab Tab { get; } = tab;

    public string Title { get; private set => Set(ref field, value); } = "";

    public bool IsPinned { get; private set => Set(ref field, value); }

    public bool CanClose { get; private set => Set(ref field, value); }

    public ImageSource? Icon { get; private set => Set(ref field, value); }

    public void Update(bool canClose, ImageSource? icon)
    {
        Title = Tab.Title;
        IsPinned = Tab.IsPinned;
        CanClose = canClose;
        Icon = icon ?? ShellIcons.Folder;
    }
}
