using WtExplorer.Core;

namespace WtExplorer.Core.Tests;

public class FolderLookupTests
{
    private const int FileNotFound = unchecked((int)0x80070002);
    private const int PathNotFound = unchecked((int)0x80070003);
    private const int AccessDenied = unchecked((int)0x80070005);
    private const int InvalidDrive = unchecked((int)0x8007000F);

    [Fact]
    public void 폴더만_없으면_상위로_옮기고_확인하지_못하면_경로를_둔다()
    {
        var shell = new Dictionary<string, (string? Found, bool IsFolder, int Error)>
        {
            [@"D:\a"] = (@"D:\a", true, 0),
            [@"D:\a\file"] = (@"D:\a\file", false, 0),
            [@"D:\locked"] = (null, false, AccessDenied),
            [@"내 PC\Galaxy S8"] = (@"내 PC\Galaxy S8", true, 0),
        };
        (string? Found, bool IsFolder, int Error) Probe(string name) =>
            shell.TryGetValue(name, out var result) ? result : (null, false, name.StartsWith("Q:") ? InvalidDrive : FileNotFound);

        Assert.Equal((@"D:\a", 0), FolderLookup.Resolve<string>(@"D:\a", Probe));
        Assert.Equal((@"D:\a", 0), FolderLookup.Resolve<string>(@"D:\a\gone\deeper", Probe));

        // 같은 이름의 파일은 폴더가 없는 것으로 본다. 뷰는 파일로 가지 않는다.
        Assert.Equal((@"D:\a", 0), FolderLookup.Resolve<string>(@"D:\a\file", Probe));

        // 상위를 권한·드라이브 때문에 확인하지 못하면 옮기지 않는다.
        Assert.Equal(((string?)null, AccessDenied), FolderLookup.Resolve<string>(@"D:\locked\gone", Probe));
        Assert.Equal(((string?)null, InvalidDrive), FolderLookup.Resolve<string>(@"Q:\gone", Probe));

        // 표시 이름 경로는 기기가 빠져도 「없음」이라 상위로 옮기면 그 기기의 경로를 잃는다.
        Assert.Equal(((string?)null, PathNotFound), FolderLookup.Resolve<string>(@"내 PC\Galaxy S8\Phone", Probe));
    }
}
