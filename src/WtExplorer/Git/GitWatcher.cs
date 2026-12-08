using System.ComponentModel;
using System.IO;
using System.Windows.Threading;
using WtExplorer.Core;

namespace WtExplorer.Git;

internal sealed class GitWatcher : IDisposable
{
    // 저장 한 번에도 알림이 여러 번 오므로(임시 파일·이름 바꾸기) 첫 알림 뒤 조금 기다려 몰아서 한 번 알린다.
    private static readonly TimeSpan Delay = TimeSpan.FromSeconds(1);

    // 응답하지 않는 네트워크 폴더에서 감시를 여는 동안 목록 읽기(F5 포함)가 막히지 않게 한다.
    private static readonly TimeSpan OpenLimit = TimeSpan.FromSeconds(5);

    // 기본 크기는 빌드처럼 한꺼번에 많이 바뀔 때 넘쳐 알림을 잃는다. 넘치면 바뀐 것으로 본다.
    private const int BufferSize = 64 * 1024;

    // 네트워크 폴더에서 알림이 넘치면 넘침 대신 이 오류로 온다.
    private const int ErrorNotifyEnumDir = 1022;

    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _delay;
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly Task _opened;
    private volatile bool _isDisposed;
    private int _isScheduled;
    private volatile bool _isBroken;
    private bool _isOpenTimedOut;

    public GitWatcher(GitRepository repository, Action changed)
    {
        Repository = repository;
        _delay = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = Delay };
        _delay.Tick += (_, _) =>
        {
            _delay.Stop();
            Volatile.Write(ref _isScheduled, 0);
            changed();
        };

        // 감시를 여는 파일 확인이 네트워크 폴더에서 멈출 수 있어 UI 스레드에서 열지 않는다.
        _opened = Task.Run(() =>
        {
            Watch(repository.Root, null, includesSubdirectories: true);
            WatchFile(repository.IndexPath);
            WatchFile(repository.HeadLogPath);
        });
    }

    public GitRepository Repository { get; }


    // 열지 못했거나 오류로 멈춘 감시는 더 알리지 않는다. 넘친 알림은 감시가 이어져 멈춘 것으로 보지 않는다.
    public bool IsBroken => _isBroken;

    // 감시를 연 뒤에 읽어야 읽은 뒤 감시가 열리기 전에 바뀐 것을 놓치지 않는다. 열기가 제한 시간을 넘기면 그 뒤로는 기다리지 않고 감시 없이 읽는다.
    public async Task WaitOpenedAsync(CancellationToken token)
    {
        if (_isOpenTimedOut)
        {
            return;
        }

        try
        {
            await _opened.WaitAsync(OpenLimit, token);
        }
        catch (TimeoutException)
        {
            // 기다리지 않고 읽은 목록 뒤 감시가 열리기 전에 바뀐 것을 놓치지 않게, 늦게라도 열리면 한 번 다시 읽는다.
            _isOpenTimedOut = true;
            // 열지 못했으면 예약하지 않는다. 예약하면 다시 읽으며 다시 열고 또 늦게 실패하는 것이 끝없이 돈다.
            _ = _opened.ContinueWith(_ =>
            {
                if (!_isBroken)
                {
                    Schedule();
                }
            }, TaskScheduler.Default);
        }
    }

    public void Dispose()
    {
        _delay.Stop();
        FileSystemWatcher[] watchers;
        lock (_watchers)
        {
            _isDisposed = true;
            watchers = [.. _watchers];
            _watchers.Clear();
        }

        // 감시를 닫는 것도 네트워크 폴더에서 멈출 수 있다.
        Task.Run(() =>
        {
            foreach (var watcher in watchers)
            {
                watcher.Dispose();
            }
        });
    }

    // HEAD 기록 폴더는 첫 커밋 전에는 없다. 없으면 그 위 폴더 아래에서 같은 이름을 찾아 생긴 뒤의 HEAD 이동도 따라간다.
    private void WatchFile(string path)
    {
        if (Path.GetDirectoryName(path) is not { } directory)
        {
            return;
        }

        var exists = Directory.Exists(directory);
        Watch(exists ? directory : Path.GetDirectoryName(directory), path, includesSubdirectories: !exists);
    }

    // 감시는 보조 수단이라 열지 못하면 건너뛴다(감시를 받지 않는 드라이브 등). 다른 앱에서 돌아올 때와 새로 고침이 메운다.
    private void Watch(string? directory, string? file, bool includesSubdirectories)
    {
        // 여는 도중 놓은 감시는 남은 곳을 열지 않는다. 떠난 저장소(꺼내려는 드라이브)의 핸들을 다시 잡지 않게 한다.
        if (directory is null || _isDisposed)
        {
            return;
        }

        var isWorkTree = file is null;
        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(directory) { IncludeSubdirectories = includesSubdirectories, InternalBufferSize = BufferSize };
            if (file is not null)
            {
                watcher.Filter = Path.GetFileName(file);
            }

            // 위 폴더 아래에서 찾을 때는 이름만 같은 다른 파일(refs 아래의 HEAD 등)도 걸린다.
            bool IsFile(string path) => string.Equals(path, file, StringComparison.OrdinalIgnoreCase);
            FileSystemEventHandler handler = isWorkTree ? OnWorkTreeChanged : (_, e) =>
            {
                if (IsFile(e.FullPath))
                {
                    Schedule();
                }
            };
            watcher.Changed += handler;
            watcher.Created += handler;
            watcher.Deleted += handler;
            watcher.Renamed += (_, e) =>
            {
                if (isWorkTree ? !IsInGitFolder(e.Name) || !IsInGitFolder(e.OldName) : IsFile(e.FullPath) || IsFile(e.OldFullPath))
                {
                    Schedule();
                }
            };
            // 알림을 잃은 오류만 바뀐 것으로 본다. 그 밖의 오류로 멈춘 감시까지 바뀐 것으로 보면, 알림을 받지 못하는 드라이브는 열자마자 멈춰 다시 읽고 다시 여는 것이 끝없이 돈다.
            watcher.Error += (_, e) =>
            {
                var exception = e.GetException();
                if (exception is not InternalBufferOverflowException)
                {
                    _isBroken = true;
                }

                if (exception is InternalBufferOverflowException or Win32Exception { NativeErrorCode: ErrorNotifyEnumDir })
                {
                    Schedule();
                }
            };
            watcher.EnableRaisingEvents = true;
        }
        catch (Exception)
        {
            _isBroken = true;
            watcher?.Dispose();
            return;
        }

        lock (_watchers)
        {
            if (_isDisposed)
            {
                watcher.Dispose();
                return;
            }

            _watchers.Add(watcher);
        }
    }

    // git 폴더 안은 index와 HEAD 기록만 따로 본다. 나머지(객체·잠금 파일·fsmonitor 기록)는 목록을 바꾸지 않으면서 자주 바뀐다.
    // worktree·서브모듈의 `.git`은 git 폴더를 가리키는 파일이라 그 자체가 바뀌면 저장소가 바뀐다.
    private void OnWorkTreeChanged(object sender, FileSystemEventArgs e)
    {
        if (!IsInGitFolder(e.Name) || e.Name!.Length == ".git".Length && !Directory.Exists(e.FullPath))
        {
            Schedule();
        }
    }

    private static bool IsInGitFolder(string? name) =>
        name is not null && (name.Equals(".git", StringComparison.OrdinalIgnoreCase) || name.StartsWith(@".git\", StringComparison.OrdinalIgnoreCase));

    // 빌드처럼 알림이 쏟아질 때 알림마다 UI 스레드에 일을 올리면 입력과 그리기가 밀린다. 몰아 읽기를 기다리는 동안 한 번만 올린다.
    private void Schedule()
    {
        if (Interlocked.Exchange(ref _isScheduled, 1) == 0)
        {
            _dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                if (!_isDisposed)
                {
                    _delay.Start();
                }
            });
        }
    }
}
