namespace Motte.Domain.Entities;

/// <summary>Marks an entity key that automatic identifier generation must leave alone.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class DisableIdGenerationAttribute : Attribute;
