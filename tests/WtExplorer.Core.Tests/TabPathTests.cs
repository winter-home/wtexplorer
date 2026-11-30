using WtExplorer.Core;

namespace WtExplorer.Core.Tests;

public class TabPathTests
{
    [Fact]
    public void 이름이_바뀐_위치의_탭_경로를_같은_꼴로만_옮긴다()
    {
        const string Former = @"내 PC\Galaxy S8";
        const string Self = @"::{20D04FE0-3AEA-1069-A2D8-08002B30309D}\\?\usb#vid";

        Assert.Equal(Self, TabPath.Rebase(Former, Former, Self, @"내 PC\Galaxy S9"));
        Assert.Equal(@"내 PC\Galaxy S9\Phone\Alarms", TabPath.Rebase(@"내 PC\Galaxy S8\Phone\Alarms", Former, Self, @"내 PC\Galaxy S9"));
        Assert.Null(TabPath.Rebase(@"내 PC\Galaxy S8\Phone\Alarms", Former, Self, Self));

        Assert.Null(TabPath.Rebase(@"내 PC\galaxy s8\Phone", Former, Self, @"내 PC\Galaxy S9"));
        Assert.Null(TabPath.Rebase(@"내 PC\Galaxy S80", Former, Self, @"내 PC\Galaxy S9"));
        Assert.Equal(@"D:\b\c", TabPath.Rebase(@"d:\A\c", @"D:\a", @"D:\b", @"D:\b"));
    }
}
