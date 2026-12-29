using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommonTool.Database.Entities;
using CommonTool.Services;
using CommonTool.Workspace;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Serilog;

namespace CommonTool.ViewModels.Screens;

public sealed partial class CommandCatalogScreenViewModel : ScreenViewModelBase
{
    private readonly ICommandCatalogService _catalogService;
    private readonly IScreenRegistry _screenRegistry;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(ToggleEnabledCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedCommand))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing))]
    [NotifyCanExecuteChangedFor(nameof(ToggleEnabledCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedCommand))]
    private int? _editingId;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ToggleEnabledCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedCommand))]
    private CommandDefinition? _selectedCommand;

    [ObservableProperty]
    private string _commandTextInput = string.Empty;

    [ObservableProperty]
    private string _selectedScreenKey = string.Empty;

    [ObservableProperty]
    private string _displayTitleInput = string.Empty;

    [ObservableProperty]
    private string _descriptionInput = string.Empty;

    [ObservableProperty]
    private bool _isEnabledInput = true;

    [ObservableProperty]
    private string _statusMessage = "Define T24-style commands mapped to registered screens.";

    [ObservableProperty]
    private bool _isError;

    public CommandCatalogScreenViewModel(
        ICommandCatalogService catalogService,
        IScreenRegistry screenRegistry)
    {
        _catalogService = catalogService ?? throw new ArgumentNullException(nameof(catalogService));
        _screenRegistry = screenRegistry ?? throw new ArgumentNullException(nameof(screenRegistry));
        AvailableScreens = Array.Empty<ScreenDescriptor>();
        AvailableScreenKeys = Array.Empty<string>();
    }

    public IReadOnlyList<ScreenDescriptor> AvailableScreens { get; private set; }

    public IReadOnlyList<string> AvailableScreenKeys { get; private set; }

    public ObservableCollection<CommandDefinition> Commands { get; } = [];

    public bool IsEditing => EditingId is not null;

    public override async Task InitializeAsync(ScreenOpenContext context, CancellationToken cancellationToken)
    {
        AvailableScreens = _screenRegistry.GetAll();
        AvailableScreenKeys = AvailableScreens.Select(x => x.ScreenKey).ToArray();
        OnPropertyChanged(nameof(AvailableScreens));
        OnPropertyChanged(nameof(AvailableScreenKeys));

        if (string.IsNullOrWhiteSpace(SelectedScreenKey) && AvailableScreenKeys.Count > 0)
            SelectedScreenKey = AvailableScreenKeys[0];

        await ReloadCommandsAsync(null, cancellationToken);
    }

    partial void OnSelectedCommandChanged(CommandDefinition? value)
    {
        if (value is null)
        {
            EditingId = null;
            return;
        }

        EditingId = value.Id;
        CommandTextInput = value.CommandText;
        SelectedScreenKey = value.ScreenKey;
        DisplayTitleInput = value.DisplayTitle ?? string.Empty;
        DescriptionInput = value.Description ?? string.Empty;
        IsEnabledInput = value.IsEnabled;
    }

    private bool CanRun() => !IsBusy && !IsShuttingDownOrCancelled;

    private bool CanModifySelected() => !IsBusy && SelectedCommand is not null && !IsShuttingDownOrCancelled;

    [RelayCommand]
    private void NewCommand()
    {
        SelectedCommand = null;
        EditingId = null;
        CommandTextInput = string.Empty;
        DisplayTitleInput = string.Empty;
        DescriptionInput = string.Empty;
        IsEnabledInput = true;
        if (AvailableScreenKeys.Count > 0)
            SelectedScreenKey = AvailableScreenKeys[0];

        IsError = false;
        StatusMessage = "Enter a new command definition and click Save.";
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task RefreshAsync()
    {
        return RunTrackedOperationAsync(async token =>
        {
            IsBusy = true;
            try
            {
                var selectedId = SelectedCommand?.Id;
                await ReloadCommandsAsync(selectedId, token);
                IsError = false;
                StatusMessage = $"Loaded {Commands.Count} command(s).";
            }
            catch (OperationCanceledException)
            {
                StatusMessage = "Refresh cancelled.";
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Database error while refreshing command catalog.");
                IsError = true;
                StatusMessage = $"Database error: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        });
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task SaveAsync()
    {
        return RunTrackedOperationAsync(async token =>
        {
            IsBusy = true;
            try
            {
                var request = new CommandCatalogRequest(
                    CommandTextInput,
                    SelectedScreenKey,
                    DisplayTitleInput,
                    DescriptionInput,
                    IsEnabledInput);

                var result = EditingId is int id
                    ? await _catalogService.UpdateAsync(id, request, token)
                    : await _catalogService.CreateAsync(request, token);

                IsError = !result.Success;
                StatusMessage = result.Message;

                if (result.Success)
                {
                    var selectId = result.Definition?.Id;
                    await ReloadCommandsAsync(selectId, token);
                }
            }
            catch (OperationCanceledException)
            {
                StatusMessage = "Save cancelled.";
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Database error while saving command definition.");
                IsError = true;
                StatusMessage = $"Database error: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        });
    }

    [RelayCommand(CanExecute = nameof(CanModifySelected))]
    private Task ToggleEnabledAsync()
    {
        var current = SelectedCommand;
        if (current is null)
            return Task.CompletedTask;

        return RunTrackedOperationAsync(async token =>
        {
            IsBusy = true;
            try
            {
                var result = await _catalogService.SetEnabledAsync(current.Id, !current.IsEnabled, token);
                IsError = !result.Success;
                StatusMessage = result.Message;

                if (result.Success)
                {
                    await ReloadCommandsAsync(current.Id, token);
                }
            }
            catch (OperationCanceledException)
            {
                StatusMessage = "Toggle cancelled.";
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Database error while toggling command enabled state.");
                IsError = true;
                StatusMessage = $"Database error: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        });
    }

    [RelayCommand(CanExecute = nameof(CanModifySelected))]
    private Task DeleteSelectedAsync()
    {
        var current = SelectedCommand;
        if (current is null)
            return Task.CompletedTask;

        return RunTrackedOperationAsync(async token =>
        {
            IsBusy = true;
            try
            {
                var result = await _catalogService.DeleteAsync(current.Id, token);
                IsError = !result.Success;
                StatusMessage = result.Message;

                if (result.Success)
                {
                    await ReloadCommandsAsync(null, token);
                    SelectedCommand = null;
                    EditingId = null;
                    CommandTextInput = string.Empty;
                    DisplayTitleInput = string.Empty;
                    DescriptionInput = string.Empty;
                    IsEnabledInput = true;
                }
            }
            catch (OperationCanceledException)
            {
                StatusMessage = "Delete cancelled.";
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Database error while deleting command definition.");
                IsError = true;
                StatusMessage = $"Database error: {ex.Message}";
            }
            finally
            {
                IsBusy = false;
            }
        });
    }

    private async Task ReloadCommandsAsync(int? selectId, CancellationToken cancellationToken)
    {
        var items = await _catalogService.GetAllAsync(cancellationToken);
        Commands.Clear();
        foreach (var item in items)
        {
            Commands.Add(item);
        }

        if (selectId is int targetId)
        {
            SelectedCommand = Commands.FirstOrDefault(x => x.Id == targetId);
        }
    }

    protected override void DisposeManaged()
    {
        SelectedCommand = null;
        Commands.Clear();
    }
}
