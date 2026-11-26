using System.Xml.Linq;
using WtExplorer.Core;

namespace WtExplorer.Core.Tests;

public class ThemeTokenTests
{
    private static readonly XName Key = XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml");

    private static string[] Keys(string theme)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Theme", $"{theme}.xaml");
        return [.. XDocument.Load(path).Root!.Elements().Select(element => element.Attribute(Key)!.Value).Order()];
    }

    [Fact]
    public void 라이트와_다크_사전은_같은_키를_정의하고_모든_그룹_색을_포함한다()
    {
        var light = Keys("Light");

        Assert.Equal(light, Keys("Dark"));
        Assert.Equal(
            Enum.GetNames<GroupColor>().Select(name => $"Group.{name}").Order(),
            light.Where(key => key.StartsWith("Group.", StringComparison.Ordinal)));
    }
}
