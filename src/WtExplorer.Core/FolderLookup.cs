namespace WtExplorer.Core;

public static class FolderLookup
{
    private const int PathNotFound = unchecked((int)0x80070003);

    public const int UnknownFailure = unchecked((int)0x80004005);

    // 「없음」일 때만 상위로 올라간다. 드라이브·네트워크·권한 때문에 확인하지 못한 경로까지 상위로 옮겨 저장하면 다시 연결돼도 원래 탭으로 돌아가지 못한다.
    // 그래서 probe는 닿을 수 없는 뿌리(끊긴 매핑 드라이브 등)를 폴더로 주지 말고 그 까닭을 준다.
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
