namespace Bahamut.Web;

/// <summary>Helpers for CSS class names.</summary>
public static class Css
{
    /// <summary>An enum value as a CSS class part: <c>ManualDispatch</c> → <c>manual-dispatch</c>.</summary>
    public static string Kebab<T>(T value) where T : struct, Enum =>
        string.Concat(value.ToString().Select((c, i) => char.IsUpper(c) && i > 0 ? $"-{char.ToLowerInvariant(c)}" : $"{char.ToLowerInvariant(c)}"));
}
