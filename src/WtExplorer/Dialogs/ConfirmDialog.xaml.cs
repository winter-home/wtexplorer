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

    // 창이 뜨기 전(owner가 null)에는 작업 표시줄에 두고 화면 가운데에 띄운다. 그러지 않으면 다른 창 뒤에 숨었을 때 찾을 수 없다.
    public static void Tell(Window? owner, string title, string message)
    {
        var dialog = new ConfirmDialog { Owner = owner, Title = title };
        if (owner is null)
        {
            dialog.ShowInTaskbar = true;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        dialog.Message.Text = message;
        dialog.Accept.Visibility = Visibility.Collapsed;
        dialog.Cancel.Content = "확인";
        dialog.ShowDialog();
    }

    private void OnAccept(object sender, RoutedEventArgs e) => DialogResult = true;
}
