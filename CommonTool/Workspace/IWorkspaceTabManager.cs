using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;

namespace CommonTool.Workspace;

public interface IWorkspaceTabManager : INotifyPropertyChanged
{
    ReadOnlyObservableCollection<ScreenTabSession> OpenTabs { get; }

    ScreenTabSession? ActiveTab { get; set; }

    Task<TabOpenResult> OpenScreenAsync(
        string screenKey,
        string commandText,
        string? displayTitle = null,
        CancellationToken cancellationToken = default);

    Task CloseTabAsync(ScreenTabSession session);

    Task ShutdownAllAsync();
}
