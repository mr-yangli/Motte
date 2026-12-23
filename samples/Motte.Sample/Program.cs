using Motte.AspNetCore;
using Motte.AspNetCore.Http;
using Motte.AspNetCore.HttpApi;
using Motte.Modularity;
using Motte.MultiTenancy;
using Motte.Options;
using Motte.Results;
using Motte.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using System.ComponentModel.DataAnnotations;

// Motte quick-start 示例：一个不需要数据库、Redis、JWT 密钥就能跑起来的 Web 宿主。
//   · 根模块 SampleHostModule 只声明依赖 MotteAspNetCoreModule（组合放在模块，不放进 Program.cs）
//   · UseMottePipeline() 一行排好 correlation / 租户解析 / 异常处理等中间件
//   · 端点用 MotteResult + ToApiResult 输出统一 envelope，异常由框架 envelope 处理
//   · Options 从 Sample:Greeting 绑定并在启动时校验（配置错了就拒绝启动，而不是等第一个请求）
// 运行：dotnet run --project samples/Motte.Sample/Motte.Sample.csproj

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddMotteApplication<SampleHostModule>(builder.Configuration);
builder.Services.AddMotteOptions<SampleOptions>(builder.Configuration)
    .Validate(o => o.Greeting.Length is >= 1 and <= 120,
        "Sample:Greeting 长度必须在 1 到 120 之间。");

var app = builder.Build();

app.UseMottePipeline();
await app.InitializeMotteApplicationAsync();

app.MapGet("/ping", (HttpContext context) =>
    MotteResult<string>.Success("pong").ToApiResult(context));

app.MapGet("/who", (HttpContext context, ICurrentTenant tenant, IMotteCorrelationIdProvider correlation) =>
    MotteResult<object>.Success(new
    {
        correlation = correlation.CorrelationId,
        tenant = tenant.Key ?? "host",
        trace = context.TraceIdentifier,
    }).ToApiResult(context));

app.MapGet("/greeting", (HttpContext context, IOptions<SampleOptions> options) =>
    MotteResult<string>.Success(options.Value.Greeting).ToApiResult(context));

// 演示统一异常 envelope：框架把异常映射成 500 + 稳定的错误码，不把堆栈回给调用方。
app.MapGet("/boom", (HttpContext _) =>
{
    throw new InvalidOperationException("演示用异常，不包含任何业务数据。");
});

// 演示编译期端点生成：契约派生 IApplicationService、方法带 [MotteRoute]，下面这行 MapMotteSampleApplicationEndpoints()
// 就是 Motte.Generators 按本程序集生成的；实现类 HelloAppService 不写一行 AddScoped，靠约定扫描登记。
app.MapMotteSampleApplicationEndpoints();

await app.RunAsync();

/// <summary>应用服务契约：路由、绑定与校验形状全部写在接口上，编译期展开成 Minimal API endpoint。</summary>
public interface IHelloAppService : IApplicationService
{
    /// <summary>返回带问候语与名字的字符串，用于演示 <c>[FromRoute]</c> 绑定与统一成功 envelope。</summary>
    /// <param name="name">路径里的名字。</param>
    /// <param name="cancellationToken">随请求中止传播的取消令牌。</param>
    [MotteRoute("GET", "/api/hello/{name}")]
    ValueTask<MotteResult<string>> GreetAsync([FromRoute] string name, CancellationToken cancellationToken);

    /// <summary>把请求体里的文本转成大写，用于演示 <c>[FromBody]</c> 绑定与 DataAnnotations 校验。</summary>
    /// <param name="request">待转写的文本。</param>
    [MotteRoute("POST", "/api/hello")]
    Task<MotteResult<string>> ShoutAsync([FromBody] ShoutRequest request);
}

/// <summary><see cref="IHelloAppService.ShoutAsync"/> 的请求体；<c>Text</c> 为空时由生成的校验返回结构化 400。</summary>
/// <param name="Text">要转写成大写的文本。</param>
public sealed record ShoutRequest([property: Required] string Text);

/// <summary>由约定扫描登记的 scoped 实现：类名对上 <c>I</c> + 契约名即可，宿主不写 <c>AddScoped</c>。</summary>
/// <param name="options">演示 Options 注入业务服务。</param>
public sealed class HelloAppService(IOptions<SampleOptions> options) : IHelloAppService
{
    /// <inheritdoc />
    public ValueTask<MotteResult<string>> GreetAsync(string name, CancellationToken cancellationToken)
        => ValueTask.FromResult(MotteResult<string>.Success($"{options.Value.Greeting}, {name}!"));

    /// <inheritdoc />
    public Task<MotteResult<string>> ShoutAsync(ShoutRequest request)
        => Task.FromResult(MotteResult<string>.Success(request.Text.ToUpperInvariant()));
}

[DependsOn(typeof(MotteAspNetCoreModule))]
sealed class SampleHostModule : MotteModule
{
    /// <summary>模块生命周期回调由宿主启动时触发；业务模块的种子、订阅等初始化放在这里。</summary>
    public override ValueTask OnApplicationInitializationAsync(
        MotteApplicationContext context,
        CancellationToken cancellationToken)
    {
        Console.WriteLine($"[Motte.Sample] 已初始化根模块 {context.StartupModuleType.Name}");
        // 显式初始化时管线尚可组装：模块可以在初始化里直接加 middleware 或映射端点。
        context.GetEndpointRouteBuilder().MapGet("/module-mapped", () => "mapped during module initialization");
        return ValueTask.CompletedTask;
    }
}

/// <summary>对应配置节 Sample，启动时校验。</summary>
public sealed class SampleOptions
{
    /// <summary>问候语模板，由 <c>Sample:Greeting</c> 配置，长度受启动校验约束。</summary>
    public string Greeting { get; set; } = "Hello from Motte";
}
