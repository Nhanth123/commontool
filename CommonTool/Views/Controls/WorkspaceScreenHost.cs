using Avalonia;
using Avalonia.Controls;
using CommonTool.Workspace;

namespace CommonTool.Views.Controls;

public sealed class WorkspaceScreenHost : ContentControl
{
    public static readonly StyledProperty<ScreenTabSession?> ActiveSessionProperty =
        AvaloniaProperty.Register<WorkspaceScreenHost, ScreenTabSession?>(nameof(ActiveSession));

    public ScreenTabSession? ActiveSession
    {
        get => GetValue(ActiveSessionProperty);
        set => SetValue(ActiveSessionProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ActiveSessionProperty)
        {
            SyncContent(change.GetNewValue<ScreenTabSession?>());
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        DetachCurrentContent();
        base.OnDetachedFromVisualTree(e);
    }

    private void SyncContent(ScreenTabSession? session)
    {
        DetachCurrentContent();

        if (session is null || session.State != TabSessionState.Open)
            return;

        var view = session.Descriptor.CreateView();
        view.DataContext = session.ViewModel;
        Content = view;
    }

    private void DetachCurrentContent()
    {
        if (Content is Control existingView)
        {
            Content = null;
            existingView.DataContext = null;
        }
        else if (Content is not null)
        {
            Content = null;
        }
    }
}
