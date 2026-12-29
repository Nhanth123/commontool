using System;
using Avalonia.Controls;

namespace CommonTool.Workspace;

public sealed record ScreenDescriptor(
    string ScreenKey,
    string DefaultTitle,
    string Description,
    Type ViewModelType,
    Func<Control> CreateView);
