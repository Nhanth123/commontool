using System;

namespace CommonTool.Services;

internal static class CommandTextNormalizer
{
    public static string NormalizeForSqlite(string input)
    {
        if (string.IsNullOrEmpty(input))
            return string.Empty;

        var trimmed = input.Trim();
        if (trimmed.Length == 0)
            return string.Empty;

        return string.Create(trimmed.Length, trimmed, static (span, src) =>
        {
            for (int i = 0; i < src.Length; i++)
            {
                char ch = src[i];
                span[i] = ch is >= 'a' and <= 'z' ? (char)(ch - ('a' - 'A')) : ch;
            }
        });
    }

    public static bool ContainsControlCharacters(string input)
    {
        if (string.IsNullOrEmpty(input))
            return false;

        foreach (var ch in input)
        {
            if (ch < 0x20 || ch == 0x7F)
                return true;
        }

        return false;
    }
}
