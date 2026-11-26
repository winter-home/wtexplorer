using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WtExplorer.Core;

// 세션 형식은 사용자의 저장된 세션과 맞물린 계약이다(docs/wiki/session.md).
public static class SessionFormat
{
    private const int CurrentVersion = 1;

    // 형식에 정의된 필드가 빠짐없이 한 번씩, null이 아닌 값으로 있어야 읽는다. 값의 범위 보정은 Workspace 생성자가 맡는다.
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

    public static byte[] Serialize(WorkspaceState state)
    {
        // 목록 안의 null은 써지기는 하지만 다시 읽을 때 거절된다. 다시 읽지 못할 내용은 쓰지 않는다.
        if (!HasNoNullItems(state))
        {
            throw new ArgumentException("목록에 null이 있는 상태는 저장할 수 없습니다.", nameof(state));
        }

        return JsonSerializer.SerializeToUtf8Bytes(new SessionFile(CurrentVersion, state), Options);
    }

    // 읽지 못하는 내용이면 null을 돌려준다.
    // 돌려주는 상태는 아직 보정되지 않은 값이므로 모델에 들일 때는 반드시 Workspace 생성자를 거친다.
    public static WorkspaceState? Parse(ReadOnlySpan<byte> content)
    {
        // 편집기가 붙인 BOM은 직렬화기가 거절하므로 떼고 읽는다.
        if (content.StartsWith(Encoding.UTF8.Preamble))
        {
            content = content[Encoding.UTF8.Preamble.Length..];
        }

        try
        {
            var file = JsonSerializer.Deserialize<SessionFile>(content, Options);
            return file is { Version: CurrentVersion } && HasNoNullItems(file.Workspace) ? file.Workspace : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // 직렬화기는 목록 요소의 null을 걸러 주지 않는다.
    private static bool HasNoNullItems(WorkspaceState workspace) =>
        workspace.Groups.All(group => group is not null && group.Tabs.All(tab => tab is not null));

    private sealed record SessionFile(int Version, WorkspaceState Workspace);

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
