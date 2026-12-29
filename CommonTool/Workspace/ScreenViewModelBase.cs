using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommonTool.ViewModels;
using Serilog;

namespace CommonTool.Workspace;

public abstract class ScreenViewModelBase : ViewModelBase, IAsyncDisposable, IDisposable
{
    private readonly object _operationsLock = new();
    private readonly HashSet<Task> _activeOperations = [];
    private int _disposeState;

    protected CancellationToken LifetimeToken { get; private set; } = CancellationToken.None;

    public bool IsDisposed => Volatile.Read(ref _disposeState) != 0;

    protected bool IsShuttingDownOrCancelled => LifetimeToken.IsCancellationRequested || IsDisposed;

    internal void AttachLifetimeToken(CancellationToken token)
    {
        LifetimeToken = token;
    }

    protected async Task RunTrackedOperationAsync(Func<CancellationToken, Task> operation)
    {
        ArgumentNullException.ThrowIfNull(operation);
        if (IsShuttingDownOrCancelled)
            return;

        var task = operation(LifetimeToken);
        lock (_operationsLock)
        {
            _activeOperations.Add(task);
        }

        try
        {
            await task;
        }
        finally
        {
            lock (_operationsLock)
            {
                _activeOperations.Remove(task);
            }
        }
    }

    public virtual Task InitializeAsync(ScreenOpenContext context, CancellationToken cancellationToken)
        => Task.CompletedTask;

    public virtual async Task ShutdownAsync()
    {
        while (true)
        {
            Task[] snapshot;
            lock (_operationsLock)
            {
                if (_activeOperations.Count == 0)
                    return;
                snapshot = _activeOperations.ToArray();
            }

            foreach (var task in snapshot)
            {
                try
                {
                    await task;
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    Log.Warning(ex, "In-flight screen operation faulted during shutdown.");
                }
            }
        }
    }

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
