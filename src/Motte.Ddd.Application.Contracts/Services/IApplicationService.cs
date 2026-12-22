namespace Motte.Application.Services;

/// <summary>
/// Marks an interface as an application service contract.
/// </summary>
/// <remarks>
/// Interfaces carrying this marker describe application use cases; endpoint generation also recognizes it,
/// so a service contract needs no direct dependency on the HTTP layer.
/// </remarks>
public interface IApplicationService;
