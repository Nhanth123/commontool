using System;
using Avalonia.Controls;
using Avalonia.Input;
using CommonTool.ViewModels;
using Serilog;

namespace CommonTool.Views;

public partial class MainWindow : Window
{
    private bool _isShuttingDown;
    private bool _shutdownCompleted;

    public MainWindow()
    {
        InitializeComponent();
    }

    private void CommandInputBox_OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm)
            return;

        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                if (vm.ExecuteCommandCommand.CanExecute(null))
                    vm.ExecuteCommandCommand.Execute(null);
                break;

            case Key.Up:
                e.Handled = true;
                vm.HistoryUpCommand.Execute(null);
                MoveCommandCaretToEnd();
                break;

            case Key.Down:
                e.Handled = true;
                vm.HistoryDownCommand.Execute(null);
                MoveCommandCaretToEnd();
                break;

            case Key.Escape:
                e.Handled = true;
                vm.CommandInput = string.Empty;
                vm.CommandFeedbackMessage = string.Empty;
                vm.IsCommandError = false;
                break;
        }
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        base.OnClosing(e);

        if (_shutdownCompleted)
            return;

        if (DataContext is not MainWindowViewModel vm)
        {
            ScreenHost.ActiveSession = null;
            _shutdownCompleted = true;
            return;
        }

        e.Cancel = true;

        if (_isShuttingDown)
            return;

        _isShuttingDown = true;
        try
        {
            await vm.ShutdownAsync();
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Error while shutting down open workspace tabs on window close.");
        }
        finally
        {
            ScreenHost.ActiveSession = null;
            _shutdownCompleted = true;
            Close();
        }
    }

    private void MoveCommandCaretToEnd()
    {
        CommandInputBox.CaretIndex = CommandInputBox.Text?.Length ?? 0;
    }
}
