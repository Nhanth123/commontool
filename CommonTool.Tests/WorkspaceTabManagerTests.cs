using System.Runtime.CompilerServices;
using Avalonia.Controls;
using CommonTool.Workspace;
using Microsoft.Extensions.DependencyInjection;

namespace CommonTool.Tests;

internal sealed class WorkspaceTabManagerTests
{
    private sealed class TrackedScopedDependency : IDisposable
    {
        public Guid InstanceId { get; } = Guid.NewGuid();
        public int DisposeCount { get; private set; }

        public void Dispose()
        {
            DisposeCount++;
        }
    }

    private sealed class TestScreenViewModel(TrackedScopedDependency dependency) : ScreenViewModelBase
    {
        public TrackedScopedDependency Dependency { get; } = dependency;
        public bool Initialized { get; private set; }
        public ScreenOpenContext? OpenContext { get; private set; }
        public int ShutdownCalls { get; private set; }
        public int DisposeManagedCalls { get; private set; }
        public bool ThrowOnInitialize { get; set; }
        public bool ThrowOnShutdown { get; set; }
        public TaskCompletionSource<bool>? ShutdownGate { get; set; }
        public Action? OnInitialize { get; set; }

        public CancellationToken ExposedLifetimeToken => LifetimeToken;

        public override Task InitializeAsync(ScreenOpenContext context, CancellationToken cancellationToken)
        {
            OnInitialize?.Invoke();
            if (ThrowOnInitialize)
                throw new InvalidOperationException("Simulated init failure.");

            OpenContext = context;
            Initialized = true;
            return Task.CompletedTask;
        }

        public override async Task ShutdownAsync()
        {
            ShutdownCalls++;
            if (ShutdownGate is not null)
                await ShutdownGate.Task;

            if (ThrowOnShutdown)
                throw new InvalidOperationException("Simulated shutdown failure.");
        }

        protected override void DisposeManaged()
        {
            DisposeManagedCalls++;
        }
    }

    private sealed class FailingInitScreenViewModel(TrackedScopedDependency dependency) : ScreenViewModelBase
    {
        public TrackedScopedDependency Dependency { get; } = dependency;

        public override Task InitializeAsync(ScreenOpenContext context, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Boom during initialize.");
        }
    }

    private sealed class TrackingScopeFactory(IServiceScopeFactory inner) : IServiceScopeFactory
    {
        public List<TrackedScopedDependency> CreatedDependencies { get; } = [];

        public IServiceScope CreateScope()
        {
            var scope = inner.CreateScope();
            var dep = scope.ServiceProvider.GetRequiredService<TrackedScopedDependency>();
            CreatedDependencies.Add(dep);
            return scope;
        }
    }

    private static (ServiceProvider Provider, TrackingScopeFactory ScopeFactory, WorkspaceTabManager Manager) CreateHarness()
    {
        var services = new ServiceCollection();
        services.AddScoped<TrackedScopedDependency>();
        services.AddScoped<TestScreenViewModel>();
        services.AddScoped<FailingInitScreenViewModel>();

        var provider = services.BuildServiceProvider();
        var scopeFactory = new TrackingScopeFactory(provider.GetRequiredService<IServiceScopeFactory>());

        var registry = new ScreenRegistry(
        [
            new ScreenDescriptor("TestScreen", "Test Screen", "Test screen", typeof(TestScreenViewModel), () => new Control()),
            new ScreenDescriptor("FailScreen", "Fail Screen", "Failing screen", typeof(FailingInitScreenViewModel), () => new Control())
        ]);

        var manager = new WorkspaceTabManager(registry, scopeFactory);
        return (provider, scopeFactory, manager);
    }

    private sealed class InitObserver
    {
        public Action? OnInitialize { get; set; }
    }

    private sealed class ObservingInitScreenViewModel(TrackedScopedDependency dependency, InitObserver observer)
        : ScreenViewModelBase
    {
        public TrackedScopedDependency Dependency { get; } = dependency;
        public ScreenOpenContext? OpenContext { get; private set; }
        public bool Initialized { get; private set; }

        public override Task InitializeAsync(ScreenOpenContext context, CancellationToken cancellationToken)
        {
            observer.OnInitialize?.Invoke();
            OpenContext = context;
            Initialized = true;
            return Task.CompletedTask;
        }
    }

    [Test]
    public async Task OpenScreenAsync_ValidScreen_InitializesBeforeAddingAndActivatesTab()
    {
        var observer = new InitObserver();
        using var provider = new ServiceCollection()
            .AddSingleton(observer)
            .AddScoped<TrackedScopedDependency>()
            .AddScoped<ObservingInitScreenViewModel>()
            .BuildServiceProvider();

        var registry = new ScreenRegistry(
        [
            new ScreenDescriptor("TestScreen", "Test Screen", "Desc", typeof(ObservingInitScreenViewModel), () => new Control())
        ]);

        var tabManager = new WorkspaceTabManager(registry, provider.GetRequiredService<IServiceScopeFactory>());
        var seenOpenCountDuringInit = -1;
        observer.OnInitialize = () => seenOpenCountDuringInit = tabManager.OpenTabs.Count;

        var result = await tabManager.OpenScreenAsync("TestScreen", "TEST,CMD", "CLEAN,DESKTOP");

        Assert.True(result.Success);
        Assert.NotNull(result.Session);
        Assert.Equal(0, seenOpenCountDuringInit);
        Assert.Equal(TabSessionState.Open, result.Session!.State);
        Assert.Equal(1, tabManager.OpenTabs.Count);
        Assert.Equal(result.Session, tabManager.ActiveTab);
        Assert.True(result.Session.IsActive);

        var vm = (ObservingInitScreenViewModel)result.Session.ViewModel;
        Assert.True(vm.Initialized);
        Assert.Equal("CLEAN,DESKTOP", vm.OpenContext!.Title);

        await tabManager.ShutdownAllAsync();
    }

    [Test]
    public async Task OpenScreenAsync_DuplicateCommand_OpensIndependentScopedTabsWithNumberedTitles()
    {
        var (provider, _, manager) = CreateHarness();
        using var _ = provider;

        var first = await manager.OpenScreenAsync("TestScreen", "CLEAN,DESKTOP", "CLEAN,DESKTOP");
        var second = await manager.OpenScreenAsync("TestScreen", "CLEAN,DESKTOP", "CLEAN,DESKTOP");
        var third = await manager.OpenScreenAsync("TestScreen", "CLEAN,DESKTOP", "CLEAN,DESKTOP");

        Assert.True(first.Success && second.Success && third.Success);
        Assert.Equal(3, manager.OpenTabs.Count);
        Assert.Equal("CLEAN,DESKTOP", first.Session!.Title);
        Assert.Equal("CLEAN,DESKTOP (2)", second.Session!.Title);
        Assert.Equal("CLEAN,DESKTOP (3)", third.Session!.Title);

        var vm1 = (TestScreenViewModel)first.Session.ViewModel;
        var vm2 = (TestScreenViewModel)second.Session.ViewModel;
        Assert.True(vm1.Dependency.InstanceId != vm2.Dependency.InstanceId, "Duplicate tabs must have distinct DI scopes.");
        Assert.False(first.Session.IsActive);
        Assert.False(second.Session.IsActive);
        Assert.True(third.Session.IsActive);

        // Close #2 and reopen -> reuses lowest unused suffix (2)
        await manager.CloseTabAsync(second.Session);
        var fourth = await manager.OpenScreenAsync("TestScreen", "CLEAN,DESKTOP", "CLEAN,DESKTOP");
        Assert.True(fourth.Success);
        Assert.Equal("CLEAN,DESKTOP (2)", fourth.Session!.Title);

        await manager.ShutdownAllAsync();
    }

    [Test]
    public async Task OpenScreenAsync_UnregisteredScreen_ReturnsErrorWithoutCreatingTab()
    {
        var (provider, _, manager) = CreateHarness();
        using var _ = provider;

        var result = await manager.OpenScreenAsync("MissingKey", "BAD,CMD");

        Assert.False(result.Success);
        Assert.Null(result.Session);
        Assert.NotNull(result.ErrorMessage);
        Assert.Equal(0, manager.OpenTabs.Count);
        Assert.Null(manager.ActiveTab);
    }

    [Test]
    public async Task OpenScreenAsync_InitializeThrows_DisposesViewModelAndScopeAndLeavesOpenTabsEmpty()
    {
        var (provider, scopeFactory, manager) = CreateHarness();
        using var _ = provider;

        var result = await manager.OpenScreenAsync("FailScreen", "FAIL,CMD");

        Assert.False(result.Success);
        Assert.Null(result.Session);
        Assert.NotNull(result.ErrorMessage);
        Assert.Contains("Boom during initialize", result.ErrorMessage!);
        Assert.Equal(0, manager.OpenTabs.Count);
        Assert.Null(manager.ActiveTab);
        Assert.Equal(1, scopeFactory.CreatedDependencies.Count);
        Assert.Equal(1, scopeFactory.CreatedDependencies[0].DisposeCount);
    }

    [Test]
    public async Task CloseTabAsync_CancelsLifetimeToken_RunsShutdown_DisposesScopeAndSelectsAdjacentTab()
    {
        var (provider, _, manager) = CreateHarness();
        using var _ = provider;

        var tab1 = (await manager.OpenScreenAsync("TestScreen", "CMD,1", "CMD,1")).Session!;
        var tab2 = (await manager.OpenScreenAsync("TestScreen", "CMD,2", "CMD,2")).Session!;
        var vm2 = (TestScreenViewModel)tab2.ViewModel;

        var cancelledObserved = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var reg = vm2.ExposedLifetimeToken.Register(() => cancelledObserved.TrySetResult(true));

        await manager.CloseTabAsync(tab2);

        Assert.True(await cancelledObserved.Task, "Expected LifetimeToken to cancel on tab close.");
        Assert.Equal(1, vm2.ShutdownCalls);
        Assert.Equal(1, vm2.DisposeManagedCalls);
        Assert.True(vm2.IsDisposed);
        Assert.Equal(1, vm2.Dependency.DisposeCount);
        Assert.Equal(TabSessionState.Closed, tab2.State);
        Assert.False(tab2.IsActive);
        Assert.Equal(1, manager.OpenTabs.Count);
        Assert.Equal(tab1, manager.ActiveTab);
        Assert.True(tab1.IsActive);

        await manager.ShutdownAllAsync();
    }

    [Test]
    public async Task CloseTabAsync_ConcurrentDoubleClose_AndFaultedShutdown_StillDisposesScopeExactlyOnce()
    {
        var (provider, _, manager) = CreateHarness();
        using var _ = provider;

        var session = (await manager.OpenScreenAsync("TestScreen", "CMD,1", "CMD,1")).Session!;
        var vm = (TestScreenViewModel)session.ViewModel;
        vm.ThrowOnShutdown = true;
        vm.ShutdownGate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        var close1 = manager.CloseTabAsync(session);
        var close2 = manager.CloseTabAsync(session);

        vm.ShutdownGate.TrySetResult(true);
        await Task.WhenAll(close1, close2);

        Assert.Equal(1, vm.ShutdownCalls);
        Assert.Equal(1, vm.DisposeManagedCalls);
        Assert.True(vm.IsDisposed);
        Assert.Equal(1, vm.Dependency.DisposeCount);
        Assert.Equal(TabSessionState.Closed, session.State);
        Assert.Equal(0, manager.OpenTabs.Count);
        Assert.Null(manager.ActiveTab);
    }

    [Test]
    public async Task ShutdownAllAsync_ClosesAllTabs_EvenWhenOneTabThrowsDuringShutdown()
    {
        var (provider, _, manager) = CreateHarness();
        using var _ = provider;

        var tab1 = (await manager.OpenScreenAsync("TestScreen", "CMD,1", "CMD,1")).Session!;
        var tab2 = (await manager.OpenScreenAsync("TestScreen", "CMD,2", "CMD,2")).Session!;
        var tab3 = (await manager.OpenScreenAsync("TestScreen", "CMD,3", "CMD,3")).Session!;

        var vm1 = (TestScreenViewModel)tab1.ViewModel;
        var vm2 = (TestScreenViewModel)tab2.ViewModel;
        var vm3 = (TestScreenViewModel)tab3.ViewModel;
        vm2.ThrowOnShutdown = true;

        await manager.ShutdownAllAsync();

        Assert.Equal(0, manager.OpenTabs.Count);
        Assert.Null(manager.ActiveTab);
        Assert.Equal(TabSessionState.Closed, tab1.State);
        Assert.Equal(TabSessionState.Closed, tab2.State);
        Assert.Equal(TabSessionState.Closed, tab3.State);
        Assert.Equal(1, vm1.Dependency.DisposeCount);
        Assert.Equal(1, vm2.Dependency.DisposeCount);
        Assert.Equal(1, vm3.Dependency.DisposeCount);
    }

    [Test]
    public void CloseTabAsync_AllowsGarbageCollectionOfClosedViewModelAndScopedService()
    {
        var services = new ServiceCollection();
        services.AddScoped<TrackedScopedDependency>();
        services.AddScoped<TestScreenViewModel>();
        using var provider = services.BuildServiceProvider();

        var registry = new ScreenRegistry(
        [
            new ScreenDescriptor("TestScreen", "Test Screen", "Desc", typeof(TestScreenViewModel), () => new Control())
        ]);
        var manager = new WorkspaceTabManager(registry, provider.GetRequiredService<IServiceScopeFactory>());

        var (weakSession, weakVm, weakDep) = RunOpenAndCloseIsolated(manager);

        ForceGc();

        Assert.False(IsAlive(weakSession), "Closed ScreenTabSession should be garbage-collected.");
        Assert.False(IsAlive(weakVm), "Closed ScreenViewModelBase should be garbage-collected.");
        Assert.False(IsAlive(weakDep), "Closed tab's scoped dependency should be garbage-collected.");

        GC.KeepAlive(manager);
        GC.KeepAlive(provider);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool IsAlive<T>(WeakReference<T> reference) where T : class
        => reference.TryGetTarget(out _);

    private static void ForceGc()
    {
        for (int i = 0; i < 4; i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference<ScreenTabSession> WeakSession, WeakReference<TestScreenViewModel> WeakVm, WeakReference<TrackedScopedDependency> WeakDep)
        RunOpenAndCloseIsolated(WorkspaceTabManager manager)
    {
        return OpenAndCloseTabInIsolatedFrameAsync(manager).GetAwaiter().GetResult();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<(WeakReference<ScreenTabSession> WeakSession, WeakReference<TestScreenViewModel> WeakVm, WeakReference<TrackedScopedDependency> WeakDep)>
        OpenAndCloseTabInIsolatedFrameAsync(WorkspaceTabManager manager)
    {
        var result = await manager.OpenScreenAsync("TestScreen", "GC,TEST", "GC,TEST");
        Assert.True(result.Success);
        var session = result.Session!;
        var vm = (TestScreenViewModel)session.ViewModel;
        var weakSession = new WeakReference<ScreenTabSession>(session);
        var weakVm = new WeakReference<TestScreenViewModel>(vm);
        var weakDep = new WeakReference<TrackedScopedDependency>(vm.Dependency);

        await manager.CloseTabAsync(session);
        return (weakSession, weakVm, weakDep);
    }

    [Test]
    public async Task CloseTabAsync_ReentrantCloseFromCancellationCallback_RunsShutdownAndDisposeOnce()
    {
        var (provider, _, manager) = CreateHarness();
        using var _ = provider;

        var session = (await manager.OpenScreenAsync("TestScreen", "RE,1", "RE,1")).Session!;
        var vm = (TestScreenViewModel)session.ViewModel;

        Task? reentrantTask = null;
        using var reg = vm.ExposedLifetimeToken.Register(() =>
        {
            reentrantTask = manager.CloseTabAsync(session);
        });

        await manager.CloseTabAsync(session);
        if (reentrantTask is not null)
            await reentrantTask;

        Assert.Equal(1, vm.ShutdownCalls);
        Assert.Equal(1, vm.DisposeManagedCalls);
        Assert.Equal(1, vm.Dependency.DisposeCount);
        Assert.Equal(0, manager.OpenTabs.Count);
        Assert.Null(manager.ActiveTab);
        Assert.Equal(TabSessionState.Closed, session.State);
    }

    [Test]
    public async Task CloseTabAsync_ThrowingCancellationCallback_StillRemovesTabAndDisposesScope()
    {
        var (provider, _, manager) = CreateHarness();
        using var _ = provider;

        var session = (await manager.OpenScreenAsync("TestScreen", "CB,1", "CB,1")).Session!;
        var vm = (TestScreenViewModel)session.ViewModel;

        using var reg = vm.ExposedLifetimeToken.Register(() =>
            throw new InvalidOperationException("Cancellation callback failed."));

        await manager.CloseTabAsync(session);

        Assert.Equal(0, manager.OpenTabs.Count);
        Assert.Null(manager.ActiveTab);
        Assert.Equal(TabSessionState.Closed, session.State);
        Assert.Equal(1, vm.ShutdownCalls);
        Assert.Equal(1, vm.Dependency.DisposeCount);
    }
}
