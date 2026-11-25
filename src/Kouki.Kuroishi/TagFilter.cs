using System.Text.RegularExpressions;

namespace Kouki.Kuroishi;

/// <summary>
/// Нормализация строки тега для фильтрации задач (<c>?tag=</c>, <c>list_tasks</c>).
/// </summary>
internal static partial class TagFilter
{
    public const int MaxTagLength = 32;

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    public static string Normalize(string? raw)
    {
        string value = (raw ?? string.Empty).Trim();
        if (value.StartsWith('[') && value.EndsWith(']') && value.Length > 2)
        {
            value = value[1..^1];
        }

        value = value.TrimStart('#').Trim().ToLowerInvariant();
        value = Spaces().Replace(value, "-");
        return value.Length > MaxTagLength ? value[..MaxTagLength] : value;
    }
}
