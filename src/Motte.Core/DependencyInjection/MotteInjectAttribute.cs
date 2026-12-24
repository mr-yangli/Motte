namespace Motte.DependencyInjection;

/// <summary>
/// Marks a writable property whose value is resolved from the container after the service is constructed.
/// </summary>
[AttributeUsage(AttributeTargets.Property, Inherited = true, AllowMultiple = false)]
public sealed class MotteInjectAttribute : Attribute;
