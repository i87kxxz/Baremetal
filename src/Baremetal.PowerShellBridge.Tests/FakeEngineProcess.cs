using System.Diagnostics;
using System.Text;

namespace Baremetal.PowerShellBridge.Tests;

/// <summary>In-memory <see cref="IEngineProcess"/> for unit tests.</summary>
internal sealed class FakeEngineProcess : IEngineProcess
{
    private readonly TaskCompletionSource _exit = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _exitCode;
    private int _killCount;

    public FakeEngineProcess(Stream stdout)
    {
        StandardOutput = new StreamReader(
            stdout,
            Encoding.UTF8,
            detectEncodingFromByteOrderMarks: true,
            bufferSize: 1024,
            leaveOpen: true);
    }

    public static FakeEngineProcess FromLines(params string[] lines)
    {
        var text = string.Join("\n", lines);
        if (lines.Length > 0)
        {
            text += "\n";
        }

        var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
        return new FakeEngineProcess(stream);
    }

    public StreamReader StandardOutput { get; }

    public bool HasExited { get; private set; }

    public int ExitCode =>
        HasExited
            ? _exitCode
            : throw new InvalidOperationException("Process has not exited.");

    public int KillCount => Volatile.Read(ref _killCount);

    public void Complete(int exitCode = 0)
    {
        _exitCode = exitCode;
        HasExited = true;
        _exit.TrySetResult();
    }

    public Task WaitForExitAsync(CancellationToken cancellationToken = default)
    {
        if (HasExited)
        {
            return Task.CompletedTask;
        }

        return _exit.Task.WaitAsync(cancellationToken);
    }

    public void Kill(bool entireProcessTree = true)
    {
        Interlocked.Increment(ref _killCount);
        _exitCode = -1;
        HasExited = true;
        _exit.TrySetResult();
    }

    public void Dispose() => StandardOutput.Dispose();
}

/// <summary>Factory that returns a preconfigured fake process and records start info.</summary>
internal sealed class FakeEngineProcessFactory : IEngineProcessFactory
{
    private readonly Func<ProcessStartInfo, IEngineProcess> _factory;

    public FakeEngineProcessFactory(Func<ProcessStartInfo, IEngineProcess> factory)
    {
        _factory = factory;
    }

    public ProcessStartInfo? LastStartInfo { get; private set; }

    public IEngineProcess Start(ProcessStartInfo startInfo)
    {
        LastStartInfo = startInfo;
        return _factory(startInfo);
    }
}

/// <summary>
/// Readable stream that blocks on the first read until released or cancelled,
/// so cancellation can be exercised while the runner is waiting on stdout.
/// </summary>
internal sealed class BlockingStdoutStream : Stream
{
    private readonly TaskCompletionSource _blocked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _released;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public bool WaitUntilBlocked(TimeSpan timeout) => _blocked.Task.Wait(timeout);

    public void Unblock()
    {
        if (Interlocked.Exchange(ref _released, 1) == 0)
        {
            _release.TrySetResult();
        }
    }

    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        _blocked.TrySetResult();
        await _release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        return 0;
    }

    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
        new(ReadAsyncCore(cancellationToken));

    private async Task<int> ReadAsyncCore(CancellationToken cancellationToken)
    {
        _blocked.TrySetResult();
        await _release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        return 0;
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        _blocked.TrySetResult();
        _release.Task.GetAwaiter().GetResult();
        return 0;
    }

    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        Unblock();
        base.Dispose(disposing);
    }
}
