# 模块开发指南

一个业务模块（订单、库存、工单……）该写哪些文件、哪些事**不用写**。规则全部来自代码里的约定扫描与源生成器，不是建议的写法：违反约定不会报错，只会**静默不生效**，所以这份清单当检查表用。

离线可跑的最小宿主见 [`samples/Motte.Sample`](../samples/Motte.Sample/README.md)；框架自身的模块（`src/Motte.Settings.QuickSql` 等）就是最贴近的范例。

## 一个模块最少要写的东西

```
Shop.Orders/
  Shop.Orders.csproj
  OrdersModule.cs              # 只有 DependsOn，往往一行就能收工
  OrdersDbContext.cs           # 每模块一个会话
  Order.cs …                   # 实体
  IOrderAppService.cs          # 应用服务契约 = 端点的输入
  OrderAppService.cs
  Migrations/2026_12_08__add_orders.sql   # 需要脚本时（嵌入资源）
```

`Shop.Orders.csproj` 引 `Motte.AspNetCore`（含 HttpApi 侧）与 `Motte.QuickSql`（持久层）就够了——端点与映射是编译期生成的，不是运行时反射，而生成器装在 `Motte.AspNetCore.HttpApi.Abstractions` 这颗包的 `analyzers/dotnet/cs/` 里（`Motte.AspNetCore` 依赖它，装 `Motte.AspNetCore` 同样会传递获得）。按层拆项目时，`*.Application.Contracts` 只引 `Motte.AspNetCore.HttpApi.Abstractions` 承载契约与路由元数据，不再引 `Motte.AspNetCore` 或 ASP.NET Core 运行时；`*.HttpApi` 引 `Motte.AspNetCore` 并引用本模块的 `*.Application.Contracts`，生成器会在 `*.HttpApi` 程序集里扫描该契约程序集并生成 `Map<ContractAssembly>ApplicationEndpoints()`（例如 `MapOrdersApplicationContractsApplicationEndpoints()`），契约程序集本身不产出映射代码。装包即生效，**不要**再写 `dotnet add package Motte.Generators`：那颗 ID 从没上架，只会得到 NU1101。只有本仓内部的工程（还有想额外带上一代生成器的宿主）才用 `<ProjectReference Include="..\Motte.Generators\Motte.Generators.csproj" OutputItemType="Analyzer" ReferenceOutputAssembly="false" />`，因为工程引用不会像包那样自动带 analyzer。签名不合规矩时生成器给的是编译错误（`MOTTEAPI001`/`003`），不是静默少一条路由；`*.HttpApi` 没有直接引用本模块的 `*.Application.Contracts` 时报 `MOTTEAPI008`。

业务模块里只要声明了 `[Table]` 实体，还要自己也引一颗 `QuickSql.Generators`（版本与本仓的 `QuickSql.*` 对齐）：QuickSql 12 起实体元数据只来自源生成器，缺这颗引用时编译能过，第一次走 ORM 才会报“实体不在生成事实册里”。它还会生成一个无 XML 注释的公共持有类型，开 `TreatWarningsAsErrors` 的工程需同时把 `CS1591` 加进 `NoWarn`。`MotteReleaseConsistencyTests` 扫 `src/` 守卫这条引用。

### 1. 模块类

```csharp
[DependsOn(typeof(MotteQuickSqlModule), typeof(MotteUowModule))]
public sealed class OrdersModule : MotteModule;
```

空类是合法的，也是最常见的形态：`MotteSettingsQuickSqlModule` 就是这样一颗（"加这个模块本身就是全部注册"）。需要动手时才覆写阶段：`PreConfigureServices` 里不许解析容器；`ConfigureServices` 是唯一能改 `Services` 的阶段；应用级装配放 `OnApplicationInitializationAsync`——需要 middleware 或模块端点时用 `Motte.AspNetCore` 的 `context.GetApplicationBuilder()` / `context.GetEndpointRouteBuilder()`，宿主在 `UseMottePipeline()` 之后、启动前 `await app.InitializeMotteApplicationAsync()`，模块初始化才能在管线尚可组装时拿到这些 builder（不调用仍由 hosted service 在启动时初始化，此时拿不到）。宿主只在自己的根模块上 `[DependsOn(typeof(OrdersModule))]`，`AddMotteApplication<TRoot>` 按依赖图排序执行。

### 2. 会话与实体

每模块一个 `MotteDbContext` 派生类，暴露 `DbSet<T>`；**派生自 `MotteDbContext` 的类由扫描自注册**，不用写一行 `AddScoped`。它同时是工作单元参与方，`SaveChangesAsync` 会先套租户/审计约定再保存，并在没有工作单元时自己冲刷变更集。

实体侧的硬约定：

- 主键 `long` 时声明 `IEntity<long>`，并写 `[Key] [QuickColumn(IsIdentity = TriState.No)]`——id 由雪花在写之前分配，不是库自增。也可以直接继承 `Motte.Ddd.Domain` 的 `Entity<TKey>` / 审计基类 / `AggregateRoot<TKey>`：基类已带应用给号的主键；聚合根通过 `AddLocalEvent`/`AddDistributedEvent` 收集事件，`MotteDbContext.SaveChangesAsync` 会在保存成功后按顺序交给事件总线（本地事件在 UoW 提交前事务内，分布式事件经 Outbox 同事务落行），未注册对应总线时明确抛错。
- 需要租户隔离就实现 `ITenantEntity`，需要软删就 `ISoftDelete`，需要审计列就 `ICreationAudited`/`IModificationAudited`/`IFullAudited`；这些接口同时是过滤、改写、落戳的开关。
- **唯一性不要用可空 `TenantId` 列表达**，用框架维护的非空 `OwnerKey`（`t:{tenantId}` 或 `host`）与归一化名字组复合唯一索引，否则各库对 `NULL` 的唯一语义不一致。
- **复合索引名会顶到库上限**：QuickSql 生成 `IX_<表>_<列…>`，MySQL 64 / PostgreSQL 63 就截断或拒建。框架侧靠 `MotteSchemaNamingTests` 全仓守卫，业务模块同理——表名和列名加起来别超过那个数，超长就缩短表名（例如应用层的 `SparkPermissionGrantRow` 映射为短表 `SparkGrant`）。

### 3. 结构、脚本、种子

三件事各有入口，顺序固定为 **schema 对齐 → SQL 脚本 → 种子**，全在 `MotteDbMigrator.RunAsync` 里，一次一个贡献者一个 scope/工作单元：

| 要做什么 | 写什么 | 注意 |
| --- | --- | --- |
| 让实体进结构同步 | `IQuickSqlSchemaContributor.RegisterEntities(orm)` | 扫描自动收集，无需注册 |
| 数据修复、拆列、回填 | `IMotteSqlMigrationContributor` 或嵌入资源 `{RootNamespace}.Migrations.{Version}__{name}.sql` + `AddMotteSqlMigrations<TModule>()` | 按目标库**各跑一遍**并记校验和；改历史脚本直接拒；脚本按语句分发（虚谷上一批只执行第一条）；MySQL 与虚谷的 DDL 隐式提交，脚本必须写成可重复执行（`CREATE TABLE IF NOT EXISTS`），PostgreSQL 失败则整份回滚 |
| 初始数据 | `IDataSeedContributor`（`Name` + `Version` + `SeedAsync`） | 版本行与种子同事务，中断后从失败那个版本继续 |

### 4. 端点

把契约接口写成 `IOrderAppService : IApplicationService`，方法上的路由/幂等/限流用属性表达（`[MotteRoute]`、`[MotteIdempotent]`、`[MotteRateLimit]`、`[MotteApiOperation]`），`[Authorize]` 写在接口上会被继承。`IApplicationService` 既可以来自 `Motte.AspNetCore.HttpApi`，也可以来自 `Motte.Ddd.Application.Contracts`（`Motte.Application.Services`）；生成器两者都识别。**接口不派生 `IApplicationService` 就没有端点**——生成器给诊断而不是静默跳过。DTO 上的 DataAnnotations 会被递归校验并回结构化 400，标量参数上的校验特性同样进端点。契约放在独立的 `*.Application.Contracts` 时，映射方法生成在 `*.HttpApi` 程序集里，由该模块的 `HttpApiModule.OnApplicationInitializationAsync` 通过 `context.GetEndpointRouteBuilder().Map...ApplicationEndpoints()` 注册。

应用层可直接继承 `Motte.Ddd.Application` 的 `ApplicationService` / `ReadOnlyAppService` / `CrudAppService`：基类通过属性注入的 `LazyServiceProvider`（`IMotteLazyServiceProvider`，按服务实例缓存解析结果，由容器在构造后注入）提供当前租户/用户、UoW、ID 生成、`CheckPolicyAsync`（基于 `IMottePermissionChecker`，拒绝时抛 `MotteForbiddenException`）以及 `Map`/`Map(source, destination)`；映射与就地更新分别通过 `IMotteObjectMapper<,>`、`IMotteObjectUpdater<,>` 由 Mapperly 编译期生成并注册。DTO 与分页输入来自 `Motte.Ddd.Application.Contracts`（审计字段采用 Motte.Data 的 `CreationTime`/`CreatorId`/`ModificationTime`/`ModifierId`/`IsDeleted`/`DeletedAt`），分页扩展 `PageBy` 面向 QuickSql `IQuery<T>`。

生成的端点默认进工作单元（`Motte:HttpApi` 那节可全局调，`[MotteUnitOfWork]` 可单端点覆写）。

### 5. 选项

```csharp
public sealed class OrdersOptions { public int MaxLines { get; set; } = 200; }
// 模块里：
context.Bind<OrdersOptions>();                  // 读根节 Orders
context.Bind<OrdersOptions>("Shop:Orders");     // 想换节名就点名
```

节名由类型名推导，而推导规则只对 `Motte` 前缀分组：业务模块的 `OrdersOptions` 落在根节 `Orders`，不会自动进 `Motte:`。要挪位置就传显式节名（框架自己也这么干，`MotteRedisCachingOptions` 显式绑到 `Motte:Caching:Redis`）。`Validate` 配 `ValidateOnStart`：配错在启动时就报，不留到第一个请求。宿主随后 `Configure<OrdersOptions>(...)` 的回调始终赢过配置。

## 不用写的东西

- **手写 DI**。契约上带 `[MotteCollectionContract]` 的收集合服务（权限 provider、租户解析贡献者、种子/结构贡献者、保留参与方、管线贡献者、`IMotteDependencyProbe`…）由扫描登记；`I` + 实现名精确匹配的注册为单服务；顺序敏感用 `[MotteRegisterServices(Order = n)]`，生命周期冲突在组合期抛。
- **健康探针的接线**。模块要让自己被 `/health/ready` 问到，只需实现 `IMotteDependencyProbe`（`Name` + 一次廉价读）：宿主调 `MapMotteHealthEndpoints()` 就收集到全部贡献者，返回体只出现探针名，你写的失败文本进日志。别在探针里建表、迁移或重试到底——它在每次负载均衡轮询里跑。**例外**：探针问的依赖是可选的（没配连接串就不该被问），别靠扫描——扫描按程序集闭包收，宿主只是引用了你的包也会被登记。照 `MotteQuickSqlProbe` 那样标 `[MotteRegisterServices(Ignore = true)]`，在依赖真正注册的那一刻登记。
- **宿主里的注册样板**。`AddMotteApplication<TRoot>()` 之后，`builder.Services` 一行数据访问代码都不必写：QuickSql 可由 `Motte:QuickSql` 配置装配，缓存 provider 由宿主选一颗（`Motte.Caching.QuickRedis`）。
- **`Use...` 排序**。自带 middleware 的包各交一个 `IMottePipelineContributor`，宿主一行 `app.UseMottePipeline()`。模块初始化里经 `GetApplicationBuilder()` 加的 middleware 落在全部框架步骤之后，适合模块自己的附加处理；要卡在认证、租户、限流之间仍走贡献者。

## 什么时候必须显式注册

框架自己那条规则同样对业务模块生效：**显式注册优先于约定**。要替换框架默认（例如自己的 `ICurrentUser`），用 `ReplaceFrameworkDefault` 那对占位接口，别指望扫描覆盖你；只替换自己登记过的东西。歧义（同一契约两个候选且没有名字匹配）在组合期抛，不赌顺序。

启动诊断看 `MotteConventionReport`：它列出扫描到底登记了什么，"配置了却没生效"九成能在这里看出来。

## 一个模块该带的测试

离线为主（SQLite 临时库自建自删），需要真依赖的用例连不上靶就 skip（口径见 [testing.md](./testing.md)）。至少覆盖：跨租户读/写/批量/原生 SQL 每种暴露写路径、软删同时改读写两侧、结构同步重跑幂等、种子版本中断续跑、端点工作单元的失败回滚与 `CommitOnRejection` 边界。框架册的 `MotteSchemaNamingTests` 那种全仓守卫值得照抄一份到业务仓——索引名越界的失败方式（MySQL 拒建、PG 悄悄截断）只会在真库上现形。
