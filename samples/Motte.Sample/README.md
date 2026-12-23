# Motte quick-start 示例

最小可运行的 Motte Web 宿主：**不需要数据库、Redis 或 JWT 密钥**，`dotnet run` 就能起来。目的是展示组合方式，不是展示全部模块。

## 运行

```bash
dotnet run --project samples/Motte.Sample/Motte.Sample.csproj
# 想换端口：ASPNETCORE_URLS=http://127.0.0.1:5080 dotnet run --project samples/Motte.Sample/Motte.Sample.csproj
```

然后试几个端点：

| 端点 | 看什么 |
| --- | --- |
| `GET /ping` | `MotteResult<T>.Success(...)` + `ToApiResult` 产出的统一成功 envelope |
| `GET /who` | correlation id、当前租户（未选租户时为 `host`）、trace id |
| `GET /greeting` | `Sample:Greeting` 绑定出来的 Options 值 |
| `GET /api/hello/{name}` | **编译期生成的端点**：契约派生 `IApplicationService`、方法带 `[MotteRoute]` 与 `[FromRoute]`，`Program.cs` 里那句 `MapMotteSampleApplicationEndpoints()` 由生成器产出 |
| `POST /api/hello` | `[FromBody]` 绑定 + `[Required]`：`{"text":""}` 直接得结构化 400，业务方法不会被调到 |
| `GET /boom` | 抛异常，由 `UseMottePipeline()` 的异常中间件写成错误 envelope（500） |
| `GET /module-mapped` | 根模块在 `OnApplicationInitializationAsync` 里经 `context.GetEndpointRouteBuilder()` 映射的端点 |

带 `X-Correlation-Id` 请求头访问 `/who`，可以看到该 id 被沿用到响应中。

## 这个示例演示了什么

- **薄启动入口**：`Program.cs` 只创建宿主、指定唯一根模块、构建并运行；组合写在 `SampleHostModule`。
- **模块图**：`[DependsOn(typeof(MotteAspNetCoreModule))]` 把校验、安全、多租户和 Web 层按依赖顺序带进来；不需要的 provider 一概不引用。
- **管线**：`UseMottePipeline()` 一行排好中间件；可选步骤按宿主注册了什么服务自动启用。`await app.InitializeMotteApplicationAsync()` 把模块初始化提前到启动前，模块可以在初始化里拿到 `IApplicationBuilder`/`IEndpointRouteBuilder` 加 middleware 或映射端点（`/module-mapped` 就是这样来的）。
- **响应约定**：`MotteResult` / `MotteApiEnvelope` 统一成功与失败的形状；异常不回传堆栈。
- **端点靠编译期生成**：`IHelloAppService` 派生 `IApplicationService`，方法写 `[MotteRoute]` 与绑定属性，`Motte.Generators` 展开成 Minimal API；实现类 `HelloAppService` 一行 `AddScoped` 都没写，靠 `AddMotteApplication` 的约定扫描登记（`I` + 实现名）。本示例在仓内，所以 `Motte.Sample.csproj` 点名了一次 `Motte.Generators` 作为 analyzer——**外部项目不需要**，装 `Motte.AspNetCore` 就自带生成器（见 `docs/module-guide.md`）。
- **Options**：`AddMotteOptions<SampleOptions>(configuration)` 绑定 `Sample:Greeting` 并在启动时校验，配置非法则拒绝启动。

生产用法还要接持久层（QuickSql）、缓存 provider（QuickRedis）、认证授权与审计，按 README 的能力清单逐项加模块；本示例刻意不接这些，保证离线可跑。
