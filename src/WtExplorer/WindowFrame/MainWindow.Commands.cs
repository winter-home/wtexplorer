using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;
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

    private void OnCommandClick(object sender, RoutedEventArgs e) => ActiveHost?.Run((ViewActions)((FrameworkElement)sender).Tag);

    private void OnNewClick(object sender, RoutedEventArgs e)
    {
        if (ActiveHost is not { } host || host.OpenNewMenu() is not { } shell)
        {
            return;
        }

        var menu = new ContextMenu { PlacementTarget = NewButton, Placement = PlacementMode.Bottom };
        var iconSize = (double)FindResource("Chrome.IconSize");
        var isChosen = false;
        foreach (var item in shell.NewItems())
        {
            if (item is null)
            {
                menu.Items.Add(new Separator());
                continue;
            }

            var entry = new MenuItem
            {
                // 셸은 바로 가기 글자를 「&」로, WPF는 「_」로 적는다.
                Header = MenuText(item.Text).Replace("&&", "\0").Replace('&', '_').Replace("\0", "&"),
                Icon = item.Icon is null ? null : new Image { Source = item.Icon, Width = iconSize, Height = iconSize },
                IsEnabled = item.IsEnabled,
            };
            entry.Click += (_, _) =>
            {
                // 셸이 만드는 도중에 창을 띄우면(권한 확인 등) 그동안에도 이 스레드의 예약된 일이 돈다. 셸 메뉴는 만들기가 끝난 뒤에 닫는다.
                isChosen = true;
                try
                {
                    // 그 사이 보이는 탭이 바뀌었으면 만들지 않는다. 가려진 탭의 폴더에 만들게 된다.
                    if (host == ActiveHost)
                    {
                        host.Create(shell, item);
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
            host.Run(ViewActions.Create);
            return;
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
    }
}
