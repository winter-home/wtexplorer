using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WtExplorer.Core;

// 뒤에 뜬 실행이 실행 중인 프로세스에 경로를 넘기는 방식이다. 버전 사이의 계약이라 값을 바꾸면 업데이트한 뒤 다시 실행한 것이 이전 버전에 넘기지 못한다(docs/wiki/session.md).
// 보내는 쪽은 길이 머리말(4바이트, 리틀 엔디언)과 경로 목록의 JSON을 보내고, 받는 쪽은 1바이트로 답한다.
public static class InstanceProtocol
{
    public const byte Accepted = 1;

    // 받기를 멈췄다(창이 닫힘). 보내는 쪽은 잠금이 풀릴 때 이어받는다.
    public const byte NotYet = 0;

    // 다른 로그온 세션의 실행이다. 그쪽에 창을 보일 수 없다.
    public const byte Declined = 2;

    public const int HeaderBytes = sizeof(int);

    public const int MaxMessageBytes = 1 << 20;

    // 같은 세션 폴더를 쓰는 실행끼리 같은 파이프 이름이다. 사용자도 넣는다. 파이프 이름은 다른 사용자와 함께 쓰는 이름 공간에 있다.
    // 「\\?\」 접두사만 걷어 낸다. 연결 지점 같은 다른 표기는 이름이 달라도 세션 폴더의 잠금(SessionLock)이 함께 쓰지 못하게 막는다.
    public static string PipeName(string sessionDirectory, string user)
    {
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sessionDirectory)).ToUpperInvariant();
        folder = folder.StartsWith(@"\\?\UNC\", StringComparison.Ordinal) ? @"\\" + folder[8..]
            : folder.StartsWith(@"\\?\", StringComparison.Ordinal) ? folder[4..]
            : folder;
        return "WtExplorer-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(user + "\n" + folder)))[..32];
    }

    // 상한을 넘으면 앞에서부터 들어가는 만큼만 보낸다. 명령줄은 짧아도 경로마다 현재 폴더가 붙어 길어질 수 있다.
    public static byte[] Frame(IReadOnlyList<string> paths)
    {
        var message = JsonSerializer.SerializeToUtf8Bytes(paths);
        if (message.Length > MaxMessageBytes)
        {
            var (fits, over) = (0, paths.Count);
            while (over - fits > 1)
            {
                var middle = fits + (over - fits) / 2;
                (fits, over) = JsonSerializer.SerializeToUtf8Bytes(paths.Take(middle)).Length <= MaxMessageBytes ? (middle, over) : (fits, middle);
            }

            message = JsonSerializer.SerializeToUtf8Bytes(paths.Take(fits));
        }

        var frame = new byte[HeaderBytes + message.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, message.Length);
        message.CopyTo(frame, HeaderBytes);
        return frame;
    }

    // 다른 프로세스가 보낸 것이다. 상한을 넘는 길이는 내용을 읽기 전에 버린다.
    public static int? MessageLength(ReadOnlySpan<byte> header) =>
        BinaryPrimitives.ReadInt32LittleEndian(header) is var length and >= 0 and <= MaxMessageBytes ? length : null;

    // 꼴이 다르면 버린다.
    public static IReadOnlyList<string>? Paths(ReadOnlySpan<byte> message)
    {
        try
        {
            return JsonSerializer.Deserialize<string[]>(message) is { } paths && paths.All(path => path is not null) ? paths : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
