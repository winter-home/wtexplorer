using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using WtExplorer.Core;
using WtExplorer.Hosting;
using WtExplorer.Interop;

namespace WtExplorer.WindowFrame;

public partial class MainWindow
{
    // 폴더에 붙여넣을 수 있는 것의 형식이다. 파일, 셸 항목, 파일로 내주는 내용(메일의 첨부 등). 글자나 그림은 붙여넣을 수 없다.
    private static readonly uint[] ItemFormats =
    [
        Native.CF_HDROP,
        Native.RegisterClipboardFormat("Shell IDList Array"),
        Native.RegisterClipboardFormat("FileGroupDescriptorW"),
    ];

    private void AttachClipboard(IntPtr hwnd)
    {
        HwndSource.FromHwnd(hwnd)!.AddHook(ClipboardProc);
        Native.AddClipboardFormatListener(hwnd);
    }

    private IntPtr ClipboardProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_CLIPBOARDUPDATE)
        {
            ShowCommands();
        }

        return IntPtr.Zero;
    }

    private void ShowCommands()
    {
        var actions = ActiveHost?.Actions ?? ViewActions.None;
        NewButton.IsEnabled = actions.HasFlag(ViewActions.Create);
        CutButton.IsEnabled = actions.HasFlag(ViewActions.Cut);
        CopyButton.IsEnabled = actions.HasFlag(ViewActions.Copy);
        PasteButton.IsEnabled = actions.HasFlag(ViewActions.Paste) && ItemFormats.Any(Native.IsClipboardFormatAvailable);
        RenameButton.IsEnabled = actions.HasFlag(ViewActions.Rename);
        DeleteButton.IsEnabled = actions.HasFlag(ViewActions.Delete);
    }

    // 탐색기처럼 Shift를 누른 채 삭제하면 휴지통을 거치지 않는다. 키 상태는 누른 때에 읽는다. 실행하기까지 셸을 부르는 동안 바뀔 수 있다.
    private void OnCommandClick(object sender, RoutedEventArgs e)
    {
        var action = (ViewActions)((FrameworkElement)sender).Tag;
        ActiveHost?.Run(action, action == ViewActions.Delete && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
    }

    private void OnNewClick(object sender, RoutedEventArgs e)
    {
        if (ActiveHost is { } host && host.OpenNewMenu() is { } shell && !ShowShellItems(NewButton, host, shell, shell.NewItems()))
        {
            host.Run(ViewActions.Create, false);
        }
    }

    private void OnSortClick(object sender, RoutedEventArgs e)
    {
        if (ActiveHost is { } host && host.OpenSortMenu() is { } shell)
        {
            ShowShellItems(SortButton, host, shell, shell.SortItems());
        }
    }

    private void OnViewClick(object sender, RoutedEventArgs e)
    {
        var menu = (ContextMenu)FindResource("ViewMenu");
        var kind = ActiveHost?.Status?.Kind;
        foreach (MenuItem item in menu.Items)
        {
            var name = (string)item.Header;
            Mark(item, (ViewKind)item.Tag == kind, name, "현재 보기", new TextBlock { Text = name });
        }

        menu.PlacementTarget = ViewButton;
        menu.IsOpen = true;
    }

    // 셸 메뉴에서 읽은 항목을 버튼 아래에 띄운다. 띄울 항목이 없으면 셸 메뉴를 닫고 false를 준다.
    private bool ShowShellItems(Button button, ExplorerHost host, ShellMenu shell, IReadOnlyList<ShellMenuItem?> items)
    {
        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom };
        var iconSize = (double)FindResource("Chrome.IconSize");
        var isChosen = false;
        var hasCurrent = items.Any(item => item is { IsChecked: true });
        foreach (var item in items)
        {
            if (item is null)
            {
                menu.Items.Add(new Separator());
                continue;
            }

            var entry = new MenuItem
            {
                Header = Keyed(MenuText(item.Text), "_"),
                Icon = item.Icon is null ? null : new Image { Source = item.Icon, Width = iconSize, Height = iconSize },
                IsEnabled = item.IsEnabled,
            };
            if (hasCurrent)
            {
                Mark(entry, item.IsChecked, Keyed(item.Text, ""), "현재 값", new AccessText { Text = (string)entry.Header });
            }

            entry.Click += (_, _) =>
            {
                // 셸이 실행하는 도중에 창을 띄우면(권한 확인 등) 그동안에도 이 스레드의 예약된 일이 돈다. 셸 메뉴는 실행이 끝난 뒤에 닫는다.
                isChosen = true;
                try
                {
                    // 그 사이 보이는 탭이 바뀌었으면 하지 않는다. 가려진 탭의 폴더에 걸린다.
                    if (host == ActiveHost)
                    {
                        host.Run(shell, item);
                    }
                }
                finally
                {
                    shell.Dispose();
                }
            };
            menu.Items.Add(entry);
        }

        if (menu.Items.Count == 0)
        {
            shell.Dispose();
            return false;
        }

        // 항목의 Click은 메뉴가 닫힌 뒤에 온다. 고르지 않고 닫은 메뉴만 여기서 닫는다.
        menu.Closed += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
        {
            if (!isChosen)
            {
                shell.Dispose();
            }
        });
        menu.IsOpen = true;
        return true;
    }

    // 셸은 바로 가기 글자를 「&」로, WPF는 「_」로 적는다. 「&&」는 글자 「&」다.
    private static string Keyed(string shellText, string key) => shellText.Replace("&&", "\0").Replace("&", key).Replace("\0", "&");
}
