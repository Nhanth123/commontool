using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;

namespace CommonTool.Workspace;

public sealed partial class ScreenTabSession : ObservableObject
{
    private readonly object _closeLock = new();
    private int _state = (int)TabSessionState.Opening;
    private Task? _closeTask;

    [ObservableProperty]
    private bool _isActive;

    internal ScreenTabSession(
        Guid sessionId,
        string screenKey,
        string commandText,
        string baseTitle,
        string title,
        ScreenDescriptor descriptor,
        ScreenViewModelBase viewModel,
        AsyncServiceScope scope,
        CancellationTokenSource lifetimeCts)
    {
        SessionId = sessionId;
        ScreenKey = screenKey;
        CommandText = commandText;
        BaseTitle = baseTitle;
        Title = title;
        Descriptor = descriptor;
        ViewModel = viewModel;
        Scope = scope;
        LifetimeCts = lifetimeCts;
    }

    public Guid SessionId { get; }

    public string ScreenKey { get; }

    public string CommandText { get; }

    public string BaseTitle { get; }

    public string Title { get; }

    public ScreenDescriptor Descriptor { get; }

    public ScreenViewModelBase ViewModel { get; }

    public TabSessionState State => (TabSessionState)Volatile.Read(ref _state);

    internal AsyncServiceScope Scope { get; }

    internal CancellationTokenSource LifetimeCts { get; }

    internal void MarkOpen()
    {
        if (Interlocked.CompareExchange(ref _state, (int)TabSessionState.Open, (int)TabSessionState.Opening) == (int)TabSessionState.Opening)
        {
            OnPropertyChanged(nameof(State));
        }
    }

    internal Task CloseOnceAsync(Func<Task> closeAction)
    {
        TaskCompletionSource tcs;
        lock (_closeLock)
        {
            if (_closeTask is not null)
                return _closeTask;

            var previous = (TabSessionState)Interlocked.Exchange(ref _state, (int)TabSessionState.Closing);
            if (previous == TabSessionState.Closed)
            {
                Interlocked.Exchange(ref _state, (int)TabSessionState.Closed);
                return Task.CompletedTask;
            }

            tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _closeTask = tcs.Task;
        }

        OnPropertyChanged(nameof(State));
        return ExecuteCloseAsync(closeAction, tcs);
    }

    private static async Task ExecuteCloseAsync(Func<Task> closeAction, TaskCompletionSource tcs)
    {
        try
        {
            await closeAction();
            tcs.TrySetResult();
        }
        catch (Exception ex)
        {
            tcs.TrySetException(ex);
            throw;
        }
    }

    internal void MarkClosed()
    {
        Interlocked.Exchange(ref _state, (int)TabSessionState.Closed);
        IsActive = false;
        OnPropertyChanged(nameof(State));
    }
}
