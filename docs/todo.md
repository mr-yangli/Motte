# Motte 实施待办清单

按架构阶段跟踪功能实现进度。设计与工程约束见 [architecture.md](./architecture.md)；每项功能需按其中的代码审查、验证、注释和提交要求完成。

## 已完成

- [x] 建立 .NET 11 解决方案及 Core、Validation、ObjectMapping、ASP.NET Core 项目骨架。
- [x] 实现模块依赖图、依赖顺序及循环依赖检查。
- [x] 实现模块服务配置阶段、异步启动/关闭生命周期和 Host 托管。
- [x] 实现 `AddMotteOptions<TOptions>`、默认 section 名推导、显式 section 覆盖和启动期校验。
- [x] 实现 `MotteError` / `MotteResult<T>` 基础结果契约。
- [x] 实现统一 HTTP envelope、应用结果映射和全局异常处理。
- [x] 实现显式强类型对象映射契约、scoped DI 注册及重复映射检测。
- [x] 新增 `Motte.ObjectMapping.Mapperly`，生成 Mapperly 实现与按程序集命名的编译期注册扩展（`Add{Assembly}ObjectMappers()`，避免跨模块同名符号 CS0121）。
- [x] 启用 `runtime-async=on` 默认编译特性。
- [x] 测试册升级到 xUnit v3 + Microsoft.Testing.Platform（`global.json` 的 `test.runner` 开关、真靶缺失时报 skip、运行口径见 [testing.md](./testing.md)）。

## Phase 2 — HTTP API、映射、验证与 Scalar

- [x] 实现首版应用服务 API 源生成器、显式路由/参数绑定、统一响应和授权元数据；跨程序集 endpoint 聚合仍待完善。
- [x] 集成 Mapperly 对象映射源生成器及其编译期映射诊断。
- [x] 建立 DataAnnotations/自定义验证器抽象、执行服务和结构化 400 错误映射。
- [x] 将验证服务接入动态 API 生成管线，递归验证嵌套对象/集合并返回稳定成员路径。
- [x] 实现可选请求/响应载荷加解密及协议安全测试。
- [x] 实现模块化 OpenAPI 聚合和 Scalar UI。
- [x] 基于 ASP.NET Core 实现限流 policy、endpoint 幂等键 middleware/provider 契约、统一 HTTP 错误 envelope；QuickSql/UoW 原子持久化仍待接入。

## Phase 3 — 安全、身份、授权与多租户

- [x] 建立 `Motte.Security` 的 `ICurrentUser` 契约、匿名默认值及只读取已认证 claims 的 ASP.NET Core scoped 实现。
- [x] 实现用户、角色、权限和 refresh token 数据模型及服务（QuickSql 表、PBKDF2-SHA256 内嵌迭代数的散列、锁定/禁用、`OwnerKey` 复合唯一索引）。
- [x] 实现 JWT Bearer 接入、自定义 token 签发与 refresh token 生命周期（kid 轮换、HS256 锁算法、单次轮换与 family 重放撤销、生成的 login/refresh/logout 端点与 OpenAPI security scheme）。
- [x] 实现权限策略、资源授权及后台作业显式执行主体上下文。
- [x] 实现租户解析、验证、上下文及共享库/独立库路由策略。
- [x] 覆盖跨租户读取、链式更新/删除、跟踪保存与每租户独立库路由的边界测试。
- [x] 覆盖批量写与原生 SQL 旁路的租户策略与测试（`UpdateRange` 跨租户被拒；`orm.Ado` 不继承过滤器已由测试固定，规则是手写语句必须自带租户谓词）。
- [x] 为 host 管理/迁移提供显式受控的跨租户执行 API（`IMotteCrossTenantScope`：用途必填、审计日志、专用无过滤 scope、拒绝重入）。

## Phase 4 — QuickSql、UoW、事件、审计与设置

- [x] 实现 QuickSql ORM / 模块数据库上下文（`MotteDbContext`）注册。
- [x] 仓储与各类扩展点改为约定扫描自动注册（见 §3.4）：`AddMotteApplication` 在模块配置阶段之后扫描根模块程序集的引用闭包，按三条规则登记（集合契约 `[MotteCollectionContract]`、`I`+实现名的单服务匹配、`MotteDbContext` 派生自注册），先启动的显式注册优先、歧义在组合期抛、结果作为 `MotteConventionReport` 供启动诊断。已摘掉 Identity/Authorization/Jwt/AuditLogging/Idempotency.QuickSql/AspNetCore 的 20 条手写注册；顺序敏感的贡献者用 `[MotteRegisterServices(Order = n)]` 表达。AOT profile 的等价源生成清单为**预留项**，v1 不要求也不宣称支持（见 §12.2）。
- [x] 实现模块迁移贡献（schema contributor）与种子数据初始化（baseline / versioned）。
- [x] 提供可重跑的 DbMigrator 入口与迁移记录恢复策略：`MotteDbMigrator.RunAsync` = 一次 schema sync + 每贡献者一个 scope/工作单元，版本行与种子同事务，中断后从失败的那个继续（4 个用例）。
- [x] SQL 文件级版本化 migration 与校验和落地：`IMotteSqlMigrationContributor` + 嵌入资源约定（`AddMotteSqlMigrations<TModule>()`），按目标库各跑一遍、脚本与运行行同事务、版本按段数值排序、改历史脚本直接拒（8 个用例，见 §5.4）。
- [x] 实现 UoW 的事务、提交、回滚及多上下文边界。
- [x] 将幂等记录持久化接入 QuickSql/UoW，验证业务写入与幂等完成记录同事务提交。
- [x] 实现领域事件调度及提交前/提交后处理语义（UoW pre/post-commit 挂点 + `Motte.EventBus.Local`，participant 仅在确有提交前回调时二次保存）。
- [x] 实现 provider-neutral 缓存契约与 QuickRedis provider，权限失效改为模式删除，跨实例即时可见。
- [x] 审计按 §11.1.1 补全：四类记录（根/动作/变更/错误）、请求参数摘要、响应内容（默认关，永久排除 `/api/auth`）、错误明细三段（栈与 `Data` 默认不入库）、`[DisableMotteAuditing]` 支持类型/方法/参数/属性、忽略清单与脱敏器可配置、`UseMotteAuditLogging()` 中间件（在 `Motte.AspNetCore`，理由见 §11.1.1）。测试册含 6 个活宿主用例。
- [x] `IMotteCache` 扩面（键管理 / Hash / Set / ZSet，不做 list/stream/pub-sub），删除框架内进程内 provider 与 `MotteCachingOptions`，provider 由运行项目接入，缺 provider 时解析在启动期抛错；测试册用 `MotteTestCache`（约定注册）离线跑，新命令族另有 3 个活 Redis 用例。
- [x] 实现设置存储与覆盖规则（`Motte.Settings` + `Motte.Settings.QuickSql`）：声明式定义、`用户→租户→主机→部署配置→默认` 覆盖链、Scope 作为可改上限、类型与 AllowedValues/长度校验、敏感项默认不出列表、`OwnerKey` 唯一索引、可选缓存与前缀失效。12 个用例覆盖，见 §11.2。
- [x] 覆盖迁移重跑、种子幂等、事务失败恢复和事件顺序测试：迁移重跑与逐贡献者恢复见 `MotteDbMigratorTests`；事务失败恢复新增 `MotteEndpointUnitOfWorkTests`（生成的端点默认进工作单元、写失败回滚、拒绝保留证据、`CommitOnRejection` 在幂等持有的边界里同样生效），事件顺序见 `MotteEventBusTests`。
- [x] HTTP 管线改为贡献者组合：`UseMottePipeline()` + `IMottePipelineContributor` + `MottePipelineOrder`，卫星包各自交付 middleware 位置，扫描缺席时记警告而非静默（见 §6.2.1）。
- [x] 数据保留落地：`IMotteRetentionParticipant` 约定注册、`MotteRetentionRunner` 分批跨库一轮、`Motte:Retention` 节律；幂等只删已完成、审计只删本应用、refresh token 过宽限期（见 §11.7）。
- [x] QuickSql 可由配置注册（`Motte:QuickSql` 的 DbKind/连接串/SchemaSync/CommandTimeoutSeconds），常规部署不再写数据访问代码（见 §5.4）。
- [x] 保留清理加跨实例互斥：`IMotteRetentionGate` + `MotteRetentionLease`，一轮一个实例，租约到期自然放行、被顶替的持有者释放不掉活租约（见 §11.7）。
- [x] 补齐 ABP 对齐的两处：`IRepository<TEntity>` 改为**不带键**的单泛型别名（不像 ABP 那样用 object 键，避免装箱后键相等与参数类型的问题），框架自身实体声明 `IEntity<TKey>` 因而也自动获得默认仓储；`IMotteAuditLogContributor` 落地（ExtraProperties 列 + 优先级：应用命名 > 贡献者 > 路由 > unspecified，贡献者逐个包错不丢行），HTTP 侧的动作名改由中间件用 `SetActionIfUnset` 写、删掉需要 IHttpContextAccessor 的端点贡献者。`IRepository<TEntity,TKey>` 三契约由新的扫描后扩展点 `IMotteConventionExtension` 按会话的 `DbSet` 自动发布（TryAdd，显式注册仍优先），一律走跟踪读写以保住租户过滤、软删改写、审计戳与乐观并发；偏离 ABP 四处并写明理由——排序是字符串（QuickSql 无 IQueryable）、无 `includeDetails`、无 object 键别名、不开放硬删（9 个用例，见 §5.4）。
- [x] 转发头与相关性补上框架贡献者（顺序 50/60）：默认不开、必须点名代理，相关性 id 采纳并回写响应头（见 §6.2.1）。
- [x] 管线步骤改为"可解析才算生效"：只引用不配库的宿主不再每请求 500，显式要求却建不起来时启动即报（见 §6.2.1）。
- [x] 保留清理每种数据单独可关（可空时长），并登记框架占位（`TryAddFrameworkDefault`/`ReplaceFrameworkDefault`）让模块只替换自己的默认（见 §3.4、§11.7）。
- [x] 审查组三（validation / object-mapping / data / generators / conventions）已跑完并落地两条高危：约定扫描不再因 `[MotteRegisterServices]` 放开契约发现（`IDisposable`、经基类的 `IHostedService` 不再被发成服务）、mapper 注册类型与方法按程序集命名（跨模块 CS0121 不可能发生）；另加两条：基类接口不提升、类生命周期与集合契约冲突时组合期抛错。
- [x] 审查组三中等项落地：`MotteValidationService<T>` 现按类型祖先链收集校验器（`IMotteValidator<in T>` 的逆变过去不被容器兑现，基类校验器静默不跑）、基接口上声明的 `[MotteRoute]` 端点不再被静默跳过（连继承的授权一起取）、`MOTTEMAP001` 降为 warning 并给出登记办法、`IsVisibleToClients` 删除（无消费者的开关是假边界）。
- [x] **审查组四（identity / jwt / authz / tenancy / aspnetcore / crypto / quicksql / audit / settings / caching / eventbus，1.0.0 发布后首轮全量）已跑完并落地**，逐条改代码而非记清单：
  - **身份**：`ValidateCredentialsAsync` 与 `ChangePasswordAsync` 过去在验密**之前**就返回 `LockedOut`/`Disabled`（423/403 与 401 可分），且这两条分支不消耗 PBKDF2——一个错误口令就能按状态码和耗时确认账号存在，与 `IMotteUserManager` 自己那句“a failed credential check never says whether the account exists”相反。改为先散列后报状态：猜错的口令永远只得到 `InvalidCredentials`，账号状态只回答给已经证明口令的人。同时锁定中的账号不再累计失败数，且**锁定窗口过期后计数清零**——否则阈值一直挂着，每窗口一次猜测就永久重锁，而这两个端点刻意不做限流。
  - `PasswordSaltSize` 的校验范围从 8..64 收到 16..48：下限是 `RandomToken` 的入口校验，上限是 `SecurityStamp`/`ConcurrencyStamp` 那两列 64 字符能装的 base64url 最大输入。原范围过了 `ValidateOnStart` 却在第一个账号上抛或拒写。`LogoutAsync` 的注释宣称轮换 security stamp（它只吊销presented token）已改。
  - **授权**：`HttpContextCurrentUser` 的身份缓存只把请求主体放进键，执行主体不在其中——同一 scope 内先读过当前用户，`IMotteExecutionScope` 声明的作业主体就完全不生效；反过来先读于作业内，作业退出后它的身份继续回答鉴权与审计字段。缓存键加入执行主体引用。另外“已认证但没有 subject 声明”的主体过去落进**匿名**缓存桶（`authz:grants:eN:tN:-`），它的角色授予会被同租户匿名请求命中且无法按用户清除；这种主体现在只做不缓存的求值。
  - **审计/生成器**：`[DisableMotteAuditing]` 标在应用服务上根本不起作用——中间件只读端点 metadata，而生成器不转发这颗特性，于是被点名排除的端点照记参数与响应体。生成器改为按方法/契约/接口三级取值发出 `.WithMetadata(...)`（只在真的用到时才引用该类型，不接审计包的宿主看不到这个名字）。
  - **设置**：`MotteSettingManager` 的 `IMotteCache?` 参数没有默认值，MS.DI 视其为必需（实测 `Microsoft.Extensions.DependencyInjection` 11.0.0：无默认值报 `Unable to resolve service for type 'Motte.Caching.IMotteCache'`，带 `= null` 才可解析），与类注释“没有 provider 时每次读走存储”矛盾。加默认值并加守卫用例。
  - **幂等**：异常处理中间件排在幂等之后（800 > 700），端点抛出的异常在到达幂等之前就被写成 envelope——于是**一次 5xx 被当成可重放结果存下并提交**：`CommitOnRejection = false` 被完全绕过，故障还把 key 占满保留期。改为按状态判定（5xx 一律不落成结果、回滚、交还），并把交还排在边界结算**之后**（`ReleaseAsync` 走 scoped ORM，混在将回滚的事务里等于没删）。边界选项改由 `MotteUnitOfWorkRejection.ResolveBoundary` 一处算，filter 与 middleware 共用，此前中间件自己 `BeginAsync(options: null)` 会把幂等端点声明的 `Transaction`/`Isolation` 与 `Motte:HttpApi` 约定全部丢弃。顺带修 `ReleaseQuietlyAsync` 把 `{TraceId}` 传成 operation 的日志错位。
  - **管线**：转发头没有清空 ASP.NET Core 自带的环回信任（`KnownIPNetworks` 默认含 127.0.0.0/8），只点名 `10.0.0.5` 时来自环回的请求仍能伪造 `X-Forwarded-For`，而限流分区、匿名幂等分区、审计 `RemoteIp` 都以它为准；改为点名即唯一名单。错误 envelope 丢 `X-Correlation-Id`：实测 BCL 的 `ExceptionHandlerMiddleware` 在调用 `IExceptionHandler` **之前**就 `Response.Clear()`（探针：外层中间件写的头消失、处理器内写的保留），所以写头改为从 `IMotteCorrelationIdProvider` 现取，不再指望响应上还留着。
  - **数据层**：`MotteRepository.UpdateAsync` 对已跟踪实例调 `Set().Update(entity)` 把**每列**标脏，于是两个作用域各改一列时后写者把前者刚写的列覆盖回旧值（无并发列就无人报错），`MotteDbContext` 那句“只写有差异的列”也因此为假、审计变更行按整行膨胀；改为只靠脏列判定。`MotteDbMigrator` 的结构同步只按宿主跑一次，而脚本与种子都按目标循环——独立库租户的表从来没建起来，下一步就报“表不存在”；改为按目标各跑一次。迁移行按截断值落库却按未截断值比对（`Contributor`/`Version` 越界即永远查不到自己，重发后撞主键卡死）；改为在 `Order` 里按列宽拒绝。`MotteRetentionLease.Name` 补上 `[QuickColumn(Length = 64)]`（同族三张表都补过，MySQL 只读这颗）。SQL 拆分器把块注释删成零宽（`SELECT/*c*/1` → `SELECT1`），改为补一个空格且空缓冲不越界。
  - **事件**：post-commit 队列没有逐处理器隔离，一个处理器抛出会吞掉同批剩余事件（缓存失效、通知静默丢失）；pre-commit 仍保持“抛出即中止提交”。
  - **仓库层**：补 `.gitattributes`（`* text=auto eol=lf`，九个兄弟仓都有、唯独 Motte 没有；索引 462 文件仍全 LF、工作区无伪改动）。
  - **续（同组第二批）**：`MotteExecutionScope` 补一对把 `IServiceProvider` 递给 action 的重载——作用域在**进入租户之后**才建，独立库的路由正是在那一刻定下来，旧的两条重载保持原语义（跑在调用方自己的 scope 与边界里）。设置缓存的键改成**名在前**（`setting:{名}:t{租户}:u{主体}`），于是 host 行一改就能按 `setting:{名}:` 清掉所有会读到它的租户/主体，租户行一只清自己那一段——原先按写入方的 scope 对失效，落穿到 host 行的租户读者会拿着旧值直到过期；`IsSensitive` 的定义一律不进缓存（共享缓存里的明文密码不受“列表默认剔除”保护）；主体那一级改用精确键删除而不是前缀，免得 `u1` 顺带删掉 `u10`。审计：作业路径的参与者保存原本是 terminal 写，遇到 pre-commit 回调的第二次保存就另起一颗 `_entryId`，同一事务写出**两条根行**——参与者保存一律非 terminal，行的归属交给边界（提交/回滚）判定，第二趟改为更新同一行；`Truncate` 不再把代理对劈成半个字符。`MottePermissionCache.InvalidateUserAsync` 的模式串对主体 id 做 glob 转义（键里的 `*` 会扩大删除面），并**改成按主体计代**：键里的 `e{...}` 段现在是「租户 epoch ⊕ 主体 generation」的折叠值（新计数器 `authz:gen:u{主体}`，同样 HINCRBY），于是跨租户/宿主作用域撤销一个主体时，它在**任何**租户下已开始的在途求值写回都落在没人再读的键上——原先只推进环境租户的 epoch，租户 7 的读者会继续命中回填的旧答案直到过期；代价是每次鉴权首次求值多读一颗哈希字段，同时换主体不再顺带作废整租户（用例 `UserInvalidationRetriesADecisionWrittenUnderAnotherTenant`，并用「把代次从折叠里摘掉」的反向改动确认该用例会红）。`MottePermissionCache` 因此不再需要 `ICurrentTenant` 构造参数（该参数是可选的，两处既有构造点都没传）。`MotteQuickSqlIdempotencyStore` 续租时清掉上一轮的响应列（行挂着 InProgress 却带着完成时间与旧响应，与实体注释相反）；嵌入资源迁移匹配不再要求目录名前有点（根命名空间为空时 `Migrations.0001__x.sql` 会被整批静默跳过）。
- [x] 已实测驳回的审查说法（不是待办，留此免得有人照“修”）：**并发 redeem 的孤儿 successor 会被 `CommitOnRejection` 提交**——`SaveChanges` 的冲突不会 rebase 被拒行的快照，`CommitAsync` 第二次保存会在同一谓词上再冲突，走 catch → `RollbackCoreAsync` 把事务连同那条 INSERT 一起回滚，从未提交；**幂等与载荷加密两个上限“已落库却 500”**——加密在端点写响应流时就失败，落在 5xx 不存档那条新规矩里，不会留下已完成却重放必炸的记录；`runtime-async=on` 下“方法没写 `CancellationToken` 参数”也不构成取消语义缺失；相关性 id 采纳处早有 128 长度上限与控制字符过滤；`MottePermissionHandler` 传 `CancellationToken.None` 不是漏传——`Motte.Authorization` 只引 `Microsoft.AspNetCore.Authorization`，授权处理器契约本身没有取消口，要接 `RequestAborted` 得先给这层加一个 HTTP 依赖。
- [ ] 仍未落地（承认的边界，不是漏查）：权限目录大小写折叠只在 MySQL 侧是问题（设置定义 `AddOrUpdate` 绕过大小写查重那条同类已修）。
- [x] 跨 Provider 活靶接入：`tests/Motte.Core.Tests/LiveDbTargets.cs`，默认关（`MOTTE_LIVE_DB=1` 才跑）。连接串按 环境变量 → 本仓 `motte-test.<p>.connection.local.txt` → 兄弟仓 `../sql/quicksql-test.<p>.connection.local.txt` 取，不把凭据复制进第二个仓；只用自建的 `motte_it` 库，建不了就跳过。首轮 2026-12-07 实跑 PG / MySQL / 虚谷（OceanBase 当时未启动）。
- [x] 活靶顺带修掉的两条：字符串主键只写 `[MaxLength]` 时 MySQL 收到 `Id TEXT NOT NULL` 主键并拒建（改为同时声明 `[QuickColumn(Length = 64)]`，影响 `MotteSqlMigration` / `MotteIdempotency` / `MotteDataSeedVersion`）；迁移脚本改为**按语句分发**（虚谷上 `INSERT …; INSERT …` 只执行了第一条，见 `MotteSqlScript` 与其用例）。
- [ ] 跨程序集重复 mapper 只能在组合期发现（Roslyn 每个编译只看得见自己的语法树，编译期无从比对）：这是工具链边界，不是漏实现；`MOTTEMAP002` 覆盖同编译内的重复。
已实测驳回的审查说法（不是待办，留此免得有人照“修”）：继承属性的 `[Required]` 确实会被校验；`CancellationToken` 没有被误绑定；软删除同时改写入路径而不只是读；重复设置名确实启动即失败；端点确实把 `RequestAborted` 传给了服务方法；仓内不存在 `[MotteDomainEventHandler(Order=n)]` 这颗特性。
- [x] **已修（MySQL 建表被拒，原为高危）**：`MottePermissionGrant` 的四列唯一索引名 72 字符超 MySQL 的 64 上限，结构同步建到该索引即被库拒绝（活靶 2026-12-07 实测）。QuickSql 的 `[Index]` 不能自定义名、fluent 侧 `HasIndex(name, unique, members)` 能，但为一条索引引入「模块贡献 ModelConfiguration」那套机制不值，故把表名改为 `MotteGrant`（生成名降到 62），并加 **`MotteSchemaNamingTests` 全仓守卫**：按 QuickSql 的 `IX_<表>_<列…>` 规则扫所有带 `[Index]` 的实体，任何一条超 63（PG 上限，MySQL 是 64）当场红，顺带查两个实体撞同名表。修完 MySQL 活靶从「建表就炸」变全绿。
- [x] **已结案，且不是框架缺陷（我上一轮记错了）**：PG 那条 `relation "motteidempotency" does not exist` 出自**测试自己的裸 SQL**（`SELECT COUNT(*) FROM MotteIdempotency` 未加引号，被 PG 折叠成小写）；改走 ORM 计数后 PG 全绿，框架发出的 DML 引号是对的。同类另一条 `Expected 2 Actual 1` 也是测试 bug：把 `SELECT COUNT(*)` 的结果集行数当成了标量值。留此记录是为了记住别把测试的错写成库的错。
- [ ] **上游上限已随 12.1.0 发出，回退表名待迁移评估**：QuickSql 11.0.0 发布件里查不到 `IndexNaming`（超长生成名折前缀 + 哈希）；2026-12-19 升级到 **12.1.0** 后发布件中已能查到该符号，解除前提已具备。把 `MotteGrant` 回退为 `MottePermissionGrant` 会改已有表名并牵涉迁移，留作独立变更，当前保持短表名不动。核对方法记牢——**看发布件里的 DLL 有没有这个类型，别看仓库里的版本号**。
- [x] MySQL 的 DDL 隐式提交已出事实用例：`MotteLiveDbTests.FailedScript_KeepsTheDdlThatAlreadyCommitted`（活靶 2026-12-16 实跑 PG / MySQL / 虚谷，OceanBase 未启动而 skip）。测到的不是"MySQL 特别"，而是**虚谷与 MySQL 同侧**：第一条 `CREATE TABLE` 成功、第二条失败时，PG 库里干净，MySQL 与虚谷都留下那张半份表，而三者的运行行都没记上——所以重跑必然再执行一遍同一条建表，脚本必须写成可重复执行；用例同时证明改成 `CREATE TABLE IF NOT EXISTS` 后同一版本号在三种结果上都能续跑成功。探针自己带反控（一张从没建过的表必须读成"不存在"），否则"表还在"这个读数可能是驱动把缺对象答成空结果集。§5.4 的旧口径把虚谷归到"失败即回滚"那一队，已按实测改正。
- [x] 实现有界本地队列、RabbitMQ provider 及 Outbox/Inbox（2026-12-19，形状/默认值/实测与运维见 [messaging.md](./messaging.md)）：集成事件契约与信封、本地有界队列（容量满 Reject/Wait、重试、本地死信、停机 drain）、QuickSql 事件箱（UoW 同事务入箱、租约派发确认删行、Inbox 去重与同事务标记、退避/弃置、保留清理）、RabbitMQ（confirm、ack、TTL 重试队列、死信队列与错误头、探针、指标）已落地；离线册 484 条 / 0 失败 / 22 skip，RabbitMQ 真机 2 条与 PG/MySQL 活库 2 条（`MOTTE_LIVE_DB=1`）实跑通过。
- [x] 事件箱收尾（2026-12-19，见 [messaging.md](./messaging.md)）：Outbox/Inbox runner 与保留清理经 `MotteTenantDatabaseTargets` 覆盖共享库与每个独立库租户（收件按信封租户 id 经 `MotteTenantScope.ResolveAsync` 解析完整 `TenantInfo` 后再路由，避免 `Change(long?)` 丢失存储模式落回共享库）；`RabbitMqDeadLetterReplayer` 支持剥离重试头、按原 routing key 确认重发及 `beforeRepublish` 回调；本地 TCP 中继真机验证断线重连；新增 `motte.eventbus.outbox_pending` / `inbox_pending` 跨库合计 gauge。离线册 490 条 / 0 失败 / 22 skip。
- [ ] 接入 QuickJob Host、执行 scope 和 QuickSql 持久化适配。
- [x] 分布式锁契约与 QuickRedis provider（1.7.0）：`Motte.DistributedLocking` 只出 `IMotteDistributedLock`/`IMotteDistributedLockHandle`/`MotteDistributedLockingModule`，`Motte.DistributedLocking.QuickRedis` 以 `SET NX PX` 获取、属主令牌 Lua 释放/续期、看门狗默认开，选项节 `Motte:DistributedLocking:Redis`（`LeaseDuration=60s`、`RenewInterval=15s`、`KeyPrefix` 默认按入口程序集），与缓存/幂等共用 `IRedisClient` 并做三处连接串冲突检查，探针 `distributed-lock` 只随 provider 登记；不提供内存/Local 与 QuickSql provider，`IMotteRetentionGate` 与 Outbox/Inbox 租约保持不动。新增 24 条用例（15 条离线 + 9 条真 Redis，含不可达端点探针与释放失败不抛、两条关键守卫改坏看红），本机整册 540 条 / 518 通过 / 22 skip / 0 失败；口径与门槛见 [distributed-locking.md](./distributed-locking.md)。
- [ ] 实现 SignalR 认证、授权及租户/用户 group 隔离。
- [x] 短信契约与阿里云 provider（1.9.0，[sms.md](./sms.md)）：`Motte.Sms` 定义 `IMotteSmsSender`/`MotteSmsMessage`（单号码、模板码/参数、用途、幂等/关联 ID）/发送结果/回执查询/状态/稳定错误码/共享校验，模块不注册默认 sender；`Motte.Sms.Aliyun`（`AlibabaCloud.SDK.Dysmsapi20170525 5.1.0`）选项节 `Motte:Sms:Aliyun`，provider 名 `aliyun`，`SendSms` 把模板参数序列化为 JSON、幂等键（无则关联 ID）透传 `OutId`，传输失败/5xx/限流有界指数退避（默认 3 次、1..5），业务拒绝立即映射为稳定错误码且不泄露号码/参数/凭证/供应商原文，`QuerySendDetails` 回执映射 1/2/3/其他并支持 `ReceiptNotFound`，探针 `sms-aliyun`（未配探活号码跳过、配置后只读查询），`IMotteAliyunSmsClientFactory` 可替换。36 条离线用例（真 SDK + 本地环回假端点；11 条错误映射与 4 条回执状态理论用例，4 条契约/扫描守卫），整册 616 条 / 592 通过 / 24 skip / 0 失败。**边界**：无真实账号活靶（模板/签名审批与送达需目标账号验证）；幂等仅 `OutId` 透传不做服务端去重；Outbox 调度、发送状态持久化、应用层同意/退订/有效期/频控与回调 endpoint 由应用层/后续模块承接。SignalR 仍待实现。
- [x] 审了本轮自己的产出（对象存储 + 可观测性两路并行审，逐条复核心跳后才修）。抓到的都是会真出事的：`LocalRoot` 带尾分隔符 → 整个本地 provider 谎报"路径逃逸"（测试恰好没用尾分隔符所以全绿）；超限/中途失败留下无人可名的孤儿文件；元数据库不可达被改写成 `Blob.NotFound`；`Capabilities` 永远回默认 provider 的；`MotteBlobStoringOptions` 上的 `[Range]/[Required]` 一条不生效（**框架的 `context.Bind` 不跑 `ValidateDataAnnotations`，全仓没有一处**）；探针按程序集闭包被扫描登记 → 引用了 provider 包但没配依赖的宿主 `/health/ready` 变 500；`Stat` 是接口上没有对应方法的空承诺；指标 XML 文档写的取值集合与代码实际发的不符。可观测性的另几条：跨租户重入拒绝没计数、迁移耗时直方图只覆盖成功、幂等"没查库就拒"的三条没计数、ready 对探针本身卡死没预算（加 5 秒）。修法与逐条证据见 [object-storage.md](./object-storage.md) 的审查记录；**六条关键门禁各加一条回归用例，并逐条改回坏版本看红**（六条红一一对应，不是整体回归）。第 6 项（外层工作单元回滚时字节成孤儿）随后已修：`MotteBlobWriteCompensation` 挂进环境工作单元的回滚钩子，三条用例钉住（关掉补偿后恰好两条回滚路径红、提交路径仍绿）；**进程在"字节已写、事务未提交"之间被杀仍会留孤儿**——跨桶与库没有一个事务，这条不假装解决，写成清扫待办（见 object-storage.md 同名小节）。
- [x] 顺带纠正我自己写的一个假测量：`GC.GetAllocatedBytesForCurrentThread` 在 `await` 续延换了线程池线程时前后差量的不是同一张账，"分配 < 1 MiB" 这条断言在纯缓冲路径上报过 11 MB。改成读**源流被消费到的位置**（与线程无关），并把这条教训写进册子。
- [x] 对象存储契约与本地 provider 落地（2026-12-16，计划与读数见 [object-storage.md](./object-storage.md)）：`Motte.BlobStoring`（`IMotteBlobStorage` / `IMotteBlobProvider` / `IMotteBlobMetadataStore` / `IMotteBlobGrantEvaluator` + 本地 provider + 能力声明）与 `Motte.BlobStoring.QuickSql`（`MotteBlob` 表，`ITenantEntity` 走强制过滤与写闸）。硬约定：**key 由服务端生成**（容器 + 年/月 + GUID + 清洗过的显示名），调用方递不进路径；授权按元数据行裁决，缺失与无权同答 `Blob.NotFound`，但库不可达不同答；默认 evaluator 只放行创建者，全员弃权即拒；写字节先于写行，行数与实读不符报 `Blob.Drift` 并回删；超限或中途失败的半成品由 provider 删掉。23 条用例钉住。
- [x] 对象存储接上数据保留轮：`MotteBlobRetentionParticipant`（`stored-objects`）读 `Motte:Retention:BlobRetention`，**默认 `null` 一个不删**（对象就是用户数据，与审计同口径），设了必须 ≥1 天；顺序是先问 provider 要字节再删行，provider 已不配的行照删并记 warning。两条用例分别把"默认关"和"开了真删"钉住，且各自用突变证明能红（摘掉 participant / 把默认改成 30 天）。
- [x] MinIO provider（1.8.0，[object-storage.md](./object-storage.md)）：`Motte.BlobStoring.Minio`（`Minio 7.0.0`），选项节 `Motte:BlobStoring:Minio`（`Endpoint`/`AccessKey`/`SecretKey`/`WithSSL`/`Region`/`BucketName`/`CreateBucketIfNotExists`），provider 名 `minio`，写 `PutObjectAsync`、读 `StatObjectAsync`+`PresignedGetObjectAsync`+流式 HTTP GET、签名 URL 按请求 `lifetime`，探针 `blob-minio`；14 条离线用例（真 SDK + 模拟 S3 线协议）覆盖读写删、共享/按容器桶、非法容器与键、建桶、预签名、错误映射、探针、选项与模块装配；1 条 6 MiB 活靶用例默认 skip。**真实私有桶/预签名/多段边界仍待在活靶上验**（配置 `motte-test.minio.local.txt` 或环境变量后运行）。
- [x] 阿里云 OSS provider（1.8.0，[object-storage.md](./object-storage.md)）：`Motte.BlobStoring.Aliyun`（`Aliyun.OSS.SDK.NetCore 2.14.1` + `aliyun-net-sdk-core 1.6.2`），选项节 `Motte:BlobStoring:Aliyun`（静态 AK/SK 与可选 STS `UseSecurityTokenService`/`RegionId`/`RoleArn`/`RoleSessionName`/`DurationSeconds`/`Policy`），provider 名 `aliyun`，写 `PutObject`、读 `DoesObjectExist`+`GeneratePresignedUri`+流式 HTTP GET、删幂等，探针 `blob-aliyun`；16 条离线用例（假 `IOss` + 假 HTTP）覆盖读写删、桶规则、共享桶、建桶、签名时长、超限/取消保留、错误映射、STS 选项、静态工厂缓存、探针、选项与模块装配；1 条活靶用例默认 skip。**真实 OSS 私有桶/chunked 上传/STS AssumeRole 仍待在活靶上验**。SignalR 仍待实现。

## Phase 6 — 性能、兼容性与发布

- [ ] 为 API、QuickSql UoW、事件/队列和对象存储建立可重复基准与性能预算。
- [ ] 验证 .NET 11 JIT 基线行为。trimming/AOT 兼容性属**预留 profile**，启用时再连同清单生成器、聚合入口与 publish 冒烟一起落地（§12.2）。
- [x] 1.0.0 首发上架 nuget.org（2026-12-08，27 颗）：Release 零警零错 + 398 绿后**先提交再 pack**，逐颗推送全部 `Created`，重推 `Motte.Core` 得到 `Conflict` 证明服务端已收下，globalcdn 二十七颗 200 且包内 `lib/**/*.dll` SHA256 与本地全等。两个假信号记牢：`--skip-duplicate` 会把 409 算成退出码 0 的成功；key 从剪贴板读后经 bash 转一手会带进 `\r`，客户端就在 `X-NuGet-ApiKey` 上整批报"header 含换行"、**零次上传**（口径见 §4.2）。
- [x] **上架缺口已结**：`QuickId 11.0.0` 于 2026-12-08 补发上架（发前审过：Release 零警零错、自带 16 用例全绿、重打球与旧球内层逐文件 SHA256 相同），第 22 轮 globalcdn 转 200 且内层哈希一致；此后 29 条依赖 `unresolvable=0`，七颗包的 NU1101 随之消失。留在仓里的规则是：**发布面核对必须按 nuspec 逐颗探依赖**，包内哈希比对查不出"依赖不存在"（见 §4.2）。
- [x] 发布元数据补齐（随下一版生效，不动已上架的 1.0.0）：新建 `CHANGELOG.md`（顶部小节 = 当前版本）、`Directory.Build.props` 加 `<PackageReleaseNotes>`（引用 `$(Version)`，抄不动），并加 `MotteReleaseConsistencyTests` 三处门禁——props 版本 == CHANGELOG 顶部、说明必须走属性、任何 csproj 不得自带 `<Version>`。
- [x] 复核发布面时发现并改正三处口径：**`Motte.Generators` 从没单独成包**。1.0.0 的 27 颗 = 29 颗工程减去 `Motte.Sample` 与 `Motte.Generators`（后者 `IsPackable=false`），生成器实际作为 analyzer 打进 `Motte.AspNetCore` 与 `Motte.ObjectMapping.Mapperly` 的 `analyzers/dotnet/cs/`；而 `docs/module-guide.md` 原来让业务模块"把 `Motte.Generators` 作为 analyzer 引用"，照做的人只会拿到 NU1101。包对外部消费者确实生效——用一个只装包的临时工程实测：`/analyzer:...motte.aspnetcore\1.0.0\analyzers\dotnet\cs\Motte.Generators.dll` 进了 csc 命令行，缺 `[MotteRoute]` 时啥也不生成，补上 `[MotteRoute]` + `[FromRoute]` 后编译出 `MotteGeneratedProbeApplicationEndpointExtensions.MapProbeApplicationEndpoints`，签名不合规矩当场报 `MOTTEAPI001`/`MOTTEAPI003`。**判 analyzer 有没有生效别看 `project.assets.json` 的 `analyzer` 节点**（Mapperly 那颗也写着 null），看 csc 的 `/analyzer:` 参数与生成物。另加 `MotteReleaseConsistencyTests` 两条门禁（不可打包集合必须恰好是这两颗；必须有可打包的把生成器带进 `analyzers/dotnet/cs`），两条都按"先改坏再看红"验过。
- [x] 可运行的 quick-start 示例：`src/Motte.Sample`（无需数据库/Redis/JWT 密钥，`dotnet run` 即起，含端点试用与说明）。2026-12-16 补上框架的门面那条路：`IHelloAppService` 派生 `IApplicationService` + `[MotteRoute]`/`[FromRoute]`/`[FromBody]`，实现类靠约定扫描登记，实测 `/api/hello/{name}` 走通统一 envelope、`{"text":""}` 由生成的校验直接 400（示例在仓内才点名 analyzer，外部装 `Motte.AspNetCore` 即自带）。
- [x] 模块开发指南落地：`docs/module-guide.md`，按"一个模块最少要写的东西 / 不用写的东西 / 必须显式注册的时候"三段，覆盖模块类的空形态、会话与实体硬约定（雪花主键、`OwnerKey` 唯一索引、索引名 63 上限）、结构→脚本→种子三入口与各自坑、端点靠 `IApplicationService` 才生成、选项节名推导对业务类型不分 `Motte:` 组这件事。
- [x] 配置参考落地：`docs/configuration.md` 把当时全部选项类与可调项按**实际生效的节名**列全（推导规则 `MotteJwtOptions → Motte:Jwt`，7 处显式 `SectionName` 里只有 `Motte:Caching:Redis` 与 `Motte:Settings:Options` 真的不同于推导结果），并写清"代码专属、配置里写了也不读"的那三类（`MotteMigrationOptions`、`MotteUnitOfWorkOptions`、`MottePasswordPolicy`）与每项的越界后果（全部 `ValidateOnStart`，如 `WorkerId` 0..1023、`AccessTokenLifetime` ≤1h、审计三类截断上限）。2026-12-16 这册改了写法：**不再在待办里钉死"多少个类/多少项"这种手填数**（加了 `Motte:BlobStoring` 之后上一版那两个数字当场就旧了），判据换成"每个绑定节与每个 knob 都要在表里有一行"，`Motte:BlobStoring` 的 10 行已补进去。
- [x] 可观测性按 §12.3 落地框架侧（2026-12-16）：一颗 `Meter` + 一颗 `ActivitySource`（同名 `Motte`）与七个仪器（`motte.unit_of_work.completed` / `sql_migration.applied` / `sql_migration.duration` / `retention.removed` / `tenant.resolution` / `cross_tenant.scope` / `idempotency.decision`），标签一律低基数（不放租户、用户、路由、相关性 id）；`IMotteDependencyProbe` 走约定扫描收集，`Motte.QuickSql` 自动贡献 `quicksql`、`Motte.Caching.QuickRedis` 贡献 `cache`，宿主 `MapMotteHealthEndpoints()` 得 `/health/live`（只看进程）与 `/health/ready`（503 表示某个探针失败）。三条实测口径钉进 `MotteObservabilityTests` 与 `MotteAuditMiddlewareTests`：**响应只出现探针名，不出现探针自己的文本**（驱动错误常带 host:port）；**就绪失败不写审计行**——两个端点带 `MotteHealthEndpointMarker`，摘掉豁免后 503 轮询会一行行堆进审计表（已按"改坏再看红"验过）；`MeterListener` 断言按 tag 数存在性而不是总数（仪器是静态的，xUnit 并行跑会串数）。
- [ ] 升级/迁移说明（跨版本的破坏性改动目录与弃用策略）——可观测性那半已结，见上条。
