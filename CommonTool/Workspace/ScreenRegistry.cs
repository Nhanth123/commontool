using System;
using System.Collections.Generic;
using System.Linq;

namespace CommonTool.Workspace;

public sealed class ScreenRegistry : IScreenRegistry
{
    private readonly Dictionary<string, ScreenDescriptor> _descriptors = new(StringComparer.OrdinalIgnoreCase);
    private readonly IReadOnlyList<ScreenDescriptor> _ordered;

    public ScreenRegistry(IEnumerable<ScreenDescriptor> descriptors)
    {
        ArgumentNullException.ThrowIfNull(descriptors);

        foreach (var descriptor in descriptors)
        {
            ArgumentNullException.ThrowIfNull(descriptor);
            if (string.IsNullOrWhiteSpace(descriptor.ScreenKey))
                throw new ArgumentException("ScreenKey must not be empty.", nameof(descriptors));

            var key = descriptor.ScreenKey.Trim();
            if (!_descriptors.TryAdd(key, descriptor))
                throw new InvalidOperationException($"Duplicate ScreenKey registered: '{key}'.");
        }

        _ordered = _descriptors.Values
            .OrderBy(x => x.ScreenKey, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public bool TryGet(string screenKey, out ScreenDescriptor? descriptor)
    {
        if (string.IsNullOrWhiteSpace(screenKey))
        {
            descriptor = null;
            return false;
        }

        return _descriptors.TryGetValue(screenKey.Trim(), out descriptor);
    }

    public IReadOnlyList<ScreenDescriptor> GetAll() => _ordered;
}
