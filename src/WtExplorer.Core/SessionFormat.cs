using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WtExplorer.Core;

// 세션 형식은 사용자의 저장된 세션과 맞물린 계약이다(docs/wiki/session.md).
public static class SessionFormat
{
    private const int CurrentVersion = 2;

    // 형식에 정의된 필드가 빠짐없이 한 번씩 있어야 읽는다. null은 형식이 허용한 곳에서만 받는다. 작업 공간 값의 범위 보정은 Workspace 생성자가 맡는다.
    // 모르는 필드를 거절하는 것은 버전을 올리지 않은 채 필드가 더해진 경우에 대비해서다.
    // 건너뛰고 읽으면 이전 버전의 앱이 그 값을 버린 채 다음 저장에서 덮어쓴다.
    private static readonly JsonSerializerOptions Options = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new GroupColorConverter() },
    };

    // 버전만 먼저 읽는다. 나머지 필드는 그 버전의 레코드가 엄격하게 읽으므로 여기서는 건너뛴다.
    private static readonly JsonSerializerOptions VersionOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static byte[] Serialize(SessionState session)
    {
        // 목록 안의 null은 다시 읽을 때 거절된다. 다시 읽지 못할 내용은 쓰지 않는다.
        var workspace = session.Workspace;
        if (workspace.Groups.Any(group => group is null || group.Tabs.Any(tab => tab is null)))
        {
            throw new ArgumentException("목록에 null이 있는 상태는 저장할 수 없습니다.", nameof(session));
        }

        var groups = workspace.Groups.Select(group => new GroupRecord(
            group.Name, group.Color, group.IsPinned, [.. group.Tabs.Select(tab => new TabRecord(tab.Path, tab.Title, tab.IsPinned))], group.ActiveTabIndex));

        // 읽을 때 버리는 창 자리는 쓸 때도 버린다. 쓴 내용과 다시 읽은 내용이 다르면 저장소가 같은 세션을 매번 다시 써 직전 저장본을 밀어낸다.
        var window = session.Window is { } placement && IsUsable(placement.Left, placement.Top, placement.Width, placement.Height)
            ? new WindowRecord(placement.Left, placement.Top, placement.Width, placement.Height, placement.IsMaximized)
            : null;
        return JsonSerializer.SerializeToUtf8Bytes(
            new FileV2(CurrentVersion, new WorkspaceRecord([.. groups], workspace.ActiveGroupIndex), window), Options);
    }

    // 읽지 못하는 내용이면 null을 돌려준다.
    // 돌려주는 작업 공간 상태는 아직 보정되지 않은 값이므로 모델에 들일 때는 반드시 Workspace 생성자를 거친다.
    public static SessionState? Parse(ReadOnlySpan<byte> content)
    {
        // 편집기가 붙인 BOM은 직렬화기가 거절하므로 떼고 읽는다.
        if (content.StartsWith(Encoding.UTF8.Preamble))
        {
            content = content[Encoding.UTF8.Preamble.Length..];
        }

        try
        {
            return JsonSerializer.Deserialize<VersionOnly>(content, VersionOptions)?.Version switch
            {
                1 => JsonSerializer.Deserialize<FileV1>(content, Options) is { } file ? ToState(file.Workspace, null) : null,
                2 => JsonSerializer.Deserialize<FileV2>(content, Options) is { } file ? ToState(file.Workspace, file.Window) : null,
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static SessionState? ToState(WorkspaceRecord workspace, WindowRecord? window)
    {
        // 직렬화기는 목록 요소의 null을 걸러 주지 않는다.
        if (workspace.Groups.Any(group => group is null || group.Tabs.Any(tab => tab is null)))
        {
            return null;
        }

        var groups = workspace.Groups.Select(group => new GroupState(
            group.Name, group.Color, group.IsPinned, [.. group.Tabs.Select(tab => new TabState(tab.Path, tab.Title, tab.IsPinned))], group.ActiveTabIndex));

        return new SessionState(
            new WorkspaceState([.. groups], workspace.ActiveGroupIndex),
            window is not null && IsUsable(window.Left, window.Top, window.Width, window.Height) ? new WindowPlacement(window.Left, window.Top, window.Width, window.Height, window.IsMaximized) : null);
    }

    // 크기가 없거나 오른쪽·아래 끝이 정수 범위를 넘는 창 자리는 쓸 수 없는 값이므로 창 자리가 없는 것으로 다룬다.
    private static bool IsUsable(int left, int top, int width, int height) =>
        width > 0 && height > 0 && (long)left + width <= int.MaxValue && (long)top + height <= int.MaxValue;

    // 아래 레코드는 속성 이름과 구성이 그대로 파일 형식이다. 바꾸면 이미 저장된 파일을 읽지 못하므로,
    // 형식을 바꿀 때는 버전을 올리고 새 레코드를 더해 이전 버전의 레코드로 예전 파일을 계속 읽는다.
    // 매개변수에 기본값을 주면 그 필드가 빠진 파일도 읽히므로 기본값을 두지 않는다.
    private sealed record VersionOnly(int Version);

    private sealed record FileV1(int Version, WorkspaceRecord Workspace);

    private sealed record FileV2(int Version, WorkspaceRecord Workspace, WindowRecord? Window);

    private sealed record WorkspaceRecord(IReadOnlyList<GroupRecord> Groups, int ActiveGroupIndex);

    private sealed record GroupRecord(string Name, GroupColor Color, bool IsPinned, IReadOnlyList<TabRecord> Tabs, int ActiveTabIndex);

    private sealed record TabRecord(string Path, string Title, bool IsPinned);

    private sealed record WindowRecord(int Left, int Top, int Width, int Height, bool IsMaximized);

    private sealed class GroupColorConverter : JsonConverter<GroupColor>
    {
        // 모르는 색 이름은 집합에 없는 값으로 읽어 Workspace 생성자의 보정에 맡긴다. 색 하나 때문에 세션 전체를 버리지 않기 위해서다.
        public override GroupColor Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String)
            {
                throw new JsonException();
            }

            var index = Array.IndexOf(Enum.GetNames<GroupColor>(), reader.GetString());
            return index < 0 ? (GroupColor)(-1) : Enum.GetValues<GroupColor>()[index];
        }

        public override void Write(Utf8JsonWriter writer, GroupColor value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }
}
