using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;

namespace Bahamut.Agents.Core;

/// <summary>
/// A versioned rationale prompt, kept out of agent code. File format:
/// <code>
/// # comment lines are ignored
/// name: safety-risk
/// version: 2
/// ---
/// Prompt text with {{placeholders}}.
/// </code>
/// Bump <see cref="Version"/> whenever the text changes: the version is part of the rationale
/// cache key, so a changed prompt never serves stale cached text.
/// </summary>
public sealed partial record PromptTemplate(string Name, int Version, string Text)
{
    /// <summary>Stable id used in cache keys and payloads, e.g. <c>safety-risk/v2</c>.</summary>
    public string Id => string.Create(CultureInfo.InvariantCulture, $"{Name}/v{Version}");

    /// <summary>Placeholder names used in <see cref="Text"/>, in order of first appearance.</summary>
    public IReadOnlyList<string> Placeholders =>
        PlaceholderPattern().Matches(Text).Select(m => m.Groups[1].Value).Distinct(StringComparer.Ordinal).ToList();

    public static PromptTemplate Parse(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var lines = content.ReplaceLineEndings("\n").Split('\n');
        var separator = Array.IndexOf(lines, "---");
        if (separator < 0)
        {
            throw new FormatException("Prompt template has no '---' line between header and text.");
        }

        var header = lines[..separator]
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => l.Split(':', 2))
            .ToDictionary(p => p[0].Trim(), p => p.Length > 1 ? p[1].Trim() : "", StringComparer.Ordinal);

        if (!header.TryGetValue("name", out var name) || name.Length == 0)
        {
            throw new FormatException("Prompt template header needs 'name'.");
        }

        if (!header.TryGetValue("version", out var versionText) ||
            !int.TryParse(versionText, NumberStyles.None, CultureInfo.InvariantCulture, out var version) || version < 1)
        {
            throw new FormatException($"Prompt template '{name}' needs a positive integer 'version'.");
        }

        var text = string.Join('\n', lines[(separator + 1)..]).Trim('\n');
        return new PromptTemplate(name, version, text);
    }

    /// <summary>Loads a template embedded in <paramref name="assembly"/> under a resource name ending in <paramref name="fileName"/>.</summary>
    public static PromptTemplate FromEmbeddedResource(Assembly assembly, string fileName)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var resource = assembly.GetManifestResourceNames().SingleOrDefault(n => n.EndsWith(fileName, StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"Prompt template '{fileName}' is not embedded in {assembly.GetName().Name}.");
        using var stream = assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return Parse(reader.ReadToEnd());
    }

    /// <summary>
    /// Fills every placeholder. Missing values and unused values are errors, so a template and
    /// the agent that fills it cannot drift apart silently.
    /// </summary>
    public RenderedPrompt Render(IReadOnlyList<KeyValuePair<string, string>> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var lookup = values.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);
        var placeholders = Placeholders;

        var missing = placeholders.Where(p => !lookup.ContainsKey(p)).ToList();
        var unused = lookup.Keys.Where(k => !placeholders.Contains(k)).Order(StringComparer.Ordinal).ToList();
        if (missing.Count > 0 || unused.Count > 0)
        {
            throw new ArgumentException(
                $"Prompt '{Id}': missing values [{string.Join(", ", missing)}], unused values [{string.Join(", ", unused)}].",
                nameof(values));
        }

        var text = PlaceholderPattern().Replace(Text, m => lookup[m.Groups[1].Value]);
        var facts = string.Join('\n', values.Select(v => $"{v.Key}: {v.Value}"));
        return new RenderedPrompt(text, Id, facts);
    }

    [GeneratedRegex(@"\{\{([a-zA-Z][a-zA-Z0-9]*)\}\}")]
    private static partial Regex PlaceholderPattern();
}

/// <summary>A filled-in prompt plus the version it came from and the facts that went into it.</summary>
public sealed record RenderedPrompt(string Text, string PromptVersion, string Facts);
