namespace WtExplorer.Core;

// 파일 위치와 이름은 사용자의 저장된 세션과 맞물린 계약이다(docs/wiki/session.md).
// 파일이나 폴더 때문에 실패하면 IOException 계열이나 UnauthorizedAccessException이 나가고, Open은 경로로 쓸 수 없는 폴더에 ArgumentException을 던진다.
// 호출하는 쪽은 이 예외만 열기·저장 실패로 처리한다.
public sealed class SessionStore
{
    // 같은 폴더를 연 저장소가 여럿이어도 임시 파일은 하나이므로 저장은 프로세스에서 한 번에 하나만 실행한다.
    private static readonly Lock Gate = new();

    private readonly string _directory;
    private readonly string _file;
    private readonly string _backup;

    private SessionStore(string directory)
    {
        // 작업 디렉터리가 나중에 바뀌어도 같은 파일을 다루도록 절대 경로로 고정한다.
        _directory = Path.GetFullPath(directory);
        _file = Path.Combine(_directory, "session.json");
        _backup = Path.Combine(_directory, "session.bak.json");
    }

    public static string DefaultDirectory
    {
        get
        {
            // 폴더를 찾지 못하면 빈 문자열이 온다. 그대로 이으면 실행한 위치마다 다른 폴더에 세션을 읽고 쓴다.
            var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return root.Length > 0 ? Path.Combine(root, "WtExplorer") : throw new DirectoryNotFoundException();
        }
    }

    // 저장소는 세션을 읽어 본 뒤에만 만들어진다. 접근하지 못해 읽어 보지 못한 채 저장하면 멀쩡한 세션이 기본 상태로 덮인다.
    // 여기서는 파일을 옮기거나 고치지 않는다. 읽지 못한 원본을 치울 수 없는 상황에서도 직전 저장본으로 복원해야 하기 때문이다.
    // restored의 작업 공간 상태는 아직 보정되지 않은 값이므로 Workspace 생성자에 넘기는 데에만 쓴다.
    public static SessionStore Open(string directory, out SessionState? restored)
    {
        var store = new SessionStore(directory);
        Directory.CreateDirectory(store._directory);
        restored = Read(store._file, out _) ?? Read(store._backup, out _);
        return store;
    }

    public void Save(SessionState session)
    {
        var content = SessionFormat.Serialize(session);

        lock (Gate)
        {
            // 같은 내용을 다시 쓰면 직전 저장본이 같은 내용으로 덮여 되돌아갈 지점이 사라진다.
            // 공백이나 BOM만 다른 파일도 같은 내용이므로 읽은 상태를 다시 직렬화해 비교한다.
            Directory.CreateDirectory(_directory);
            var current = Read(_file, out var isUnreadable);
            if (current is not null && SessionFormat.Serialize(current).AsSpan().SequenceEqual(content))
            {
                return;
            }

            // 쓰다가 실패해도 기존 파일이 제자리에 남도록, 임시 파일에 다 쓴 뒤에야 기존 파일을 옮긴다.
            var temp = _file + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }

            // 읽지 못하는 파일은 깨졌거나 더 높은 버전의 앱이 쓴 파일이다. 덮이거나 밀려나지 않게 다른 이름으로 남긴다.
            // 남기지 못하면 예외가 나가 저장이 중단되므로 그 파일은 그대로 남는다.
            // File.Move로 옮기는 것은 같은 이름이 이미 있을 때 실패해, 먼저 남긴 파일을 덮지 않기 때문이다.
            if (current is not null)
            {
                Read(_backup, out var isBackupUnreadable);
                if (isBackupUnreadable)
                {
                    File.Move(_backup, SetAsideName(_backup));
                }

                // 교체가 중간에 실패해 원본이 직전 저장본 이름으로만 남아도 Open이 그것으로 복원한다.
                File.Replace(temp, _file, _backup);
            }
            else
            {
                if (isUnreadable)
                {
                    File.Move(_file, SetAsideName(_file));
                }

                File.Move(temp, _file);
            }
        }
    }

    private static string SetAsideName(string path) => $"{path}.unreadable-{DateTime.Now:yyyyMMdd-HHmmssfff}";

    private static SessionState? Read(string path, out bool isUnreadable)
    {
        isUnreadable = false;

        // 파일이 없을 때만 없는 것으로 본다. 접근하지 못한 파일을 없다고 보면 이후 저장이 그 파일을 덮는다.
        // 폴더가 없는 것은 없는 것으로 보지 않는다. 드라이브가 끊겨 경로에 닿지 못할 때도 같은 예외가 나기 때문이다.
        // 그래서 읽기 전에 폴더를 만들어 두며, 닿지 못하는 경로는 거기서 실패한다.
        byte[] content;
        try
        {
            content = File.ReadAllBytes(path);
        }
        catch (FileNotFoundException)
        {
            return null;
        }

        var session = SessionFormat.Parse(content);
        isUnreadable = session is null;
        return session;
    }
}
