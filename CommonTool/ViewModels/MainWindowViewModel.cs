using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using CommonTool.Services;
using CommonTool.Workspace;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace CommonTool.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    private readonly IScreenRegistry _screenRegistry;
    private readonly ICommandResolver _commandResolver;
    private readonly IWorkspaceTabManager _tabManager;
    private readonly List<string> _history = [];
    private int _historyIndex = -1;
    private bool _eventsDetached;

    [ObservableProperty]
    private string _commandInput = string.Empty;

    [ObservableProperty]
    private string _commandFeedbackMessage = string.Empty;

    [ObservableProperty]
    private bool _isCommandError;

    // Design-time constructor for Avalonia XAML previewer.
    public MainWindowViewModel()
        : this(
            new ScreenRegistry(Array.Empty<ScreenDescriptor>()),
            new DesignTimeCommandResolver(),
            new DesignTimeWorkspaceTabManager())
    {
    }

    public MainWindowViewModel(
        IScreenRegistry screenRegistry,
        ICommandResolver commandResolver,
        IWorkspaceTabManager tabManager)
    {
        _screenRegistry = screenRegistry ?? throw new ArgumentNullException(nameof(screenRegistry));
        _commandResolver = commandResolver ?? throw new ArgumentNullException(nameof(commandResolver));
        _tabManager = tabManager ?? throw new ArgumentNullException(nameof(tabManager));

        _tabManager.PropertyChanged += OnTabManagerPropertyChanged;
        if (_tabManager.OpenTabs is INotifyCollectionChanged observable)
            observable.CollectionChanged += OnOpenTabsCollectionChanged;
    }

    public ReadOnlyObservableCollection<ScreenTabSession> OpenTabs => _tabManager.OpenTabs;

    public ScreenTabSession? ActiveTab
    {
        get => _tabManager.ActiveTab;
        set => _tabManager.ActiveTab = value;
    }

    public bool HasOpenTabs => _tabManager.OpenTabs.Count > 0;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var recent = await _commandResolver.GetRecentInputsAsync(50, cancellationToken);
        _history.Clear();
        _history.AddRange(recent);
        _historyIndex = -1;
    }

    [RelayCommand]
    private async Task OpenScreenByKeyAsync(string? screenKey)
    {
        if (string.IsNullOrWhiteSpace(screenKey))
            return;

        if (!_screenRegistry.TryGet(screenKey, out var descriptor) || descriptor is null)
        {
            IsCommandError = true;
            CommandFeedbackMessage = $"Screen '{screenKey}' is not registered.";
            return;
        }

        var result = await _tabManager.OpenScreenAsync(
            descriptor.ScreenKey,
            descriptor.ScreenKey,
            descriptor.DefaultTitle);

        if (!result.Success)
        {
            IsCommandError = true;
            CommandFeedbackMessage = result.ErrorMessage ?? $"Failed to open '{descriptor.DefaultTitle}'.";
            return;
        }

        IsCommandError = false;
        CommandFeedbackMessage = string.Empty;
    }

    [RelayCommand]
    private async Task ExecuteCommandAsync()
    {
        var rawInput = CommandInput?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(rawInput))
        {
            IsCommandError = false;
            CommandFeedbackMessage = string.Empty;
            return;
        }

        CommandResolutionResult resolution;
        try
        {
            resolution = await _commandResolver.ResolveAsync(rawInput);
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Database error while resolving command '{RawInput}'.", rawInput);
            IsCommandError = true;
            CommandFeedbackMessage = $"Database error: {ex.Message}";
            return;
        }

        if (resolution.Status == CommandResolutionStatus.EmptyInput)
        {
            IsCommandError = false;
            CommandFeedbackMessage = string.Empty;
            return;
        }

        if (resolution.Status != CommandResolutionStatus.Resolved)
        {
            var error = resolution.ErrorMessage ?? $"Unknown command '{rawInput}'.";
            await TryRecordHistoryAsync(rawInput, resolution.CommandText, resolution.ScreenKey, false, error);

            PushHistory(rawInput);
            IsCommandError = true;
            CommandFeedbackMessage = error;
            return;
        }

        var openResult = await _tabManager.OpenScreenAsync(
            resolution.ScreenKey!,
            resolution.CommandText!,
            resolution.DisplayTitle);

        await TryRecordHistoryAsync(
            rawInput,
            resolution.CommandText,
            resolution.ScreenKey,
            openResult.Success,
            openResult.ErrorMessage);

        PushHistory(rawInput);

        if (!openResult.Success)
        {
            IsCommandError = true;
            CommandFeedbackMessage = openResult.ErrorMessage ?? $"Failed to open '{resolution.CommandText}'.";
            return;
        }

        CommandInput = string.Empty;
        IsCommandError = false;
        CommandFeedbackMessage = string.Empty;
    }

    private async Task TryRecordHistoryAsync(
        string rawInput,
        string? resolvedCommandText,
        string? resolvedScreenKey,
        bool succeeded,
        string? errorMessage)
    {
        try
        {
            await _commandResolver.RecordHistoryAsync(
                rawInput,
                resolvedCommandText,
                resolvedScreenKey,
                succeeded,
                errorMessage);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "Failed to record command history for '{RawInput}'.", rawInput);
        }
    }

    [RelayCommand]
    private void SelectTab(ScreenTabSession? session)
    {
        if (session is not null && session.State == TabSessionState.Open)
            ActiveTab = session;
    }

    [RelayCommand]
    private Task CloseTabAsync(ScreenTabSession? session)
    {
        return session is null
            ? Task.CompletedTask
            : _tabManager.CloseTabAsync(session);
    }

    [RelayCommand]
    private void HistoryUp()
    {
        if (_history.Count == 0)
            return;

        if (_historyIndex < _history.Count - 1)
            _historyIndex++;

        CommandInput = _history[_historyIndex];
    }

    [RelayCommand]
    private void HistoryDown()
    {
        if (_history.Count == 0 || _historyIndex < 0)
            return;

        _historyIndex--;
        CommandInput = _historyIndex >= 0 ? _history[_historyIndex] : string.Empty;
    }

    public async Task ShutdownAsync()
    {
        try
        {
            await _tabManager.ShutdownAllAsync();
        }
        finally
        {
            DetachEvents();
        }
    }

    private void PushHistory(string input)
    {
        _history.Insert(0, input);
        if (_history.Count > 50)
            _history.RemoveAt(_history.Count - 1);
        _historyIndex = -1;
    }

    private void OnTabManagerPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == nameof(IWorkspaceTabManager.ActiveTab))
            OnPropertyChanged(nameof(ActiveTab));
    }

    private void OnOpenTabsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        OnPropertyChanged(nameof(HasOpenTabs));
    }

    private void DetachEvents()
    {
        if (_eventsDetached)
            return;

        _eventsDetached = true;
        _tabManager.PropertyChanged -= OnTabManagerPropertyChanged;
        if (_tabManager.OpenTabs is INotifyCollectionChanged observable)
            observable.CollectionChanged -= OnOpenTabsCollectionChanged;
    }

    private sealed class DesignTimeCommandResolver : ICommandResolver
    {
        public Task<CommandResolutionResult> ResolveAsync(string rawInput, CancellationToken cancellationToken = default)
            => Task.FromResult(new CommandResolutionResult(CommandResolutionStatus.UnknownCommand, rawInput, null, null, null, $"Unknown command '{rawInput}'."));

        public Task RecordHistoryAsync(string rawInput, string? resolvedCommandText, string? resolvedScreenKey, bool succeeded, string? errorMessage, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<IReadOnlyList<string>> GetRecentInputsAsync(int maxCount = 50, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
    }

    private sealed class DesignTimeWorkspaceTabManager : ObservableObject, IWorkspaceTabManager
    {
        private readonly ObservableCollection<ScreenTabSession> _tabs = [];
        public ReadOnlyObservableCollection<ScreenTabSession> OpenTabs { get; }
        public ScreenTabSession? ActiveTab { get; set; }

        public DesignTimeWorkspaceTabManager()
        {
            OpenTabs = new ReadOnlyObservableCollection<ScreenTabSession>(_tabs);
        }

        public Task<TabOpenResult> OpenScreenAsync(string screenKey, string commandText, string? displayTitle = null, CancellationToken cancellationToken = default)
            => Task.FromResult(new TabOpenResult(false, null, "Design-time only."));

        public Task CloseTabAsync(ScreenTabSession session) => Task.CompletedTask;

        public Task ShutdownAllAsync() => Task.CompletedTask;
    }
}
