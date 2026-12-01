using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using WtExplorer.Core;

namespace WtExplorer;

// 한 세션 폴더는 한 프로세스만 쓴다(SessionLock). 뒤에 뜬 실행은 경로를 앞의 프로세스에 넘기고 끝난다.
// 파이프 이름과 주고받는 형식은 InstanceProtocol이 정한다.
internal sealed class SingleInstance : IDisposable
{
    public enum Outcome
    {
        // 이 프로세스가 세션 폴더를 맡았다.
        Owned,

        // 앞의 프로세스가 경로를 받았다.
        Forwarded,

        // 앞의 프로세스가 있는데 받지 못했다(응답 없음, 다른 권한·로그온 세션, 다른 표기의 같은 폴더).
        Refused,

        // 잠금을 열 수 없다(폴더를 만들 수 없음, 권한 없음). 그 실행은 저장하지 않는다.
        Unavailable,
    }

    // 앞의 프로세스가 끝나는 중이면 마지막 저장 뒤 잠금을 놓을 때까지 기다려 이어받는다.
    private static readonly TimeSpan ClaimTimeout = TimeSpan.FromSeconds(10);

    // 지워지는 중인 잠금 파일의 거부는 잠깐이다. 이보다 길게 이어지면 권한이 없는 것이다.
    private static readonly TimeSpan DenialGrace = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(1);

    private readonly SessionLock _lock;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _stop = new();
    private Task? _serving;

    private SingleInstance(SessionLock sessionLock, string pipeName)
    {
        _lock = sessionLock;
        _pipeName = pipeName;
    }

    // 파이프 이름은 표기로 정하므로 연결 지점처럼 표기가 다른 같은 폴더의 실행은 넘기지 못하고 Refused가 된다. 그래도 함께 쓰지는 않는다.
    public static SingleInstance? Claim(string sessionDirectory, IReadOnlyList<string> paths, out Outcome outcome)
    {
        var name = InstanceProtocol.PipeName(sessionDirectory, WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName);
        var deadline = DateTime.UtcNow + ClaimTimeout;
        DateTime? deniedSince = null;
        while (true)
        {
            SessionLock? sessionLock;
            try
            {
                sessionLock = SessionLock.Acquire(sessionDirectory);
                deniedSince = null;
            }
            catch (UnauthorizedAccessException) when (DateTime.UtcNow - (deniedSince ??= DateTime.UtcNow) < DenialGrace)
            {
                Thread.Sleep(100);
                continue;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                outcome = Outcome.Unavailable;
                return null;
            }

            if (sessionLock is not null)
            {
                outcome = Outcome.Owned;
                return new SingleInstance(sessionLock, name);
            }

            var forwarded = Forward(name, paths, deadline);
            if (forwarded is not null || DateTime.UtcNow >= deadline)
            {
                outcome = forwarded == true ? Outcome.Forwarded : Outcome.Refused;
                return null;
            }

            Thread.Sleep(200);
        }
    }

    // 받았으면 true, 받지 않겠다고 했거나 다시 해도 안 될 실패이면 false, 아직 받을 수 없으면(앞의 프로세스가 뜨는 중이거나 끝나는 중) null이다.
    private static bool? Forward(string name, IReadOnlyList<string> paths, DateTime deadline) =>
        Task.Run(async () =>
        {
            using var time = new CancellationTokenSource(Remaining(deadline));
            try
            {
                await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                // 앞의 프로세스가 받기를 멈췄으면(창이 닫힘) 연결을 오래 기다리지 않고 잠금을 다시 본다.
                using (var connect = CancellationTokenSource.CreateLinkedTokenSource(time.Token))
                {
                    connect.CancelAfter(TimeSpan.FromSeconds(1));
                    await client.ConnectAsync(connect.Token);
                }

                // 사용자가 방금 실행한 이 프로세스는 창을 앞으로 가져올 수 있다. 그 권한을 앞의 프로세스에 넘긴다.
                if (GetNamedPipeServerProcessId(client.SafePipeHandle, out var server))
                {
                    AllowSetForegroundWindow(server);
                }

                await client.WriteAsync(InstanceProtocol.Frame(paths), time.Token);

                var answer = new byte[1];
                return await client.ReadAsync(answer, time.Token) != 1 ? null
                    : answer[0] switch { InstanceProtocol.Accepted => true, InstanceProtocol.Declined => false, _ => (bool?)null };
            }
            catch (UnauthorizedAccessException)
            {
                // 앞의 프로세스가 다른 권한(관리자)으로 떴다. 기다려도 넘길 수 없다.
                return false;
            }
            catch (Exception e) when (e is OperationCanceledException or TimeoutException or IOException)
            {
                return null;
            }
        }).GetAwaiter().GetResult();

    private static TimeSpan Remaining(DateTime deadline) => deadline - DateTime.UtcNow is var left && left > TimeSpan.Zero ? left : TimeSpan.Zero;

    // 넘겨받은 경로를 received로 건넨다. received는 받는 스레드에서 불리므로 UI 스레드에 맡기기만 해야 한다.
    // 받았다는 답은 맡긴 즉시 한다. UI 처리를 기다리면 그 사이 보낸 쪽이 시간을 넘겨 같은 경로를 다시 보낸다.
    // 받기 작업은 끝까지 쥐고 있어 관찰되지 않은 작업으로도 알려지지 않는다. 예기치 못한 예외는 여기서 남긴다.
    public void Listen(Action<IReadOnlyList<string>> received) => _serving = Task.Run(async () =>
    {
        try
        {
            await Serve(received, _stop.Token);
        }
        catch (Exception exception)
        {
            ErrorLog.Write(exception, "경로 받기");
        }
    });

    private async Task Serve(Action<IReadOnlyList<string>> received, CancellationToken stop)
    {
        // 앞서 이 세션 폴더를 맡았던 프로세스의 파이프가 아직 닫히는 중일 수 있다.
        var attempts = 0;
        while (!stop.IsCancellationRequested)
        {
            NamedPipeServerStream server;
            try
            {
                server = new NamedPipeServerStream(
                    _pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                attempts = 0;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // 다른 프로세스가 이 이름을 계속 차지하고 있으면 받지 않는다.
                if (++attempts > 10)
                {
                    return;
                }

                try
                {
                    await Task.Delay(200, stop);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                continue;
            }

            await using (server)
            {
                try
                {
                    await server.WaitForConnectionAsync(stop);

                    // 연결만 하고 보내지 않는 프로세스가 뒤의 실행을 막지 않게 읽는 시간을 둔다.
                    using var time = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    time.CancelAfter(ReadTimeout);
                    var header = new byte[InstanceProtocol.HeaderBytes];
                    await server.ReadExactlyAsync(header, time.Token);
                    if (InstanceProtocol.MessageLength(header) is not { } length)
                    {
                        continue;
                    }

                    var message = new byte[length];
                    await server.ReadExactlyAsync(message, time.Token);
                    if (InstanceProtocol.Paths(message) is not { } paths)
                    {
                        continue;
                    }

                    // 다른 로그온 세션의 실행에는 이 창을 보일 수 없다. 거절해 그쪽에서 알리게 한다.
                    var answer = !GetNamedPipeClientSessionId(server.SafePipeHandle, out var session) || session != (uint)Process.GetCurrentProcess().SessionId ? InstanceProtocol.Declined
                        : stop.IsCancellationRequested ? InstanceProtocol.NotYet
                        : InstanceProtocol.Accepted;
                    if (answer == InstanceProtocol.Accepted)
                    {
                        received(paths);
                    }

                    // 받기를 멈춘 뒤에도 답은 쓴다. 멈춤에 묶인 시간으로 쓰면 「아직」을 보내지 못한다.
                    using var reply = new CancellationTokenSource(ReplyTimeout);
                    await server.WriteAsync(new[] { answer }, reply.Token);
                }
                catch (Exception e) when (e is OperationCanceledException or IOException)
                {
                    // 읽는 시간이 지났거나 연결이 끊겼으면 다음 연결을 받는다. 멈추라고 했으면 루프 조건에서 끝난다.
                }
            }
        }
    }

    // 창이 닫히면 더 받지 않는다. 그 뒤에 뜬 실행은 마지막 저장이 끝나고 잠금을 놓을 때 이어받는다.
    public void StopListening() => _stop.Cancel();

    // 마지막 저장 뒤에 부른다. 파이프를 닫은 뒤에 잠금을 놓아야 이어받은 프로세스가 같은 이름의 파이프를 만들 수 있다.
    // 멈춘 뒤 받기 작업에 남는 일은 답 쓰기(ReplyTimeout)뿐이라 그보다 넉넉히 기다린다.
    public void Dispose()
    {
        _stop.Cancel();
        _serving?.Wait(ReplyTimeout * 3);
        _lock.Dispose();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeServerProcessId(SafeHandle pipe, out uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNamedPipeClientSessionId(SafeHandle pipe, out uint sessionId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(uint processId);
}
