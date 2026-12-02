using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WtExplorer.WindowFrame;

// 틀에 늘 놓인 입력 칸(주소, 검색어) 하나의 입력 상태다.
// 그룹 이름 칸은 고칠 때만 보여 상태를 창이 따로 든다. 칸이 따르는 규칙(IsOwnMenu, ForgetUndo)은 여기 것을 쓴다.
internal sealed class FrameInput
{
    private readonly Window _window;
    private readonly TextBox _box;
    private readonly Action? _began;
    private readonly Action _ended;

    public FrameInput(Window window, TextBox box, Action? began, Action ended)
    {
        _window = window;
        _box = box;
        _began = began;
        _ended = ended;
        box.GotKeyboardFocus += (_, _) =>
        {
            // 칸의 편집 메뉴를 닫았거나 다른 앱에서 돌아와 포커스를 다시 받은 것은 시작이 아니다. 입력하던 글자를 그대로 둔다.
            if (!IsEditing)
            {
                IsEditing = true;
                Edit++;
                _began?.Invoke();
            }
        };
        box.TextChanged += (_, _) => Edit++;
        box.LostKeyboardFocus += (_, e) =>
        {
            // 창이 비활성이 된 것(다른 앱으로 감)은 입력을 끝낸 것이 아니다.
            if (window.IsActive && !IsOwnMenu(box, e))
            {
                End();
            }
        };
    }

    public bool IsEditing { get; private set; }

    // 입력을 시작하거나 글자가 바뀔 때마다 바뀐다. 찾기를 기다리던 제출이 지금 칸의 입력과 같은지 가린다. 끝난 뒤 다시 시작했거나 Enter 없이 고쳤으면 IsEditing만으로는 알 수 없다.
    public int Edit { get; private set; }

    // 칸 자신의 편집 메뉴(붙여넣기 등)가 포커스를 가져간 것인지다. 그것은 입력을 끝낸 것이 아니다.
    public static bool IsOwnMenu(object box, KeyboardFocusChangedEventArgs e) => e.NewFocus is ContextMenu menu && menu.PlacementTarget == box;

    // 칸은 입력할 때마다 다시 쓰인다. 실행 취소 기록을 비우지 않으면 Ctrl+Z가 앞서 칸에 있던 글자(앞선 입력, 다른 탭의 검색어)를 되살린다.
    public static void ForgetUndo(TextBox box)
    {
        box.IsUndoEnabled = false;
        box.IsUndoEnabled = true;
    }

    public void Begin()
    {
        _box.Focus();
        _box.SelectAll();
    }

    // 입력 중이 아니어도 칸을 되돌린다. 포커스를 받지 않고 채워진 글자(UI 자동화의 값 넣기)가 칸에 남지 않는다.
    public void End()
    {
        IsEditing = false;
        _ended();

        // 포커스가 뷰(다른 창)로 가면 칸은 창 안에서 마지막으로 포커스를 가졌던 요소로 남는다.
        // 그대로 두면 칸이 포커스를 가진 모양으로 그려지고, 창이 포커스를 되찾을 때 칸이 다시 입력을 받는다.
        if (FocusManager.GetFocusedElement(_window) == _box)
        {
            FocusManager.SetFocusedElement(_window, null);
        }
    }

    // 입력하다 다른 앱에 다녀온 것이면 입력으로 돌아간다. 입력 중인 칸이 있으면 창은 포커스를 뷰로 옮기지 않는다.
    public bool Resume()
    {
        if (IsEditing)
        {
            _box.Focus();
        }

        return IsEditing;
    }
}
