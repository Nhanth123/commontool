using System.Collections.Generic;

namespace CommonTool.Workspace;

public interface IScreenRegistry
{
    bool TryGet(string screenKey, out ScreenDescriptor? descriptor);

    IReadOnlyList<ScreenDescriptor> GetAll();
}
