using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using WtExplorer.Core;

namespace WtExplorer.Interop;

// 이름 공간의 한 위치다. IdList는 그 위치의 절대 PIDL이다.
// PointsElsewhere는 다른 곳의 폴더를 가리키는 항목(빠른 실행의 항목, 홈 아래 항목)이라는 표시다. 그런 위치로는 PIDL이 아니라 가리키는 폴더로 간다.
internal sealed record ShellLocation(string Name, byte[] IdList, bool PointsElsewhere = false)
{
    // 읽을 때마다 셸에 묻는다.
    public ImageSource? Icon => ShellIcons.Of(IdList);

    // 목록 컨트롤의 UI 자동화가 항목의 이름으로 읽는다.
    public override string ToString() => Name;
}

internal static class ShellPath
{
    // 이름 공간의 뿌리(바탕 화면)다. PIDL이 끝 표시뿐이다.
    public static byte[] Root => new byte[sizeof(ushort)];

    private const string Home = "::{F874310E-B6B7-47DC-BC84-B9E6B38F5903}";
    private const string Gallery = "::{E88865EA-0E1C-4E20-9AA6-EDCD0212C87C}";

    // 위치까지의 단계를 뿌리 쪽부터 준다. 뿌리(바탕 화면)는 그 아래 위치의 단계로 넣지 않고, 위치가 뿌리일 때만 준다.
    public static IReadOnlyList<ShellLocation> Steps(byte[] idList)
    {
        // PIDL은 길이(2바이트)로 시작하는 항목이 이어지고 길이 0으로 끝난다. 앞쪽 항목들에 끝 표시를 붙이면 조상의 PIDL이다.
        var steps = new List<ShellLocation>();
        var end = 0;
        while (BitConverter.ToUInt16(idList, end) is var size and > 0)
        {
            end += size;
            var ancestor = new byte[end + sizeof(ushort)];
            Array.Copy(idList, ancestor, end);
            steps.Add(Location(ancestor));
        }

        return steps.Count > 0 ? steps : [Location(idList)];
    }

    // 위치 바로 아래의 폴더(압축 파일 포함)를 셸이 놓는 순서로 준다. 읽을 수 없는 위치는 폴더가 없는 것으로 준다.
    // 탐색기의 주소 줄 목록처럼 숨긴 항목은 보기 설정과 상관없이 뺀다. named이면 빼지 않는다.
    // complete이면 끝까지 읽은 목록만 준다. 저장된 글자를 따라갈 때 중간에 끊긴 목록에서는 같은 이름의 형제 하나만 보고 그것을 고를 수 있다.
    private static IReadOnlyList<ShellLocation> Children(byte[] idList, bool named = false, bool complete = false) =>
        Read(idList, named, complete, stop: null)!;

    // stop이 참이 되면 null을 준다. 셸에 묻는 사이에만 본다. 항목 하나를 기다리는 동안과 정렬하는 동안에는 멈추지 못한다.
    private static IReadOnlyList<ShellLocation>? Read(byte[] idList, bool named, bool complete, Func<bool>? stop)
    {
        if (FolderOf(idList) is not { } folder)
        {
            return [];
        }

        if (stop?.Invoke() == true)
        {
            return null;
        }

        // 소유 창을 주지 않는다. 주면 셸이 암호나 디스크를 묻는 창을 띄울 수 있다.
        var hidden = named ? Native.AllHiddenItemFlags : 0;
        if (folder.EnumObjects(IntPtr.Zero, Native.SHCONTF_FOLDERS | hidden, out var items) != 0 || items is null)
        {
            return [];
        }

        var children = new List<byte[]>();
        int next;
        try
        {
            if (stop?.Invoke() == true)
            {
                return null;
            }

            while ((next = items.Next(1, out var child, out _)) == 0)
            {
                try
                {
                    var item = new byte[Native.ILGetSize(child)];
                    Marshal.Copy(child, item, 0, item.Length);
                    children.Add(item);
                }
                finally
                {
                    Marshal.FreeCoTaskMem(child);
                }

                if (stop?.Invoke() == true)
                {
                    return null;
                }
            }
        }
        finally
        {
            // 열거자는 폴더를 연 채로 들고 있을 수 있다. GC를 기다리지 않고 놓는다.
            Marshal.ReleaseComObject(items);
        }

        if (complete && next != S_FALSE)
        {
            return [];
        }

        if (stop?.Invoke() == true)
        {
            return null;
        }

        // 비교 결과는 아래 16비트에 부호 있는 수로 온다. 실패한 비교를 순서로 읽으면 두 항목이 서로의 뒤가 되어 정렬이 예외를 낼 수 있다.
        children.Sort((a, b) => folder.CompareIDs(IntPtr.Zero, a, b) is var result and >= 0 ? (short)result : 0);

        var parent = idList.AsSpan(0, idList.Length - sizeof(ushort));
        var locations = new List<ShellLocation>(children.Count);
        foreach (var child in children)
        {
            if (stop?.Invoke() == true)
            {
                return null;
            }

            locations.Add(Location([.. parent, .. child]));
        }

        return locations;
    }

    // 구분 화살표의 메뉴에 넣을 하위 폴더를 UI 스레드 밖에서 읽는다. 검색 결과의 하위를 읽는 일은 범위 전체를 검색하는 일이라,
    // 큰 범위에서는 수십 초가 걸리고 그동안 창이 멈추면 윈도우가 응답 없는 앱으로 닫는다.
    // 같은 위치를 읽는 중이면 그것을 함께 기다린다. 결과 없는 큰 검색은 항목 하나를 기다리는 동안 멈출 수 없어, 닫았다 다시 열 때마다 읽으면 범위 전체를 훑는 스레드가 쌓인다.
    // 다 기다렸으면 돌려준 것을 놓는다. 기다리는 쪽이 없으면 읽기는 다음 확인에서 멈추고 null을 준다. 그 순간 함께 기다리게 된 쪽도 null을 받으니 다시 부른다.
    public static ChildrenWait WaitChildren(byte[] idList)
    {
        var key = Convert.ToBase64String(idList);
        lock (ReadingChildren)
        {
            // 끝났는데 아직 지워지지 않은 읽기는 쓰지 않는다. 멈춰 null을 준 읽기일 수 있다.
            if (ReadingChildren.TryGetValue(key, out var reading) && !reading.Task.IsCompleted)
            {
                reading.Waiting++;
            }
            else
            {
                reading = new ChildrenReading(idList);
                ReadingChildren[key] = reading;
                reading.Task.ContinueWith(
                    done =>
                    {
                        lock (ReadingChildren)
                        {
                            if (ReadingChildren.TryGetValue(key, out var current) && current.Task == done)
                            {
                                ReadingChildren.Remove(key);
                            }
                        }
                    },
                    TaskScheduler.Default);
            }

            return new ChildrenWait(reading.Task, () =>
            {
                lock (ReadingChildren)
                {
                    reading.Waiting--;
                }
            });
        }
    }

    // 끝나면 지운다. 끝난 목록(하위 폴더가 수만 개일 수 있음)을 붙들지 않는다.
    private static readonly Dictionary<string, ChildrenReading> ReadingChildren = new(StringComparer.Ordinal);

    private sealed class ChildrenReading
    {
        public ChildrenReading(byte[] idList)
        {
            // 읽기를 시작하기 전에 센다. 셸 스레드가 먼저 확인하면 아무도 기다리지 않는 것으로 보고 멈춘다.
            Waiting = 1;
            Task = OnShellThread<IReadOnlyList<ShellLocation>?>(() => Read(idList, named: false, complete: false, () => Waiting == 0), []);
        }

        public Task<IReadOnlyList<ShellLocation>?> Task { get; }

        // ReadingChildren을 잠그고 바꾼다. 셸 스레드는 잠그지 않고 읽기만 한다.
        public volatile int Waiting;
    }

    public sealed class ChildrenWait(Task<IReadOnlyList<ShellLocation>?> task, Action release) : IDisposable
    {
        private Action? _release = release;

        public Task<IReadOnlyList<ShellLocation>?> Task { get; } = task;

        public void Dispose() => Interlocked.Exchange(ref _release, null)?.Invoke();
    }

    // 홈과 갤러리는 뷰가 항목의 순서를 정한다. 탐색기도 두 곳에서 정렬을 끈다.
    public static bool SortsItself(byte[] idList) =>
        Native.NameOf(idList, Native.SIGDN_DESKTOPABSOLUTEPARSING) is { } name
        && (Home.Equals(name, StringComparison.OrdinalIgnoreCase) || Gallery.Equals(name, StringComparison.OrdinalIgnoreCase));

    // 기본 저장 위치가 있는 라이브러리인지다. 이름으로 먼저 가려, 탐색할 때마다 라이브러리로 열어 보지 않는다.
    public static bool IsSavingLibrary(byte[] idList) =>
        Native.NameOf(idList, Native.SIGDN_DESKTOPABSOLUTEPARSING)?.EndsWith(".library-ms", StringComparison.OrdinalIgnoreCase) == true
        && Native.HasLibrarySaveFolder(idList);

    // 파일 시스템 밖의 위치를 주소 칸에 보이는 글자다. FindAsync가 뿌리부터 이름으로 따라갈 수 있는 꼴이어야 한다. 단계에는 뿌리가 없다.
    public static string DisplayPath(IReadOnlyList<ShellLocation> steps) => string.Join('\\', steps.Select(step => step.Name));

    // 넣은 글자로 찾은 폴더다. 글자가 파일이면 그 파일이 든 폴더이고 IsFile이다. 파일을 어떻게 다룰지는 부른 쪽이 정한다.
    public sealed record Found(ShellLocation Folder, bool IsFile);

    // 주소 칸에 넣은 글자를 UI 스레드 밖에서 다듬어 찾는다. 다듬기도 네트워크 경로에 물을 수 있다(「~」가 든 짧은 이름을 긴 이름으로 풂).
    // 없는 네트워크 경로는 서버를 찾느라 푸는 데 몇 초에서 수십 초가 걸린다.
    public static Task<Found?> FindAsync(string typed) =>
        Shared(Finding, $"+{typed}", () => OnShellThread(() => TypedPath.Clean(typed) is { } text ? FindClean(text) : null, null));

    // 새 탭으로 열 글자(실행 인자, 다른 실행이 넘긴 경로)를 찾는다. 끊긴 드라이브·공유의 뿌리는 셸이 폴더로 풀어도 열 수 없어 없는 것으로 본다(탭을 열 때와 같다).
    // 이미 있는 탭을 옮기는 주소 칸은 그 뿌리로도 가게 두고 그 처리는 뷰(셸)에 맡긴다.
    // 다시 다듬지 않는다. 실행한 쪽에서 환경 변수를 이미 풀었고, 받는 프로세스의 환경 변수로 한 번 더 풀면 「%」가 든 실제 이름이 바뀐다.
    public static Task<Found?> FindNewTabAsync(string text) =>
        Shared(Finding, $"*{text}", () => OnShellThread(() => IsUnreachableRoot(text) ? null : FindClean(text), null));

    // 주소를 거듭 넣거나 다른 실행이 같은 경로를 거듭 넘겨도 응답 없는 위치의 조회 스레드가 쌓이지 않게 함께 쓴다.
    private static readonly Dictionary<string, Task<Found?>> Finding = new(StringComparer.Ordinal);

    private static Found? FindClean(string text)
    {
        // 셸이 파일로 푼 글자를 이름으로 다시 찾지는 않는다.
        if (Parse(text, out var isFolder) is { } idList)
        {
            return isFolder ? new(Location(idList), false) : Parent(idList) is { } parent ? new(Location(parent), true) : null;
        }

        return Walk(text, isStored: false) is { } named ? new(named, false) : null;
    }

    // 표시 이름을 이은 글자(DisplayPath)를 뿌리부터 이름으로 따라간다. 셸은 그 글자를 풀지 못한다.
    // 이름을 댄 것은 숨긴 폴더도 찾는다. 경로로 넣으면 셸이 그것도 풀어 준다.
    // 저장된 글자(isStored)는 대소문자까지 같은 이름만 받는다. 저장한 기기가 빠졌을 때 대소문자만 다른 기기로 열리지 않게 한다.
    private static ShellLocation? Walk(string text, bool isStored)
    {
        ShellLocation? found = null;
        var rest = text.TrimEnd('\\');
        while (rest.Length > 0)
        {
            // 가리키는 항목의 아래는 가리키는 폴더에서 찾는다. 그 PIDL에서 내려가면 「홈 › 이름 › 하위」라는 위치가 된다.
            var parent = found is null ? Root : Target(found);
            if (parent is null)
            {
                return null;
            }

            // 대소문자를 가리는 폴더에는 대소문자만 다른 이름이 함께 있을 수 있다.
            // 저장된 글자는 이름을 읽지 못한 형제가 있으면 정하지 않는다. 그것이 같은 이름의 다른 기기일 수 있다.
            var children = Children(parent, named: true, complete: isStored);
            if (isStored && children.Any(child => child.Name.Length == 0))
            {
                return null;
            }

            found = Named(children, rest, StringComparison.Ordinal, isStored) ?? (isStored ? null : Named(children, rest, StringComparison.OrdinalIgnoreCase, isStored));
            if (found is null)
            {
                return null;
            }

            rest = rest[found.Name.Length..];
            if (rest.Length > 0)
            {
                rest = rest[1..];
            }
        }

        return found;
    }

    // 남은 글자가 그 이름으로 시작하는 폴더다. 글자를 「\」에서 미리 자르지 않는다.
    // 연결한 네트워크 드라이브의 표시 이름에는 「\」가 들어 있다(「공유 (\\서버) (Z:)」).
    // 저장된 글자(unique)는 같은 이름의 형제(같은 이름의 휴대폰 두 대 등)가 있으면 없는 것으로 본다. 하나를 고르면 탭이 다른 기기로 열리고 탭 머리글에 놓은 파일이 그리로 간다.
    // 넣은 글자는 셸이 놓는 순서의 첫 항목이다. 확장자를 숨기면 폴더와 같은 이름의 압축 파일이 함께 있을 수 있고, 폴더가 앞에 온다.
    private static ShellLocation? Named(IReadOnlyList<ShellLocation> children, string rest, StringComparison comparison, bool unique)
    {
        var matches = children
            .Where(child => child.Name.Length > 0
                && rest.StartsWith(child.Name, comparison)
                && (rest.Length == child.Name.Length || rest[child.Name.Length] == '\\'))
            .ToList();
        if (matches.Count == 0)
        {
            return null;
        }

        var longest = matches.Max(child => child.Name.Length);
        var best = matches.Where(child => child.Name.Length == longest).ToList();
        return best.Count == 1 || !unique ? best[0] : null;
    }

    // 위치를 열 때 가는 폴더다. 가리키는 항목(PointsElsewhere)이면 가리키는 폴더이고, 그것을 찾지 못하면 null이다.
    // 열거나 그 아래를 찾을 때 부른다. 목록을 만들 때 부르면 끊긴 네트워크 폴더를 가리키는 항목 하나가 목록 전체를 붙잡는다.
    public static byte[]? Target(ShellLocation location)
    {
        if (!location.PointsElsewhere)
        {
            return location.IdList;
        }

        return Native.NameOf(location.IdList, Native.SIGDN_DESKTOPABSOLUTEPARSING) is { Length: > 0 } path
            && Parse(path, out var isFolder) is { } idList
            && isFolder
            ? idList
            : null;
    }

    // 셸이 푸는 이름(경로, 「::{…}」, 「shell:」)의 위치다. 풀지 못하면 null이다.
    // 파일의 경로도 풀린다. 뷰는 파일로는 가지 않고 실패도 알리지 않으므로, 갈 곳을 찾을 때는 폴더가 아니면 없는 것으로 다룬다.
    // 압축 파일은 폴더로 나오고 뷰도 그 안으로 간다.
    public static byte[]? Parse(string name, out bool isFolder) => Parse(name, out isFolder, out _);

    private static byte[]? Parse(string name, out bool isFolder, out int error)
    {
        isFolder = false;
        error = Native.SHParseDisplayName(name, IntPtr.Zero, out var pidl, Native.SFGAO_FOLDER, out var attributes);
        return error == 0 ? Take(pidl, attributes, out isFolder) : null;
    }

    // 디스크에 없는 폴더 경로의 위치다. 파일 시스템 바인드 데이터를 넘기면 셸은 디스크에 묻지 않고 경로 단계마다 폴더 항목을 만든다.
    private static byte[]? ParseAbsentFolder(string path)
    {
        if (Native.CreateBindCtx(0, out var bindCtx) != 0)
        {
            return null;
        }

        try
        {
            bindCtx.RegisterObjectParam("File System Bind Data", new FolderBindData());
            return Native.SHParseDisplayName(path, bindCtx, out var pidl, 0, out var attributes) == 0 ? Take(pidl, attributes, out _) : null;
        }
        finally
        {
            Marshal.ReleaseComObject(bindCtx);
        }
    }

    private static byte[]? Take(IntPtr pidl, uint attributes, out bool isFolder)
    {
        isFolder = false;
        if (pidl == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            isFolder = (attributes & Native.SFGAO_FOLDER) != 0;
            var idList = new byte[Native.ILGetSize(pidl)];
            Marshal.Copy(pidl, idList, 0, idList.Length);
            return idList;
        }
        finally
        {
            Marshal.FreeCoTaskMem(pidl);
        }
    }

    // 위치의 폴더 객체다. 묶을 수 없으면 null이다.
    internal static IShellFolder? FolderOf(byte[] idList)
    {
        if (Native.SHGetDesktopFolder(out var folder) != 0)
        {
            return null;
        }

        // 뿌리는 그 자신이 폴더 객체다. 빈 PIDL로는 묶이지 않는다.
        if (idList.Length <= sizeof(ushort))
        {
            return folder;
        }

        var iid = typeof(IShellFolder).GUID;
        return folder.BindToObject(idList, IntPtr.Zero, ref iid, out var bound) == 0 ? bound : null;
    }

    // 탭의 경로를 푼 결과다. 풀지 못했으면 IdList가 null이고 Error가 그 까닭(셸의 실패 코드)이다.
    public readonly record struct Resolution(byte[]? IdList, int Error);

    private const int S_FALSE = 1;
    private const int ERROR_PATH_NOT_FOUND = unchecked((int)0x80070003);
    private const int ERROR_NOT_READY = unchecked((int)0x80070015);
    private const int ERROR_BAD_NETPATH = unchecked((int)0x80070035);

    // 탭의 경로를 푼다. 없는 네트워크 경로나 드라이브는 푸는 데 수십 초가 걸려 UI 스레드 밖에서 한다.
    // exact이면 폴더가 없을 때 상위로 물러나지 않는다.
    public static Task<Resolution> ResolveAsync(string path, bool exact = false) =>
        Shared(
            Resolving,
            $"{(exact ? '=' : '~')}{path}",
            () => OnShellThread(() => Resolve(path, exact), new Resolution(null, FolderLookup.UnknownFailure)));

    // 대소문자까지 견준다. 표시 이름 경로는 대소문자만 다른 기기를 가리킬 수 있다.
    private static readonly Dictionary<string, Task<Resolution>> Resolving = new(StringComparer.Ordinal);

    private static readonly Dictionary<string, Task<bool>> Checking = new(StringComparer.Ordinal);

    // 폴더의 이름이 바뀌거나 지워졌다. 진행 중인 조회는 바뀌기 전의 디스크를 봤을 수 있어(있던 폴더가 없다고, 없던 폴더의 상위로) 뒤 조회가 함께 쓰지 않게 한다.
    // 진행 중인 조회는 그대로 끝나 이미 기다리는 쪽이 받는다. 끝난 작업은 자기 항목만 지운다(Shared).
    public static void ForgetRunning()
    {
        lock (Resolving)
        {
            Resolving.Clear();
        }

        lock (Checking)
        {
            Checking.Clear();
        }
    }

    // 같은 조회가 진행 중이면 그 작업을 함께 쓴다. 뷰를 해제했다 다시 만들거나 끌어 지날 때마다 응답 없는 위치의 조회 스레드가 쌓이지 않게 한다.
    // 끝나면 지운다. 끝난 결과는 그사이 바뀌었을 수 있어 다시 쓰지 않는다.
    private static Task<T> Shared<T>(Dictionary<string, Task<T>> running, string key, Func<Task<T>> start)
    {
        Task<T> task;
        lock (running)
        {
            // 끝났는데 아직 지워지지 않은 작업은 쓰지 않는다(지우는 일은 끝난 뒤 따로 돈다).
            if (running.TryGetValue(key, out var shared) && !shared.IsCompleted)
            {
                return shared;
            }

            task = start();
            running[key] = task;
        }

        task.ContinueWith(
            done =>
            {
                lock (running)
                {
                    if (running.TryGetValue(key, out var current) && current == done)
                    {
                        running.Remove(key);
                    }
                }
            },
            TaskScheduler.Default);
        return task;
    }

    // 셸의 이름 풀기는 STA에서 부른다. 셸 확장이 처리하는 이름(「::{…}」 등)도 있다.
    // 풀다 난 예외는 남기고 failed로 다룬다. 기다리는 쪽에서 다시 던지면 앱이 끝난다. 셸의 실패는 결과 코드로 와 여기까지 오지 않는다.
    private static Task<T> OnShellThread<T>(Func<T> work, T failed)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            T result;
            try
            {
                result = work();
            }
            catch (Exception exception)
            {
                ErrorLog.Write(exception, "셸 스레드");
                result = failed;
            }

            done.SetResult(result);
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    // exact가 아니면 폴더만 없을 때 남아 있는 가장 가까운 상위를 준다(FolderLookup).
    private static Resolution Resolve(string path, bool exact)
    {
        if (exact)
        {
            var (found, isFolder, error) = Probe(path);
            return found is not null && isFolder ? new(found, 0) : new(null, error);
        }

        var (idList, lookupError) = FolderLookup.Resolve(path, Probe);
        return new(idList, lookupError);

        static (byte[]? Found, bool IsFolder, int Error) Probe(string name)
        {
            var found = Parse(name, out var isFolder, out var parseError);

            // 표시 이름을 이은 글자(PathOf)는 이름으로 따라간다. 저장된 글자라 넣은 글자처럼 다듬지 않는다(FindAsync의 환경 변수 풀기).
            // 따라가지 못하면 셸의 실패 코드가 아니라 「없음」으로 알린다. 셸은 이 글자를 늘 풀지 못한다.
            // FolderLookup은 완전한 경로만 상위로 올라가므로 이 글자는 한 번만 따라간다.
            if (found is null && TabPath.IsDisplayPath(name))
            {
                return Walk(name, isStored: true) is { } named && Target(named) is { } target ? (target, true, 0) : (null, false, ERROR_PATH_NOT_FOUND);
            }

            // 끊긴 매핑 드라이브·공유 폴더의 뿌리는 연결 없이도 폴더로 풀릴 수 있다. 그리로 옮겨 저장하면 원래 경로를 잃으므로 실제로 열리는지 본다.
            // 열리지 않으면 그 까닭(권한 등)을 쓰되, 「없음」이면 더 올라가지 않도록 연결 문제로 본다. 서버(「\\서버」)는 공유 목록이라 셸에 맡긴다.
            if (found is not null && IsUnreachableRoot(name))
            {
                var rootError = Marshal.GetHRForLastWin32Error();
                var isShare = name.StartsWith(@"\\", StringComparison.Ordinal);
                return (null, false, FolderLookup.IsMissing(rootError) ? isShare ? ERROR_BAD_NETPATH : ERROR_NOT_READY : rootError);
            }

            return (found, isFolder, parseError);
        }
    }

    // 드라이브 뿌리나 「\\서버\공유」다.
    private static bool IsVolumeRoot(string name)
    {
        var trimmed = name.TrimEnd('\\');
        return Path.IsPathFullyQualified(name) && Path.GetPathRoot(name)?.TrimEnd('\\') == trimmed
            && (!name.StartsWith(@"\\", StringComparison.Ordinal) || trimmed.IndexOf('\\', 2) > 0);
    }

    // 열리지 않는 드라이브 뿌리나 공유다. 마지막 Win32 오류가 그 까닭이다.
    // 공유 폴더의 뿌리는 끝에 「\」를 붙여야 속성을 물을 수 있다. 붙이지 않으면 열리는 공유도 ERROR_BAD_NETPATH로 실패할 수 있다.
    private static bool IsUnreachableRoot(string name) => IsVolumeRoot(name) && GetFileAttributes(name.TrimEnd('\\') + '\\') == INVALID_FILE_ATTRIBUTES;

    private const uint INVALID_FILE_ATTRIBUTES = uint.MaxValue;

    [DllImport("kernel32.dll", EntryPoint = "GetFileAttributesW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFileAttributes(string name);

    // 탭의 경로로 적는 글자다. Resolve로 다시 풀린다. 이름이 없는 위치면 null이다.
    // 파싱 이름이 없거나 셸이 그것을 다시 풀지 못하면(휴대폰 안의 저장소·폴더) 표시 이름을 이은 글자(DisplayPath)를 준다.
    // 파일 시스템 경로는 언제나 풀리므로 「::」로 시작하는 이름만 다시 풀어 본다. 네트워크 경로를 풀면 서버에 묻는다. 다른 위치로 풀리면 그 이름으로 적지 않는다.
    // UI 스레드에서 불리고, 다시 풀 때 그 이름 공간의 셸 확장에 묻는다. 휴대폰 안의 이름은 곧바로 실패한다.
    // 이름을 읽지 못한 단계가 있으면 그 위치를 가리키지 못한다. 빈 이름이 든 글자는 다른 위치(마지막이 비면 상위 폴더)로 풀린다.
    public static string? PathOf(byte[] idList)
    {
        if (Native.NameOf(idList, Native.SIGDN_DESKTOPABSOLUTEPARSING) is { } path
            && !string.IsNullOrWhiteSpace(path)
            && (!path.StartsWith("::", StringComparison.Ordinal) || Parse(path, out _) is { } reparsed && Native.ILIsEqual(reparsed, idList)))
        {
            return path;
        }

        return NamedPath(idList);
    }

    // 지워지거나 이름이 바뀐 위치가 탭 경로로 적혔을 수 있는 글자들이다. 그 위치는 이미 없어 PathOf처럼 다시 풀어 볼 수 없다.
    // 파싱 이름과, 그것이 「::」로 시작하거나 없으면 표시 이름 경로다. 파일 시스템 경로는 표시 이름 경로로 적히지 않아 단계의 이름을 묻지 않는다.
    public static IEnumerable<string> FormerPaths(byte[] idList)
    {
        var path = Native.NameOf(idList, Native.SIGDN_DESKTOPABSOLUTEPARSING);
        var hasPath = !string.IsNullOrWhiteSpace(path);
        if (hasPath)
        {
            yield return path!;
        }

        if ((!hasPath || path!.StartsWith("::", StringComparison.Ordinal)) && NamedPath(idList) is { } named)
        {
            yield return named;
        }
    }

    // 위치가 아직 있는지 UI 스레드 밖에서 본다. 이름을 얻는 일도 끊긴 공유에서는 멈출 수 있어 셸 스레드에서 한다.
    // 파일 시스템 경로가 아닌 위치는 있다고 보고, 파일 시스템 경로는 탭 경로처럼 폴더로 풀릴 때만 있다(압축 파일 안 포함, 끊긴 드라이브 뿌리는 없음).
    // 서버 뿌리(\\서버)는 공유 목록이라 셸에 맡긴다. 이름은 탭 경로(PathOf)와 같이 고른다. 파싱 이름이 없거나 셸이 그것을 다시 풀지 못하는 위치
    // (끊긴 휴대폰 안 등)는 탭에 적는 표시 이름 경로가 같은 위치로 풀릴 때만 있다.
    public static Task<bool> ExistsAsync(byte[] idList) =>
        Shared(Checking, Convert.ToBase64String(idList), () => OnShellThread(
            () => Native.NameOf(idList, Native.SIGDN_DESKTOPABSOLUTEPARSING) is { } name && !string.IsNullOrWhiteSpace(name)
                && (!name.StartsWith("::", StringComparison.Ordinal) || Parse(name, out _) is { } reparsed && Native.ILIsEqual(reparsed, idList))
                ? !Path.IsPathFullyQualified(name)
                    || name.StartsWith(@"\\", StringComparison.Ordinal) && name.TrimEnd('\\').IndexOf('\\', 2) < 0
                    || Resolve(name, exact: true).IdList is not null
                : NamedPath(idList) is { } named && Resolve(named, exact: true).IdList is { } found && Native.ILIsEqual(found, idList),
            false));

    // 위치의 표시 이름 경로다. 이름을 읽지 못한 단계가 있으면 null이다.
    public static string? NamedPath(byte[] idList)
    {
        var steps = Steps(idList);
        return steps.All(step => step.Name.Length > 0) && DisplayPath(steps) is var named && TabPath.IsDisplayPath(named) ? named : null;
    }

    // idList가 ancestor이거나 그 아래이면 ancestor 다음부터의 항목(상대 PIDL)을 준다. 아니면 null이다.
    // 같은 위치라도 알린 곳마다 PIDL의 바이트가 다를 수 있어 셸에 묻고, 항목 수로 자른다.
    public static byte[]? Below(byte[] ancestor, byte[] idList)
    {
        if (!Native.ILIsEqual(ancestor, idList) && !Native.ILIsParent(ancestor, idList, false))
        {
            return null;
        }

        var start = 0;
        for (var at = 0; BitConverter.ToUInt16(ancestor, at) is var size and > 0; at += size)
        {
            start += BitConverter.ToUInt16(idList, start);
        }

        return idList[start..];
    }

    // 위치 아래에 상대 PIDL을 붙인 위치다.
    public static byte[] Join(byte[] idList, byte[] relative) => [.. idList[..^sizeof(ushort)], .. relative];

    // 저장된 검색의 결과 위치인지다. 앱이 검색 칸으로 만든 검색 폴더는 아니다(호스트가 따로 안다).
    public static bool IsSavedSearch(byte[] idList) =>
        Native.NameOf(idList, Native.SIGDN_DESKTOPABSOLUTEPARSING)?.EndsWith(".search-ms", StringComparison.OrdinalIgnoreCase) == true;

    // 파일 시스템 경로인 파싱 이름이다. 아니면 null이다.
    public static string? FileSystemPathOf(byte[] idList) =>
        Native.NameOf(idList, Native.SIGDN_DESKTOPABSOLUTEPARSING) is { } path && Path.IsPathFullyQualified(path) ? path : null;

    // 파싱 경로가 path인 idList를, 이름이 바뀐 폴더(fromPath → to) 아래에서 to 아래로 옮긴 위치다. idList의 끝 항목(fromPath 다음 경로 단계마다 하나)을 to에 붙인다.
    // 디스크에 묻지 않아야 이어진 이름 바꿈(처리할 때 to가 이미 없음)에서도 다음 알림을 옮긴 위치로 판정한다.
    // 검색 폴더가 낸 항목은 실제 폴더 아래에 붙지 않아, 그 항목의 상위 이름이 바뀌면 탭 경로를 옮긴 글자(TabPath.Rebase)를 셸에 풀어 얻는다.
    public static byte[]? Moved(byte[] idList, string path, string fromPath, byte[] to, string toPath)
    {
        if (TabPath.Rebase(path, fromPath, toPath, toPath) is not { } moved)
        {
            return null;
        }

        var depth = path[fromPath.TrimEnd('\\').Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries).Length;
        if (Tail(idList, depth) is { } tail && Join(to, tail) is var joined
            && moved.Equals(FileSystemPathOf(joined), StringComparison.OrdinalIgnoreCase))
        {
            return joined;
        }

        if (Parse(moved, out var isFolder, out var error) is { } parsed)
        {
            return isFolder ? parsed : null;
        }

        // 이어진 이름 바꿈으로 가운데 이름이 이미 없으면 끝 항목을 디스크에 묻지 않고 만들어 to에 붙인다. 다음 알림이 이 위치를 옮긴다.
        // 경로를 통째로 풀지 않고 to를 남겨야, 알려진 폴더(문서 등) 아래에서 다음 알림이 같은 이름 공간으로 준 옮긴 폴더와 비교된다.
        // 없는 것이 아닌 실패(끊긴 네트워크 등)는 그곳으로 가면 멈출 수 있어 따라가지 않는다.
        return FolderLookup.IsMissing(error) && ParseAbsentFolder(moved) is { } absent && Tail(absent, depth) is { } absentTail ? Join(to, absentTail) : null;
    }

    // 끝 count개 항목이다. 모자라면 null이다.
    private static byte[]? Tail(byte[] idList, int count)
    {
        var starts = new List<int>();
        for (var at = 0; BitConverter.ToUInt16(idList, at) is var size and > 0; at += size)
        {
            starts.Add(at);
        }

        return starts.Count < count ? null : count == 0 ? Root : idList[starts[^count]..];
    }

    // 바로 위의 위치다. 뿌리이면 null이다.
    public static byte[]? Parent(byte[] idList)
    {
        var last = -1;
        for (var at = 0; BitConverter.ToUInt16(idList, at) is var size and > 0; at += size)
        {
            last = at;
        }

        return last < 0 ? null : [.. idList[..last], 0, 0];
    }

    // 지워졌다고 알려진 폴더 대신 갈, 남아 있는 가장 가까운 상위다. 알림을 처리할 때 그 폴더가 다시 있으면(지운 뒤 곧바로 다시 만듦) null이다.
    // 파일 시스템 폴더가 아닌 위치(내 PC 등)는 있는 것으로 본다.
    public static byte[]? Remaining(byte[] removed)
    {
        var at = removed;
        while (Native.NameOf(at, Native.SIGDN_DESKTOPABSOLUTEPARSING) is { } path && Path.IsPathFullyQualified(path) && !Directory.Exists(path) && Parent(at) is { } parent)
        {
            at = parent;
        }

        return at == removed ? null : at;
    }

    // 위치를 새 탭으로 열 때의 탭 경로다. 갈 곳을 찾지 못했거나 경로가 없으면 null이다.
    // 가리키는 항목이 파일 시스템 경로를 가리키면 풀지 않고 그 글자를 쓴다. 끊긴 네트워크 경로는 푸는 데 수십 초가 걸리고, 탭을 열 때 UI 스레드 밖에서 풀린다.
    public static string? TabPathOf(ShellLocation location) =>
        location.PointsElsewhere && Native.NameOf(location.IdList, Native.SIGDN_DESKTOPABSOLUTEPARSING) is { } path && Path.IsPathFullyQualified(path)
            ? path
            : Target(location) is { } target ? PathOf(target) : null;

    public static ShellLocation Location(byte[] idList) =>
        new(Native.NameOf(idList, Native.SIGDN_NORMALDISPLAY) ?? "", idList, IsQuickAccessItem(idList) || IsUnderHome(idList));

    // 홈이 없는 이전 빌드에서는 찾지 못한 결과도 적어 둔다. 다시 찾게 하면 목록의 항목마다 셸에 묻는다.
    private static readonly Lazy<byte[]?> HomeIdList = new(() => Parse(Home, out _));

    // 홈 바로 아래의 항목(빠른 실행, 최근 항목)이다. 뷰에서 열면(탐색기도) 가리키는 곳으로 가는데, 그 PIDL로 가면 「홈 › 이름」이 된다.
    private static bool IsUnderHome(byte[] idList) => HomeIdList.Value is { } home && Native.ILIsParent(home, idList, true);

    // 셸의 위임 항목은 끝에 위임 표시와 그 항목을 내놓은 폴더의 CLSID를 단다.
    private static readonly Guid DelegateItem = new("5E591A74-DF96-48D3-8D67-1733BCEE28BA");
    private static readonly Guid QuickAccess = new("3936E9E4-D92C-4EEE-A85A-BC16D5EA0819");

    // 빠른 실행이 내놓은 항목(탐색 창의 고정 항목)이고 가리키는 곳이 파일 시스템 경로인지다. 그 PIDL로 가면 상위 단계가 없는 「이름」이 되고, 탐색기는 가리키는 폴더로 간다.
    // 경로가 아닌 이름(휴대폰 안 폴더 등)은 다시 풀지 못할 수 있어 PIDL 그대로 연다.
    // 바탕 화면 바로 아래에 놓여 경로 이름이 있어도 바탕 화면에 놓인 폴더, 알려진 폴더, 이름 공간 항목(iCloud Drive 등)은 아니다. 탐색기는 그것들을 PIDL 그대로 연다.
    // 위임 항목의 끝 모양은 공개된 형식이 아니다. 바뀌면 고정 항목이 상위 단계 없는 「이름」으로 열린다(멈추거나 실패하지는 않는다).
    private static bool IsQuickAccessItem(byte[] idList)
    {
        var last = -1;
        for (var at = 0; BitConverter.ToUInt16(idList, at) is var size and > 0; at += size)
        {
            last = at;
        }

        var end = last < 0 ? 0 : last + BitConverter.ToUInt16(idList, last);
        return end - last >= sizeof(ushort) + 32
            && new Guid(idList.AsSpan(end - 32, 16)) == DelegateItem && new Guid(idList.AsSpan(end - 16, 16)) == QuickAccess
            && FileSystemPathOf(idList) is not null;
    }
}

// 디스크에 없는 경로를 풀 때 셸에 넘기는 찾기 정보다(STR_FILE_SYS_BIND_DATA). 모든 경로 단계를 폴더로 알린다.
internal sealed class FolderBindData : IFileSystemBindData
{
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;

    public int SetFindData(ref Win32FindData data) => 0;

    public int GetFindData(out Win32FindData data)
    {
        data = new Win32FindData { FileAttributes = FILE_ATTRIBUTE_DIRECTORY, FileName = "", AlternateFileName = "" };
        return 0;
    }
}

[ComImport, Guid("01E18D10-4D8B-11d2-855D-006008059367"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IFileSystemBindData
{
    [PreserveSig]
    int SetFindData(ref Win32FindData data);

    [PreserveSig]
    int GetFindData(out Win32FindData data);
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct Win32FindData
{
    public uint FileAttributes;
    public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
    public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
    public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
    public uint FileSizeHigh;
    public uint FileSizeLow;
    public uint Reserved0;
    public uint Reserved1;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
    public string FileName;

    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
    public string AlternateFileName;
}
