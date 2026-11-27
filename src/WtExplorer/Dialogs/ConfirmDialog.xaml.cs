using System.Windows;

namespace WtExplorer.Dialogs;

// 시스템 메시지 상자는 앱의 다크 모드를 따르지 않아 직접 만든 창으로 알리거나 묻는다.
public partial class ConfirmDialog : Window
{
    private ConfirmDialog() => InitializeComponent();

    public static bool Ask(Window owner, string title, string message, string accept)
    {
        var dialog = new ConfirmDialog { Owner = owner, Title = title };
        dialog.Message.Text = message;
        dialog.Accept.Content = accept;
        return dialog.ShowDialog() == true;
    }

    public static void Tell(Window owner, string title, string message)
    {
        var dialog = new ConfirmDialog { Owner = owner, Title = title };
        dialog.Message.Text = message;
        dialog.Accept.Visibility = Visibility.Collapsed;
        dialog.Cancel.Content = "확인";
        dialog.ShowDialog();
    }

    private void OnAccept(object sender, RoutedEventArgs e) => DialogResult = true;
}
