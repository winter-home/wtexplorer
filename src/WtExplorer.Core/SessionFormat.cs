using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WtExplorer.Core;

// 세션 형식은 사용자의 저장된 세션과 맞물린 계약이다(docs/wiki/session.md).
public static class SessionFormat
{
    private const int CurrentVersion = 5;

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
        Converters = { new NameConverter<GroupColor>(), new NameConverter<ViewKind>(), new NameConverter<GitPanelSide>() },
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

        var groups = workspace.Groups.Select(group => new GroupRecord<TabV3>(
            group.Name,
            group.Color,
            group.IsPinned,
            [.. group.Tabs.Select(tab => new TabV3(tab.Path, tab.Title, tab.IsPinned, tab.View, ToRecord(tab.Sort)))],
            group.ActiveTabIndex));

        // 읽을 때 버리는 창 자리와 탐색 창 너비, 패널 값은 쓸 때도 버린다. 쓴 내용과 다시 읽은 내용이 다르면 저장소가 같은 세션을 매번 다시 써 직전 저장본을 밀어낸다.
        var window = session.Window is { } placement && IsUsable(placement.Left, placement.Top, placement.Width, placement.Height)
            ? new WindowRecord(placement.Left, placement.Top, placement.Width, placement.Height, placement.IsMaximized)
            : null;
        return JsonSerializer.SerializeToUtf8Bytes(
            new FileV5(CurrentVersion, new WorkspaceRecord<TabV3>([.. groups], workspace.ActiveGroupIndex), window, Usable(session.TreeWidth), ToRecord(Usable(session.GitPanel))),
            Options);
    }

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
                1 => JsonSerializer.Deserialize<FileV1>(content, Options) is { } file ? ToState(file.Workspace, ToTab, null, null, null) : null,
                2 => JsonSerializer.Deserialize<FileV2>(content, Options) is { } file ? ToState(file.Workspace, ToTab, file.Window, null, null) : null,
                3 => JsonSerializer.Deserialize<FileV3>(content, Options) is { } file ? ToState(file.Workspace, ToTab, file.Window, null, null) : null,
                4 => JsonSerializer.Deserialize<FileV4>(content, Options) is { } file ? ToState(file.Workspace, ToTab, file.Window, file.TreeWidth, null) : null,
                5 => JsonSerializer.Deserialize<FileV5>(content, Options) is { } file ? ToState(file.Workspace, ToTab, file.Window, file.TreeWidth, file.GitPanel) : null,
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static TabState ToTab(TabV1 tab) => new(tab.Path, tab.Title, tab.IsPinned);

    private static TabState ToTab(TabV3 tab) => new(tab.Path, tab.Title, tab.IsPinned, tab.View, ToSort(tab.Sort));

    // 정렬 기준은 셸 속성 키를 「{형식 ID} 속성 번호」로 적는다.
    private static SortRecord? ToRecord(SortOrder? sort) =>
        sort is null ? null : new SortRecord(string.Create(CultureInfo.InvariantCulture, $"{sort.FormatId:B} {sort.PropertyId}"), sort.IsDescending);

    // 읽지 못하는 기준은 정렬을 바꾼 적이 없는 것으로 읽는다. 기준 하나 때문에 세션 전체를 버리지 않기 위해서다.
    private static SortOrder? ToSort(SortRecord? sort)
    {
        var at = sort?.Column.LastIndexOf(' ') ?? -1;
        return at > 0
            && Guid.TryParseExact(sort!.Column[..at], "B", out var formatId)
            && uint.TryParse(sort.Column[(at + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var propertyId)
                ? new SortOrder(formatId, propertyId, sort.IsDescending)
                : null;
    }

    private static SessionState? ToState<TTab>(WorkspaceRecord<TTab> workspace, Func<TTab, TabState> toTab, WindowRecord? window, int? treeWidth, GitPanelRecord? gitPanel)
    {
        // 직렬화기는 목록 요소의 null을 걸러 주지 않는다.
        if (workspace.Groups.Any(group => group is null || group.Tabs.Any(tab => tab is null)))
        {
            return null;
        }

        var groups = workspace.Groups.Select(group => new GroupState(
            group.Name, group.Color, group.IsPinned, [.. group.Tabs.Select(toTab)], group.ActiveTabIndex));

        return new SessionState(
            new WorkspaceState([.. groups], workspace.ActiveGroupIndex),
            window is not null && IsUsable(window.Left, window.Top, window.Width, window.Height) ? new WindowPlacement(window.Left, window.Top, window.Width, window.Height, window.IsMaximized) : null,
            Usable(treeWidth),
            gitPanel is null ? GitPanelState.Default : Usable(new GitPanelState(gitPanel.IsShown, gitPanel.Side, gitPanel.BottomHeight, gitPanel.RightWidth)));
    }

    // 크기가 없거나 오른쪽·아래 끝이 정수 범위를 넘는 창 자리는 쓸 수 없는 값이므로 창 자리가 없는 것으로 다룬다.
    private static bool IsUsable(int left, int top, int width, int height) =>
        width > 0 && height > 0 && (long)left + width <= int.MaxValue && (long)top + height <= int.MaxValue;

    // 0 이하인 탐색 창 너비는 쓸 수 없는 값이므로 너비를 모르는 것으로 다룬다. 창에 맞는 범위로 보이는 일은 창이 한다.
    private static int? Usable(int? treeWidth) => treeWidth > 0 ? treeWidth : null;

    // 모르는 위치는 기본 위치로, 0 이하인 크기는 정한 적이 없는 것으로 다룬다. 크기도 탐색 창 너비처럼 창에 맞는 범위로 보이는 일은 창이 한다.
    private static GitPanelState Usable(GitPanelState panel) => new(
        panel.IsShown,
        Enum.IsDefined(panel.Side) ? panel.Side : GitPanelState.Default.Side,
        Usable(panel.BottomHeight),
        Usable(panel.RightWidth));

    private static GitPanelRecord ToRecord(GitPanelState panel) => new(panel.IsShown, panel.Side, panel.BottomHeight, panel.RightWidth);

    // 아래 레코드는 속성 이름과 구성이 그대로 파일 형식이다. 바꾸면 이미 저장된 파일을 읽지 못하므로,
    // 형식을 바꿀 때는 버전을 올리고 새 레코드를 더해 이전 버전의 레코드로 예전 파일을 계속 읽는다.
    // 매개변수에 기본값을 주면 그 필드가 빠진 파일도 읽히므로 기본값을 두지 않는다.
    private sealed record VersionOnly(int Version);

    private sealed record FileV1(int Version, WorkspaceRecord<TabV1> Workspace);

    private sealed record FileV2(int Version, WorkspaceRecord<TabV1> Workspace, WindowRecord? Window);

    private sealed record FileV3(int Version, WorkspaceRecord<TabV3> Workspace, WindowRecord? Window);

    private sealed record FileV4(int Version, WorkspaceRecord<TabV3> Workspace, WindowRecord? Window, int? TreeWidth);

    private sealed record FileV5(int Version, WorkspaceRecord<TabV3> Workspace, WindowRecord? Window, int? TreeWidth, GitPanelRecord GitPanel);

    private sealed record GitPanelRecord(bool IsShown, GitPanelSide Side, int? BottomHeight, int? RightWidth);

    private sealed record WorkspaceRecord<TTab>(IReadOnlyList<GroupRecord<TTab>> Groups, int ActiveGroupIndex);

    private sealed record GroupRecord<TTab>(string Name, GroupColor Color, bool IsPinned, IReadOnlyList<TTab> Tabs, int ActiveTabIndex);

    private sealed record TabV1(string Path, string Title, bool IsPinned);

    private sealed record TabV3(string Path, string Title, bool IsPinned, ViewKind View, SortRecord? Sort);

    private sealed record SortRecord(string Column, bool IsDescending);

    private sealed record WindowRecord(int Left, int Top, int Width, int Height, bool IsMaximized);

    private sealed class NameConverter<T> : JsonConverter<T>
        where T : struct, Enum
    {
        // 모르는 이름(색, 보기, 패널 위치)은 집합에 없는 값으로 읽어 읽은 쪽의 보정(작업 공간은 Workspace 생성자, 패널은 Usable)에 맡긴다. 이름 하나 때문에 세션 전체를 버리지 않기 위해서다.
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String)
            {
                throw new JsonException();
            }

            var index = Array.IndexOf(Enum.GetNames<T>(), reader.GetString());
            return index < 0 ? (T)Enum.ToObject(typeof(T), -1) : Enum.GetValues<T>()[index];
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }
}
