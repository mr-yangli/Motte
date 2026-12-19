namespace Motte.Settings;

/// <summary>The list a definition provider adds to.</summary>
public sealed class MotteSettingDefinitionContext
{
    readonly Dictionary<string, MotteSettingDefinition> _definitions = new(StringComparer.Ordinal);

    /// <summary>Every definition contributed so far, in contribution order.</summary>
    public IReadOnlyCollection<MotteSettingDefinition> Definitions => _definitions.Values;

    /// <summary>Adds a definition. A duplicate name is a bug, not a last-write-wins.</summary>
    public MotteSettingDefinitionContext Add(MotteSettingDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentException.ThrowIfNullOrWhiteSpace(definition.Name);
        // Compared case-insensitively on purpose: MySQL and OceanBase default to a case-insensitive
        // collation, so two names differing only in casing would fold into one row and the loser of the
        // pair would silently never apply.
        if (DeclaredName(definition.Name) is not null)
        {
            throw new InvalidOperationException(
                $"The setting '{definition.Name}' is declared more than once. Names must be unique across providers.");
        }

        _definitions[definition.Name] = definition;
        return this;
    }

    /// <summary>Adds a definition, replacing a declaration a host deliberately overrides.</summary>
    /// <remarks>
    /// The override spells the name as it was declared. A spelling that differs only by casing is refused
    /// rather than indexed beside the declaration, which is what used to happen: the dictionary is ordinal,
    /// so the pair became two definitions for what a case-insensitive collation keeps as one row, and on a
    /// case-sensitive one the declaring module kept reading a name that had just been replaced.
    /// </remarks>
    public MotteSettingDefinitionContext AddOrUpdate(MotteSettingDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentException.ThrowIfNullOrWhiteSpace(definition.Name);
        var declared = DeclaredName(definition.Name);
        if (declared is not null && !string.Equals(declared, definition.Name, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"The setting '{definition.Name}' overrides '{declared}' under a different casing. "
                + "Override it under the declared name.");
        }

        _definitions[definition.Name] = definition;
        return this;
    }

    /// <summary>The name already contributed that equals <paramref name="name"/> ignoring case, if any.</summary>
    string? DeclaredName(string name)
    {
        foreach (var existing in _definitions.Keys)
        {
            if (string.Equals(existing, name, StringComparison.OrdinalIgnoreCase))
            {
                return existing;
            }
        }

        return null;
    }

    /// <summary>Finds a definition by name.</summary>
    public MotteSettingDefinition? GetOrNull(string name)
        => _definitions.TryGetValue(name, out var definition) ? definition : null;

    /// <summary>Removes a contributed definition, for a host that does not want a module's setting at all.</summary>
    public bool Remove(string name) => _definitions.Remove(name);
}
