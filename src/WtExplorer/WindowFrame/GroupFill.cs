using System.Windows;
using System.Windows.Shapes;
using WtExplorer.Core;

namespace WtExplorer.WindowFrame;

internal static class GroupFill
{
    // 기본값이 색 하나와 같으면 그 색을 지정했을 때 변경 알림이 오지 않는다.
    public static readonly DependencyProperty ColorProperty = DependencyProperty.RegisterAttached(
        "Color", typeof(GroupColor?), typeof(GroupFill), new PropertyMetadata(null, OnColorChanged));

    public static GroupColor? GetColor(Shape shape) => (GroupColor?)shape.GetValue(ColorProperty);

    public static void SetColor(Shape shape, GroupColor? value) => shape.SetValue(ColorProperty, value);

    public static string NameOf(GroupColor color) => color switch
    {
        GroupColor.Gray => "회색",
        GroupColor.Red => "빨강",
        GroupColor.Orange => "주황",
        GroupColor.Yellow => "노랑",
        GroupColor.Lime => "연두",
        GroupColor.Green => "초록",
        GroupColor.Teal => "청록",
        GroupColor.Blue => "파랑",
        GroupColor.Indigo => "남색",
        GroupColor.Purple => "보라",
        GroupColor.Pink => "분홍",
        GroupColor.Brown => "갈색",
        _ => color.ToString(),
    };

    private static void OnColorChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is Shape shape && e.NewValue is GroupColor color)
        {
            // 리소스 참조로 건다. 브러시를 값으로 읽어 두면 라이트·다크 전환 뒤에도 이전 모드의 색이 남는다.
            shape.SetResourceReference(Shape.FillProperty, $"Group.{color}");
        }
    }
}
