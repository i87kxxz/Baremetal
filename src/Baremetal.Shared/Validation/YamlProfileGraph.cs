using System.Globalization;

namespace Baremetal.Shared.Validation;

/// <summary>
/// Normalizes YamlDotNet untyped object graphs so numeric/boolean scalars match JSON Schema types.
/// YamlDotNet often surfaces scalars as strings when deserializing to <c>object</c>.
/// </summary>
internal static class YamlProfileGraph
{
    private static readonly HashSet<string> BooleanKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "exclude_removable",
        "exclude_winpe_media",
        "create_local_accounts",
        "hide_supported_pages",
        "cleanup_unattend_secrets",
        "destructive",
    };

    private static readonly HashSet<string> NumberKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "minimum_size_gib",
        "index",
        "percent",
    };

    public static object? Normalize(object? value, string? key = null) =>
        value switch
        {
            null => null,
            string s => CoerceScalar(s, key),
            bool b => b,
            byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal => value,
            IDictionary<object, object> map => map.ToDictionary(
                static kv => kv.Key?.ToString() ?? string.Empty,
                static kv => Normalize(kv.Value, kv.Key?.ToString())),
            IList<object> list => list.Select(static item => Normalize(item)).ToList(),
            _ => value,
        };

    private static object CoerceScalar(string s, string? key)
    {
        if (key is not null && BooleanKeys.Contains(key) && bool.TryParse(s, out var b))
        {
            return b;
        }

        if (key is not null && NumberKeys.Contains(key))
        {
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l))
            {
                return l;
            }

            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
            {
                return d;
            }
        }

        return s;
    }
}
