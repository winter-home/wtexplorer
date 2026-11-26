using System.Windows;
using System.Windows.Shapes;
using WtExplorer.Core;

namespace WtExplorer.WindowFrame;

// 그룹 색을 리소스 참조로 건다. 브러시를 값으로 읽어 두면 라이트·다크 전환 뒤에도 이전 모드의 색이 남는다.
internal static class GroupFill
{
    // 기본값이 색 하나와 같으면 그 색을 지정했을 때 변경 알림이 오지 않는다.
    public static readonly DependencyProperty ColorProperty = DependencyProperty.RegisterAttached(
        "Color", typeof(GroupColor?), typeof(GroupFill), new PropertyMetadata(null, OnColorChanged));

    public static GroupColor? GetColor(Shape shape) => (GroupColor?)shape.GetValue(ColorProperty);

    public static void SetColor(Shape shape, GroupColor? value) => shape.SetValue(ColorProperty, value);

    private static void OnColorChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is Shape shape && e.NewValue is GroupColor color)
        {
            shape.SetResourceReference(Shape.FillProperty, $"Group.{color}");
        }
    }
}
