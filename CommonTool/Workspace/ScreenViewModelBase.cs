using System;
using System.Threading;
using System.Threading.Tasks;
using CommonTool.ViewModels;

namespace CommonTool.Workspace;

public abstract class ScreenViewModelBase : ViewModelBase, IAsyncDisposable, IDisposable
{
    private int _disposeState;

    protected CancellationToken LifetimeToken { get; private set; } = CancellationToken.None;

    public bool IsDisposed => Volatile.Read(ref _disposeState) != 0;

    internal void AttachLifetimeToken(CancellationToken token)
    {
        LifetimeToken = token;
    }

    public virtual Task InitializeAsync(ScreenOpenContext context, CancellationToken cancellationToken)
        => Task.CompletedTask;

    public virtual Task ShutdownAsync()
        => Task.CompletedTask;

    protected virtual ValueTask DisposeAsyncCore()
    {
        DisposeManaged();
        return ValueTask.CompletedTask;
    }

    protected virtual void DisposeManaged()
    {
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) != 0)
            return;

        await DisposeAsyncCore();
        GC.SuppressFinalize(this);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeState, 1) != 0)
            return;

        DisposeManaged();
        GC.SuppressFinalize(this);
    }
}
