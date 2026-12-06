namespace WtExplorer.Hosting;

internal enum TravelResult
{
    // 이미 그리로 갔거나 다시 시킬 따라가기로 남은 것도 포함한다.
    Started,

    // 알림 처리 중에 시켜 거절된 호출은 다른 탐색이 대신했는지 몰라도 이것으로 정한다(ExplorerHost.Reject의 isUndecided).
    Failed,

    Busy,

    // 가는 곳은 대신한 탐색의 것이라 실패를 알리지 않는다.
    Overtaken,

    Unavailable,
}

internal static class TravelResults
{
    public static bool IsFailure(this TravelResult result) => result is TravelResult.Failed or TravelResult.Busy;
}
