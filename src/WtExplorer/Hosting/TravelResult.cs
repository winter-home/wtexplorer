namespace WtExplorer.Hosting;

// 탐색을 시킨 결과다.
internal enum TravelResult
{
    // 셸이 받았거나 이미 그리로 갔거나 다시 시킬 따라가기로 남았다.
    Started,

    // 시작하지 못했다(셸이 받지 않음, 가리키는 곳을 찾지 못함). 알림 처리 중에 시켜 거절된 호출은 ExplorerHost.Reject의 isUndecided.
    Failed,

    // 앞 탐색이 끝나지 않아 시작하지 못했다(셸이 바빠 거절, 앞선 뒤로·앞으로가 끝나지 않음).
    Busy,

    // 시키기 전이나 호출 안에서 다른 탐색이 대신했다. 가는 곳은 그 탐색의 것이고 실패를 알리지 않는다.
    Overtaken,

    // 갈 곳이 없어 시키지 않았다(뒤로·앞으로·위로).
    Unavailable,
}

internal static class TravelResults
{
    public static bool IsFailure(this TravelResult result) => result is TravelResult.Failed or TravelResult.Busy;
}
