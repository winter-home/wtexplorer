using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace WtExplorer.WindowFrame;

// 이름을 고치는 칸은 항목 템플릿 안에 있어 창 코드가 직접 닿지 않는다. 칸이 스스로 편집 시작을 알아채고 입력을 받을 준비를 한다.
internal static class RenameBox
{
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.RegisterAttached(
        "IsActive", typeof(bool), typeof(RenameBox), new PropertyMetadata(false, OnIsActiveChanged));

    public static bool GetIsActive(TextBox box) => (bool)box.GetValue(IsActiveProperty);

    public static void SetIsActive(TextBox box, bool value) => box.SetValue(IsActiveProperty, value);

    private static void OnIsActiveChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is not TextBox box)
        {
            return;
        }

        if (!(bool)e.NewValue)
        {
            return;
        }

        // 칸은 이 값과 함께 보이게 되는데, 보이기 전에는 포커스를 받지 못한다. 배치가 끝난 뒤에 준다.
        box.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (!GetIsActive(box))
            {
                return;
            }

            // 칸은 편집할 때마다 다시 쓰인다. 실행 취소 기록을 비우지 않으면 앞서 취소한 입력이 되살아난다.
            box.IsUndoEnabled = false;
            box.IsUndoEnabled = true;
            box.SelectAll();
            box.Focus();
        });
    }
}
