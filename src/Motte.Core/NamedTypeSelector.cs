namespace Motte;

/// <summary>Represents a named predicate over types, used by event selector lists.</summary>
public sealed class NamedTypeSelector
{
    /// <summary>Creates a selector.</summary>
    /// <param name="name">Unique name of the selector.</param>
    /// <param name="predicate">Predicate deciding whether a type is selected.</param>
    public NamedTypeSelector(string name, Func<Type, bool> predicate)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(predicate);

        Name = name;
        Predicate = predicate;
    }

    /// <summary>Gets the unique name of the selector.</summary>
    public string Name { get; set; }

    /// <summary>Gets the predicate deciding whether a type is selected.</summary>
    public Func<Type, bool> Predicate { get; set; }
}
