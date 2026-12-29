using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Serilog;

namespace CommonTool.Workspace;

public sealed partial class WorkspaceTabManager : ObservableObject, IWorkspaceTabManager
{
    private readonly IScreenRegistry _screenRegistry;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ObservableCollection<ScreenTabSession> _openTabs = [];

    [ObservableProperty]
    private ScreenTabSession? _activeTab;

    public WorkspaceTabManager(IScreenRegistry screenRegistry, IServiceScopeFactory scopeFactory)
    {
        _screenRegistry = screenRegistry ?? throw new ArgumentNullException(nameof(screenRegistry));
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        OpenTabs = new ReadOnlyObservableCollection<ScreenTabSession>(_openTabs);
    }

    public ReadOnlyObservableCollection<ScreenTabSession> OpenTabs { get; }

    partial void OnActiveTabChanged(ScreenTabSession? oldValue, ScreenTabSession? newValue)
    {
        if (oldValue is not null)
            oldValue.IsActive = false;

        if (newValue is not null)
            newValue.IsActive = true;
    }

    public async Task<TabOpenResult> OpenScreenAsync(
        string screenKey,
        string commandText,
        string? displayTitle = null,
        CancellationToken cancellationToken = default)
    {
        if (!_screenRegistry.TryGet(screenKey, out var descriptor) || descriptor is null)
        {
            return new TabOpenResult(false, null, $"Screen '{screenKey}' is not registered.");
        }

        var scope = _scopeFactory.CreateAsyncScope();
        var lifetimeCts = new CancellationTokenSource();
        ScreenViewModelBase? viewModel = null;

        try
        {
            var resolved = scope.ServiceProvider.GetRequiredService(descriptor.ViewModelType);
            if (resolved is not ScreenViewModelBase screenVm)
            {
                throw new InvalidOperationException(
                    $"Screen '{descriptor.ScreenKey}' ViewModel '{descriptor.ViewModelType.Name}' must inherit from {nameof(ScreenViewModelBase)}.");
            }

            viewModel = screenVm;
            viewModel.AttachLifetimeToken(lifetimeCts.Token);

            var sessionId = Guid.NewGuid();
            var baseTitle = string.IsNullOrWhiteSpace(displayTitle)
                ? descriptor.DefaultTitle
                : displayTitle.Trim();
            var uniqueTitle = AllocateUniqueTitle(baseTitle);
            var effectiveCommand = string.IsNullOrWhiteSpace(commandText)
                ? descriptor.ScreenKey
                : commandText.Trim();

            var context = new ScreenOpenContext(sessionId, descriptor.ScreenKey, effectiveCommand, uniqueTitle);

            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(lifetimeCts.Token, cancellationToken);
            await viewModel.InitializeAsync(context, linkedCts.Token);

            // Re-check uniqueness in case another tab opened while InitializeAsync awaited.
            var finalTitle = AllocateUniqueTitle(baseTitle);
            var session = new ScreenTabSession(
                sessionId,
                descriptor.ScreenKey,
                effectiveCommand,
                baseTitle,
                finalTitle,
                descriptor,
                viewModel,
                scope,
                lifetimeCts);

            session.MarkOpen();
            _openTabs.Add(session);
            ActiveTab = session;

            Log.Information("Opened tab session {SessionId} for screen {ScreenKey} ({Title})", session.SessionId, session.ScreenKey, session.Title);
            return new TabOpenResult(true, session, null);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Failed to open screen {ScreenKey} via command {CommandText}", descriptor.ScreenKey, commandText);

            await CleanupFailedOpenAsync(viewModel, scope, lifetimeCts);

            var label = string.IsNullOrWhiteSpace(commandText) ? descriptor.ScreenKey : commandText.Trim();
            return new TabOpenResult(false, null, $"Failed to open '{label}': {ex.Message}");
        }
    }

    public Task CloseTabAsync(ScreenTabSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return session.CloseOnceAsync(() => CloseSessionCoreAsync(session));
    }

    public async Task ShutdownAllAsync()
    {
        var snapshot = _openTabs.ToArray();
        ActiveTab = null;

        foreach (var session in snapshot)
        {
            try
            {
                await CloseTabAsync(session);
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Unexpected error shutting down tab session {SessionId}", session.SessionId);
            }
        }
    }

    private async Task CloseSessionCoreAsync(ScreenTabSession session)
    {
        try
        {
            try
            {
                session.LifetimeCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error in cancellation callback while closing tab session {SessionId}", session.SessionId);
            }

            RemoveFromOpenTabs(session);

            try
            {
                await session.ViewModel.ShutdownAsync();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error during ShutdownAsync for tab session {SessionId}", session.SessionId);
            }
        }
        finally
        {
            RemoveFromOpenTabs(session);

            try
            {
                await session.ViewModel.DisposeAsync();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error disposing ViewModel for tab session {SessionId}", session.SessionId);
            }

            try
            {
                await session.Scope.DisposeAsync();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error disposing DI scope for tab session {SessionId}", session.SessionId);
            }

            session.LifetimeCts.Dispose();
            session.MarkClosed();
            Log.Information("Closed and disposed tab session {SessionId} ({ScreenKey})", session.SessionId, session.ScreenKey);
        }
    }

    private void RemoveFromOpenTabs(ScreenTabSession session)
    {
        var index = _openTabs.IndexOf(session);
        if (index >= 0)
        {
            if (ReferenceEquals(ActiveTab, session))
            {
                ScreenTabSession? nextActive = null;
                if (index > 0)
                    nextActive = _openTabs[index - 1];
                else if (_openTabs.Count > 1)
                    nextActive = _openTabs[1];

                ActiveTab = nextActive;
            }

            _openTabs.RemoveAt(index);
        }
        else if (ReferenceEquals(ActiveTab, session))
        {
            ActiveTab = _openTabs.LastOrDefault();
        }
    }

    private static async Task CleanupFailedOpenAsync(
        ScreenViewModelBase? viewModel,
        AsyncServiceScope scope,
        CancellationTokenSource lifetimeCts)
    {
        try
        {
            lifetimeCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        if (viewModel is not null)
        {
            try
            {
                await viewModel.DisposeAsync();
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Error disposing ViewModel after failed screen open");
            }
        }

        try
        {
            await scope.DisposeAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error disposing DI scope after failed screen open");
        }

        lifetimeCts.Dispose();
    }

    private string AllocateUniqueTitle(string baseTitle)
    {
        var usedTitles = new HashSet<string>(_openTabs.Select(t => t.Title), StringComparer.OrdinalIgnoreCase);
        if (!usedTitles.Contains(baseTitle))
            return baseTitle;

        int suffix = 2;
        while (true)
        {
            var candidate = $"{baseTitle} ({suffix})";
            if (!usedTitles.Contains(candidate))
                return candidate;
            suffix++;
        }
    }
}
