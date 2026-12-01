using System.Text;
using WtExplorer.Core;

namespace WtExplorer.Core.Tests;

// 버전 사이의 계약이라 값을 고정해 지킨다. 바뀌면 업데이트한 뒤 다시 실행한 것이 실행 중인 이전 버전에 넘기지 못한다.
public class InstanceProtocolTests
{
    [Fact]
    public void 같은_세션_폴더는_표기가_달라도_같은_파이프_이름이다()
    {
        const string name = "WtExplorer-7C92D0005F4FA9C09255A0B6A26CDC15";
        Assert.Equal(name, InstanceProtocol.PipeName(@"C:\Users\a\AppData\Local\WtExplorer", "S-1"));
        Assert.Equal(name, InstanceProtocol.PipeName(@"c:\users\A\appdata\local\wtexplorer\", "S-1"));
        Assert.Equal(name, InstanceProtocol.PipeName(@"\\?\C:\Users\a\AppData\Local\WtExplorer", "S-1"));
        Assert.NotEqual(name, InstanceProtocol.PipeName(@"C:\tmp\s71", "S-1"));
        Assert.NotEqual(name, InstanceProtocol.PipeName(@"C:\Users\a\AppData\Local\WtExplorer", "S-2"));
    }

    [Fact]
    public void 보내는_꼴은_길이_머리말과_경로_목록의_JSON이다()
    {
        var frame = InstanceProtocol.Frame([@"C:\a"]);
        Assert.Equal([9, 0, 0, 0, .. Encoding.UTF8.GetBytes(@"[""C:\\a""]")], frame);
        Assert.Equal(9, InstanceProtocol.MessageLength(frame));
        Assert.Equal([@"C:\a"], InstanceProtocol.Paths(frame.AsSpan(InstanceProtocol.HeaderBytes)));
        Assert.Equal((1, 0, 2), (InstanceProtocol.Accepted, InstanceProtocol.NotYet, InstanceProtocol.Declined));
    }

    [Fact]
    public void 다른_프로세스가_보낸_꼴이_다르거나_너무_긴_내용은_버린다()
    {
        Assert.Null(InstanceProtocol.MessageLength(BitConverter.GetBytes(InstanceProtocol.MaxMessageBytes + 1)));
        Assert.Null(InstanceProtocol.MessageLength(BitConverter.GetBytes(-1)));
        Assert.Null(InstanceProtocol.Paths(Encoding.UTF8.GetBytes("{")));
        Assert.Null(InstanceProtocol.Paths(Encoding.UTF8.GetBytes("[null]")));
    }

    [Fact]
    public void 상한을_넘는_목록은_앞에서부터_들어가는_만큼만_보낸다()
    {
        // 앞에 짧은 경로가 몰려 있어도 들어가는 데까지 보낸다.
        string[] paths = [.. Enumerable.Range(0, 3000).Select(index => $"{index:D4}" + new string('a', index < 1000 ? 10 : 1000))];
        var frame = InstanceProtocol.Frame(paths);
        Assert.Equal(frame.Length - InstanceProtocol.HeaderBytes, InstanceProtocol.MessageLength(frame));
        var sent = InstanceProtocol.Paths(frame.AsSpan(InstanceProtocol.HeaderBytes))!;
        Assert.Equal(paths[..sent.Count], sent);
        Assert.True(InstanceProtocol.Frame(paths[..(sent.Count + 1)]).Length - InstanceProtocol.HeaderBytes < System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(paths[..(sent.Count + 1)]).Length);
    }
}
