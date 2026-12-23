using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;

namespace Motte.AspNetCore;

/// <summary>
/// Carries the web host's builders into module initialization. Registered by <see cref="MotteAspNetCoreModule"/>
/// and filled by <c>InitializeMotteApplicationAsync</c>; every value stays null until a web host runs that call.
/// </summary>
internal sealed class MotteApplicationAccessors
{
    public IApplicationBuilder? Application { get; set; }

    public WebApplication? WebApplication { get; set; }

    public IHost? Host { get; set; }

    public IEndpointRouteBuilder? EndpointRouteBuilder { get; set; }
}
