namespace WtExplorer.Core;

// 탭을 열 때 그 경로로 갈 곳을 정한다. 폴더만 없으면 남아 있는 가장 가까운 상위로 옮기고, 탭은 그 경로로 저장된다.
public static class FolderLookup
{
    private const int PathNotFound = unchecked((int)0x80070003);

    // 까닭을 알 수 없는 실패(E_FAIL)다. 셸이 실패만 알렸거나 풀다 예외가 났다.
    public const int UnknownFailure = unchecked((int)0x80004005);

    // probe는 이름 하나를 풀어 (찾은 것, 폴더인지, 못 찾은 까닭)을 준다.
    // 폴더로 풀리면 그것을 주고, 「없음」이거나 같은 이름의 파일이면 상위로 올라간다.
    // 상위가 「없음」일 때만 더 올라간다. 드라이브·네트워크·권한으로 확인하지 못하면 그 까닭을 주어 탭의 경로를 그대로 두게 한다.
    // 더 위로 옮겨 저장하면 원래 경로를 잃고, 다시 연결돼도 그 탭으로 돌아가지 못한다.
    // 그래서 probe는 닿을 수 없는 뿌리(끊긴 매핑 드라이브 등)를 폴더로 주지 말고 그 까닭을 준다. 폴더로 주면 그리로 옮겨 저장된다.
    public static (T? Found, int Error) Resolve<T>(string path, Func<string, (T? Found, bool IsFolder, int Error)> probe)
        where T : class
    {
        for (var at = path; ; )
        {
            var (found, isFolder, error) = probe(at);
            if (found is not null && isFolder)
            {
                return (found, 0);
            }

            if (found is null && !IsMissing(error))
            {
                return (null, error);
            }

            // 셸 이름(「::{…}」, 「shell:」)은 상위를 글자로 구할 수 없다. 표시 이름 경로(TabPath)는 글자로 상위를 구할 수 있지만 구하지 않는다.
            // 휴대폰이 빠져도 따라가지 못해 「없음」이 되므로, 올라가면 연결이 끊긴 것만으로 탭 경로가 상위로 덮여 저장된다.
            if (!Path.IsPathFullyQualified(at) || Path.GetDirectoryName(at) is not { } parent)
            {
                return (null, PathNotFound);
            }

            at = parent;
        }
    }

    public static bool IsMissing(int error) => (uint)error is 0x80070002 or 0x80070003;
}
