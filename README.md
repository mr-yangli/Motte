# Motte

.NET 11 的模块化单体框架：一个进程里按业务模块分房间，模块装配、多租户隔离、权限、认证、审计、缓存、设置与数据迁移各自成包、可单独取用。名字取自 motte-and-bailey 的 motte——土丘上的主堡，四周的外郭院落围着它：一个内核，加一圈各司其职的模块。

MIT 协议。变更记录见 [`CHANGELOG.md`](CHANGELOG.md)，设计文档见 [`docs/architecture.md`](docs/architecture.md)，配置项对照见 [`docs/configuration.md`](docs/configuration.md)，新增业务模块照 [`docs/module-guide.md`](docs/module-guide.md) 走，测试口径见 [`docs/testing.md`](docs/testing.md)，剩余条目见 [`docs/todo.md`](docs/todo.md)。

## 适合什么

- 单体重写或单体演进，但要求模块边界是**编译期与部署期都真实存在**的，而不只是文件夹。
- 一套代码同时服务多租户：租户既可以是共享库里的一个 `TenantId` 列，也可以是每租户一座独立数据库。
- 已经决定不用 EF Core，而用链式/源生成风格的 ORM（本框架的持久层建在 [QuickSql](https://github.com/mr-yangli/QuickSql) 之上，缓存建在 [Quick.Redis](https://github.com/mr-yangli/QuickRedis) 之上）。
- 需要能查、能追溯、能脱敏的业务审计，而不是把审计当成诊断日志的别名。

不需要 Web 的场合：`Motte.Core`、`Motte.Data`、`Motte.Uow`、`Motte.Settings` 等都能在作业/消息宿主里单独用，`Motte.AspNetCore.*` 才是 HTTP 侧。

## 安装

```bash
dotnet add package Motte.Core
dotnet add package Motte.AspNetCore
dotnet add package Motte.Authentication.Jwt
dotnet add package Motte.QuickSql          # 持久层约定与工作单元
dotnet add package Motte.AuditLogging
dotnet add package Motte.Settings.QuickSql
dotnet add package Motte.Localization
dotnet add package Motte.Caching.QuickRedis # 缓存 provider：由宿主选择
dotnet add package Motte.DistributedLocking.QuickRedis # 分布式锁 provider：由宿主选择
dotnet add package Motte.BlobStoring.Minio       # 对象存储 MinIO provider：按需选择
dotnet add package Motte.BlobStoring.Aliyun      # 对象存储阿里云 OSS provider：按需选择
dotnet add package Motte.Sms.Aliyun             # 阿里云短信 provider：按需选择
dotnet add package QuickSql.Providers.PostgreSql  # 数据库驱动由应用侧自装
```

包名与命名空间同名，都是一个词：装 `Motte.Authentication.Jwt`，写 `using Motte.Authentication.Jwt;`。例外是 `Motte.Core`——它的类型在 `Motte.Modularity` / `Motte.Options` / `Motte.Results` / `Motte.Conventions` / `Motte.Id` 下；DDD 分层包按层命名空间组织：`Motte.Ddd.Domain[.Shared]` 在 `Motte.Domain.*`，`Motte.Ddd.Application[.Contracts]` 在 `Motte.Application.*`（§4.1 把内核按能力命名空间定为约定）。1.0.0 曾上架二十七颗 `Motte.*`；1.2.0 移除 `Motte.Identity`，1.3.0 新增 `Motte.Ddd.Domain`，1.4.0 新增 `Motte.Ddd.Domain.Shared`、`Motte.Ddd.Application.Contracts`、`Motte.Ddd.Application`，1.5.0 新增 `Motte.AspNetCore.HttpApi.Abstractions`，1.5.3 新增 `Motte.Idempotency.QuickRedis`，1.5.4 新增 `Motte.Localization` 与 `Motte.Localization.Abstractions`，1.7.0 新增 `Motte.DistributedLocking` 与 `Motte.DistributedLocking.QuickRedis`，1.8.0 新增 `Motte.BlobStoring.Minio` 与 `Motte.BlobStoring.Aliyun`，1.9.0 新增 `Motte.Sms` 与 `Motte.Sms.Aliyun`（当前四十五颗），发包口径与实测教训见 [`docs/architecture.md` §4.2](docs/architecture.md)。
名字改过一次是不得已——nuget.org 把 `Atrium.*` 整批 ID 预留了（页面 404、搜索无同名包，推送仍得 409
“The package ID is reserved”），而”查得到空位”在画廊上并不等于”允许你用”，只能推一颗才知道。更早的 `Spark.*`
同样因为被占用而放弃。所以现在的口径是：一个词，包名 = 命名空间 = 仓库名。

## 快速上手

一个根模块声明它组合哪些能力，`AddMotteApplication<T>` 负责按依赖顺序执行配置阶段：

```csharp
[DependsOn(
    typeof(MotteAspNetCoreModule),
    typeof(MotteMultiTenancyModule),
    typeof(MotteAuthorizationModule),
    typeof(MotteAuditLoggingModule),
    typeof(MotteSettingsQuickSqlModule))]
public sealed class ShopHostModule : MotteModule;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddMotteApplication<ShopHostModule>();
builder.Services.AddMotteQuickSqlOrm(DbKind.PostgreSQL, connectionString, options =>
{
    options.SchemaSync = SchemaSyncPolicy.None;   // 生产库不在请求启动路径上自动改结构
    options.WorkerId = configuration.GetValue<int>("Snowflake:WorkerId");
});
builder.Services.AddMotteRedisCache(configuration["Redis:Endpoint"]); // 缓存 provider 由宿主接入
builder.Services.AddControllers().AddMotteJsonOptions();

var app = builder.Build();

app.UseRouting();
app.UseAuthentication();
app.UseMotteTenantResolution();
app.UseAuthorization();
app.UseMotteAuditLogging();
app.UseMotteIdempotency();
app.UseMotteExceptionHandler();
app.MapControllers();
app.Run();
```

模块作者不需要写一串 `AddScoped`。`AddMotteApplication` 在模块配置阶段之后扫描根模块程序集的引用闭包，按三条约定登记：契约上带 `[MotteCollectionContract]` 的收集合服务（权限 provider、租户解析贡献者、种子贡献者、schema 贡献者等）；`I` + 实现名精确匹配的注册为单服务；派生自 `MotteDbContext` 的注册自己。生命周期与顺序的例外写在类上（`[MotteRegisterServices]`），宿主或模块的手写注册始终优先，歧义在组合期抛而不是等运行期赌顺序。

可运行的离线 quick-start 见 [`samples/Motte.Sample`](samples/Motte.Sample/README.md)：不接数据库和 Redis，`dotnet run` 即可验证模块组合、`UseMottePipeline()`、统一 envelope、`IApplicationService` 的编译期端点生成与 Options 启动校验。

## 能力一览

| 包 | 负责什么 |
| --- | --- |
| `Motte.Core` | 模块图与生命周期、Options 启动校验、`MotteResult`/`MotteError`、约定注册扫描、框架侧 `Meter`/`ActivitySource` 与 `IMotteDependencyProbe`（§12.3） |
| `Motte.Security` | 当前用户抽象、显式执行主体、correlation id |
| `Motte.Data` | 实体审计列、软删除、数据种子契约与运行器 |
| `Motte.Ddd.Domain` | 实体/聚合根基类（含租户名称审计基类）、值对象、并发戳、聚合领域事件、ORM 中立仓储契约（`Motte.Domain.Repositories`）、`DomainService`、实体变更事件/ETO 映射/`EntitySynchronizer` |
| `Motte.Ddd.Domain.Shared` | 分布式实体事件 ETO（创建/更新/删除）、事件选择器及配置扩展、ETO 映射选项与 `IEntityToEtoMapper` 契约 |
| `Motte.Ddd.Application.Contracts` | 实体与审计 DTO、分页输入/结果（`PagedResultDto` 等）、`IApplicationService` 与 CRUD 服务接口 |
| `Motte.Ddd.Application` | `ApplicationService`、只读/CRUD 应用服务基类（详情读取默认不跟踪）、授权检查与映射/更新帮助方法、QuickSql `PageBy` |
| `Motte.Uow` | 显式工作单元契约，含 pre/post commit 相位 |
| `Motte.QuickSql` | scoped ORM 装配、仓储实现、强制租户过滤、写侧租户守卫、审计列/名称落写、保存后实体变更事件触发、`MotteDbMigrator` |
| `Motte.MultiTenancy[.Abstractions]` | 租户解析贡献者链与 fail-closed 解析 |
| `Motte.Authorization[.Abstractions]` | 权限目录、值 provider、按主体的代次化缓存与失效、资源级授权 |
| `Motte.Authentication.Jwt` | 签发与 Bearer 校验（`kid` 轮换、锁死 HS256）；不依赖 AspNetCore/Scalar/OpenAPI；身份模型与登录/刷新/登出端点由应用层承接 |
| `Motte.Caching[.QuickRedis]` | provider 中立的缓存契约（键管理/Hash/Set/ZSet）与其 QuickRedis 实现 |
| `Motte.DistributedLocking[.QuickRedis]` | provider 中立的分布式锁契约（`TryAcquireAsync` → 句柄 `Name`/`IsLost`/`HandleLostToken`、属主令牌释放）与其 QuickRedis provider（`SET NX PX` 获取、Lua 比较删除与续期、看门狗默认开）；只保证单 Redis 主节点下的互斥（[distributed-locking.md](docs/distributed-locking.md)） |
| `Motte.Settings[.QuickSql]` | 声明式设置与覆盖链：用户 → 租户 → 主机 → 部署配置 → 默认，敏感项不回显 |
| `Motte.AuditLogging` | 四类审计记录（操作/动作/变更/错误）、按名脱敏、与业务同事务提交 |
| `Motte.EventBus.[Abstractions|Local]` | 领域事件与工作单元相位绑定 |
| `Motte.Idempotency[.QuickSql|.QuickRedis]` | `Idempotency-Key` 存储契约；QuickSql 与业务写同事务提交，QuickRedis 以单键 Lua 原子状态转换跨节点共享（有工作单元时提交后再落完成记录，不与业务写同事务） |
| `Motte.AspNetCore.HttpApi.Abstractions` | 应用服务/路由/幂等/限流/工作单元元数据契约，不依赖 ASP.NET Core 运行时 |
| `Motte.AspNetCore[.Crypto|.AuditLogging|.Scalar]` | 统一 envelope、全局异常处理、幂等中间件、可选 API 加解密（RSA 协商 + AES-GCM 请求/响应 + 登录密码字段 RSA）、OpenAPI/Scalar（检测到 Bearer 认证时补充 JWT 文档安全方案）、`MapMotteHealthEndpoints()` 的 liveness/readiness |
| `Motte.Generators` | 编译期动态 API endpoint、每模块数据库上下文与对象映射注册生成。**不单独安装**：它作为 analyzer 随 `Motte.AspNetCore.HttpApi.Abstractions`（`Motte.AspNetCore` 通过依赖它传递获得）与 `Motte.ObjectMapping.Mapperly` 进来；拆层时 `*.Application.Contracts` 只引 `HttpApi.Abstractions` 声明契约，端点映射在 `*.HttpApi` 程序集生成 |
| `Motte.DynamicProxy` | `[MotteProxy]` 编译期接口代理、`IMotteProxyInterceptor` 与 `MotteProxyInvocation`；拦截器由宿主显式注册与排序；独立代理生成器 `Motte.DynamicProxy.Generators` 随本包分发 |
| `Motte.BlobStoring[.QuickSql|.Minio|.Aliyun]` | 对象存储：服务端生成 key、按元数据行裁决授权、provider 能力声明；本地 provider 离线可用，MinIO 与阿里云 OSS provider 已落地（含可选 STS 临时凭证），活靶用例默认跳过（[object-storage.md](docs/object-storage.md)） |
| `Motte.Sms[.Aliyun]` | 短信：provider-neutral 契约（单号码、模板码/参数、用途、幂等/关联 ID、发送与回执查询、稳定错误码与共享校验）与阿里云 Dysmsapi provider（`SendSms`/`QuerySendDetails`、错误映射、有界退避重试、可选探活号码与 `IMotteAliyunSmsClientFactory` 覆盖）；契约模块不注册默认 sender，无真实阿里云账号活靶（[sms.md](docs/sms.md)） |
| `Motte.Validation` / `Motte.ObjectMapping[.Mapperly]` | DataAnnotations 与自定义校验器；显式映射/就地更新契约（`IMotteObjectMapper`/`IMotteObjectUpdater`）与源生成映射 |
| `Motte.Localization[.Abstractions]` | 命名资源（模块内嵌 JSON）、文化解析与回退、当前执行流文化、请求文化中间件贡献者与本地化错误消息 |

## 已知的边界

以下不是"没做完就藏着"，而是明确写下来的当前口径，细节见设计文档对应章节：

- 实体主键由外部包 `QuickId` 分配（雪花），所以本框架的还原面横跨两家仓：`QuickId 11.0.0` 与二十七颗 `Motte.*` 同日上架，29 条依赖已逐颗探通。**发布面核对不能只比包内哈希**——哈希查不出"依赖不存在"这种缺口（见 §4.2）。
- 注册只有反射式约定扫描这一条路径。AOT/裁剪是**预留 profile**：v1 不要求，也不作支持声明；启用时需连同源生成清单、跨程序集聚合与 publish 冒烟一起落地（§12.2）。
- 结构同步只对齐实体契约；**需要脚本的变更走 `AddMotteSqlMigrations`**：嵌入资源版本化脚本 + 校验和，按目标库记录与重跑（§5.4）。MySQL 的 DDL 隐式提交，那条库上的脚本必须写成可重复执行。
- 角色成员关系经 access token 声明进入权限判定，因此移除角色的最迟生效窗口是 access token 寿命；权限缓存另有代次化失效，但两者是独立的闸（§8）。
- 每租户独立数据库：保留轮已覆盖自带库的租户（一次通过逐个库删除），迁移入口的真多库连接选择仍只有水合与 fail-closed 断言。
- 管线由 `UseMottePipeline()` 一行组合，含转发头与相关性两步。转发头默认不开且必须点名代理——不点名就等于全信，限流与匿名幂等分区会被调用方自选（§6.2.1）。
- 可观测性只到框架侧：`Motte` 这颗 `Meter`/`ActivitySource` 有七个仪器（§12.3 的表），指标标签一律低基数——租户、用户、路由、相关性 id 进日志与 Activity，不进指标。队列深度、job 延迟、慢查询这些要等 Phase 5 的对应模块；`Motte.AspNetCore.Serilog` 从没建过，日志后端由宿主的 `Microsoft.Extensions.Logging` 决定。
- 健康端点：`/health/live` 只看进程，`/health/ready` 跑注册进来的 `IMotteDependencyProbe`；响应只说状态与失败的探针名，原因写在日志，两个端点都不进审计。
- 对象存储这一族提供契约 + 本地 provider（`Motte.BlobStoring` 内置 `local`）+ 元数据落库 + MinIO / 阿里云 OSS provider：默认授权只放行创建者本人（要放宽由业务贡献 `IMotteBlobGrantEvaluator`），跨租户与非创建者一律 `Blob.NotFound` 而不是"存在但禁止"。MinIO 与 OSS provider 的签名与存储路径已有离线用例（模拟 SDK/HTTP 线协议与假 `IOss`），但**没有在真实 MinIO / OSS 桶上跑过活靶**；`SignedReadUrls` 能力位按实现声明，私有桶默认、真实预签名 URL、分段上传与 STS AssumeRole 仍待活靶确认（见 [docs/object-storage.md](docs/object-storage.md)）。
- 短信只到「契约 + 阿里云 provider」：`Motte.Sms` 不注册默认/空 sender，`Motte.Sms.Aliyun` 提供发送、回执查询、稳定错误映射、有界重试与可选探活。幂等键只透传到阿里云 `OutId`，**阿里云不按它去重**，重复发送风险由调用方/Outbox 承担；Outbox 调度、发送状态持久化、应用层同意/退订/有效期/频控与回执回调 endpoint 未纳入本包；**没有真实阿里云短信账号活靶**，模板/签名审批、配额与送达需在目标账号验证（见 [docs/sms.md](docs/sms.md)）。
- **请求大小上限交给服务器**，不做中间件：413 在管线之前由传输层抛出，再包一层只会和 Kestrel 的配置互相抵消；端点级例外用 `[RequestSizeLimit]`/`[DisableRequestSizeLimit]`。
- 模块只替换自己登记过的占位实现（`TryAddFrameworkDefault`/`ReplaceFrameworkDefault`）：宿主显式注册的 `ICurrentUser`、`IPermissionGrantStore`、`ITenantMemberValidator` 不会被框架盖掉（§3.4）。
- 生成的端点默认进工作单元；隔离级别默认 `Unspecified`，因为命名级别是要求而不是提示——存储不支持时直接拒绝开事务（§9.3）。
- 数据保留：清理默认开启，但只删确定是垃圾的两类；审计日志除非显式设 `AuditLogRetention` 否则一条不删。多副本靠 `MotteRetentionLease` 租约轮流跑，不是每副本各扫一遍（§11.7）。
- 分布式锁只到「契约 + QuickRedis provider」：不提供内存/Local provider（多副本下会静默各锁各的），本轮也不提供 `Motte.DistributedLocking.QuickSql`；现有 `IMotteRetentionGate` 与 Outbox/Inbox 租约仍是 QuickSql 行租约，不经 Redis。只保证单 Redis 主节点下的互斥——异步主从切换窗口内可能短暂双持，关键写入仍需数据库唯一约束/幂等兜底；锁不可重入、不保证公平，名字是全局键（§11.8）。
- 默认仓储按 ABP 口径自动发布（注入 `IRepository<TEntity, TKey>` 即可用，通用契约在 `Motte.Domain.Repositories`、默认实现与查询形状属于 QuickSql）：排序传字符串、没有 `includeDetails`、没有 object 键别名、不提供硬删；详情读取可用 `tracking: false` 显式跳过跟踪（§5.4）。
- 审计日志的删除只发生在本应用设了保留期的那些行上；`IMotteAuditLogWriter` 之外没有第二套写入口（§11.1.1）。
- 跨租户数据访问只有 `IMotteCrossTenantScope.RunAsync` 会挂起租户过滤与写闸，它会写一条 warning 级日志；`RunForTenantAsync` 保持隔离。
- MySQL 等默认排序规则大小写不敏感，设置名与种子名靠声明期的不区分大小写查重兜底，而不是依赖库的排序规则。

## 构建与测试

```bash
dotnet build Motte.slnx -c Release
dotnet test tests/Motte.Core.Tests/Motte.Core.Tests.csproj
```

测试是离线可跑的：SQLite 用临时库自建自删。需要真 Redis 的用例（跨实例权限失效、Hash/Set/ZSet 语义）在连不上靶时自动跳过，配置见 [`docs/testing.md`](docs/testing.md)。

## 许可

MIT，见 [LICENSE](LICENSE)。
