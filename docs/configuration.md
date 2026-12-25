# Motte 配置参考

这一册只写**代码里真实存在**的节名、键名、默认值与越界后果，来源是各 `*Options.cs` 与模块的 `context.Bind<T>()` 调用点。改了选项而没改这册，就算没改完。

## 通则

- **节名由类型名推导**：`MotteJwtOptions` 读 `Motte:Jwt`，`MotteRetentionOptions` 读 `Motte:Retention`（规则在 `MotteOptionsServiceCollectionExtensions.InferSectionName`：去掉 `Options` 后缀，以 `Motte` 开头的换成 `Motte:` 分组，其余按原名当根节）。少数模块自带 `SectionName` 常量覆盖推导，下表按实际生效的节名列出。
- **绑定点就是"能不能用 appsettings 配"的唯一判据**：只有模块在自己 `ConfigureServices` 里调了 `context.Bind<T>()` 的选项，才会从配置读；没绑的只能代码配（见最后一节）。
- **代码后写赢**：绑定发生在模块配置阶段，宿主或模块随后调 `services.Configure<T>(...)` 的回调在 binder 之后运行，所以显式代码始终覆盖 appsettings。
- **越界即启动失败**：全部绑定都带 `ValidateOnStart()`，配错是启动时抛并指名哪个键越界，不是等第一个请求踩。
- 复合对象按嵌套写，例如 `Motte:AspNetCore:ForwardedHeaders:Enabled`。TimeSpan 写成 `"00:05:00"` 或 `"00.00:05:00"` 这类字符串即可绑定。

## 模块自动绑定的节

| 节 | 类型 | 归属包 |
| --- | --- | --- |
| `Motte:AspNetCore` | `MotteAspNetCoreOptions` | `Motte.AspNetCore` |
| `Motte:ApiCrypto` | `MotteApiCryptoOptions` | `Motte.AspNetCore.Crypto` |
| `Motte:HttpApi` | `MotteHttpApiOptions` | `Motte.AspNetCore` |
| `Motte:QuickSql` | `MotteQuickSqlOptions` | `Motte.QuickSql` |
| `Motte:Retention` | `MotteRetentionOptions` | `Motte.QuickSql` |
| `Motte:EventBus` | `MotteEventBusOptions` | `Motte.EventBus.Local` |
| `Motte:EventBus:RabbitMq` | `MotteRabbitMqOptions` | `Motte.EventBus.RabbitMq` |
| `Motte:Jwt` | `MotteJwtOptions` | `Motte.Authentication.Jwt` |
| `Motte:Authorization` | `MotteAuthorizationOptions` | `Motte.Authorization` |
| `Motte:AuditLogging` | `MotteAuditLoggingOptions` | `Motte.AuditLogging` |
| `Motte:MultiTenancy` | `MotteMultiTenancyOptions` | `Motte.MultiTenancy` |
| `Motte:Settings:Options` | `MotteSettingsOptions` | `Motte.Settings` |
| `Motte:Caching:Redis` | `MotteRedisCachingOptions` | `Motte.Caching.QuickRedis` |
| `Motte:Idempotency:Redis` | `MotteRedisIdempotencyOptions` | `Motte.Idempotency.QuickRedis` |
| `Motte:DistributedLocking:Redis` | `MotteRedisDistributedLockingOptions` | `Motte.DistributedLocking.QuickRedis` |
| `Motte:BlobStoring` | `MotteBlobStoringOptions` | `Motte.BlobStoring` |
| `Motte:BlobStoring:Minio` | `MotteMinioBlobOptions` | `Motte.BlobStoring.Minio` |
| `Motte:BlobStoring:Aliyun` | `MotteAliyunBlobOptions` | `Motte.BlobStoring.Aliyun` |
| `Motte:Sms:Aliyun` | `MotteAliyunSmsOptions` | `Motte.Sms.Aliyun` |
| `Motte:Localization` | `MotteLocalizationOptions` | `Motte.Localization` |

`Motte:Settings:Options` 是显式覆盖推导的结果——`Motte:Settings` 那一层留给设置覆盖链的"部署级"取值，两者不能混用（见 §设置）。

## 只有宿主传了 IConfiguration 才绑定的节

`Motte:Idempotency`（`AddMotteIdempotency(configuration)`）不绑模块自己的 `ConfigureServices`，因为开关本身是宿主调的；传了 `null` 配置就只认代码。重复调用不会把校验注册第二遍（用 `*OptionsAnchor` 挡），否则同一条错误会在启动日志里报两次。

## Motte:AspNetCore —— 管线开关

`UseRouting` `true`、`UseExceptionHandler` `true` 之外，其余全是 `bool?`：**留空 = 看依赖是否在场自动决定**，写 `false` 才是硬关。这是"可解析才算生效"那条规则的入口（§6.2.1），只引用不配库的宿主不会每请求 500。

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `UseRouting` | `true` | 管线头部是否加端点路由 |
| `UseAuthentication` | `null` | 有默认认证 scheme 时才跑 |
| `UseTenantResolution` | `null` | 注册了租户解析贡献者时才跑 |
| `UseAuthorization` | `null` | 注册了授权服务时才跑 |
| `UseLocalization` | `null` | 注册了本地化服务时才跑 |
| `UseAcceptLanguageHeader` | `false` | 是否接受 `Accept-Language` 作为请求文化来源 |
| `CultureCookieName` | `null` | 承载请求文化候选的 cookie 名；先于 `Accept-Language` 尝试 |
| `UseRateLimiter` | `null` | 宿主注册过 Motte 限流策略时才跑 |
| `UseAuditLogging` | `null` | 注册了审计写入器时才跑 |
| `UseIdempotency` | `null` | 注册了幂等存储时才跑 |
| `UseCorrelation` | `null` | 采纳并回写相关性 id |
| `UseOuterExceptionHandler` | `null` | 管线头部再开一层异常处理，默认不开 |
| `OpenApi` | `Development` | `MotteOpenApiMode`；只有 Development 档默认暴露文档与 Scalar |
| `ForwardedHeaders.Enabled` | `false` | 不点名代理就等于全信，客户端 IP 会变成调用方自选 |
| `ForwardedHeaders.KnownProxies` | 空 | 受信代理的精确 IP（不带端口，IPv4/IPv6 都行）；格式不对启动即拒 |
| `ForwardedHeaders.KnownNetworks` | 空 | 代理池写 CIDR（`10.0.0.0/8`）；格式不对启动即拒。这两份名单是**唯一**受信名单——BCL 默认的环回清单被清掉，`Enabled` 却两份都空又没开 `TrustAnyProxy` 时启动即拒 |
| `ForwardedHeaders.TrustAnyProxy` | `false` | 只该出现在开发环境 |
| `ForwardedHeaders.TrustSchemeAndHost` | `false` | 是否连 `X-Forwarded-Proto`/`-Host` 一起采纳 |

## Motte:HttpApi —— 生成的端点

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `UnitOfWorkEnabled` | `true` | 生成的端点默认进工作单元 |
| `TransactionBehavior` | `Auto` | 哪些端点开事务，默认只写操作 |
| `IsolationLevel` | `Unspecified` | 命名级别是要求而不是提示，存储不支持就直接拒开事务（§9.3） |

## Motte:Localization —— 多语言

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `DefaultCulture` | `zh-Hans` | 请求来源与租户默认都未匹配时使用的文化；必须列在 `SupportedCultures` 中 |
| `SupportedCultures` | `zh-Hans`、`zh-Hant`、`en` | 唯一接受的闭集；配置了子项就替换默认列表，不可有空白、重复或无效文化名 |
| `TenantDefaultCultures:<租户键>` | 空 | 按租户键（不区分大小写）指定默认文化；文化必须列在 `SupportedCultures` 中 |

资源文件以 `<根命名空间>.Localization.<文化>.json` 内嵌在模块程序集里；约定扫描解析出的程序集集合是默认发现范围。请求文化只来自显式启用的来源（`Motte:AspNetCore:CultureCookieName` 与 `UseAcceptLanguageHeader`），未匹配时依次回退租户默认与应用默认。

## Motte:QuickSql —— 数据访问

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `DbKind` | `null` | 设了模块就自己装配 ORM；`ConnectionString`/`ConnectionStringName` 二选一 |
| `SchemaSync` | `null` | 留空沿用 QuickSql 自己的默认（不做结构同步） |
| `ForceSchemaSync` | `false` | 默认只在 Development 跑结构同步 |
| `CommandTimeoutSeconds` | `null` | ≤0 直接抛 |
| `ApplyTenantFilters` | `true` | 关掉就没有租户隔离了，只该在受控入口短暂关 |
| `ApplySoftDelete` | `true` | 删除改写成逻辑更新 |
| `ApplyAuditFields` | `true` | 审计列由框架落写 |
| `AuditEntityChanges` | `true` | 跟踪写入把变更集交给 `IMotteEntityChangeSink` |
| `RejectForeignTenantWrites` | `true` | 写入租户与上下文不一致时拒绝 |
| `TenantConnectionStrings:<连接串名>` | 空 | 独立库租户的连接串，键是租户的 `ConnectionStringName`；先查这里、再查标准的 `ConnectionStrings:<名>`，都没有就抛，**不会回落到共享库** |
| `WorkerId` | `null` | 雪花 worker id，**必须 0..1023**；留空按机器名+进程号派生并在启动日志写一次，多副本要么各自配、要么接受派生 |

## Motte:Retention —— 保留清理

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `Enabled` | `true` | 内置节律开 |
| `Interval` | `1h` | 至少 1 分钟 |
| `StartupDelay` | `5m` | 首推迟后，避开启动风暴 |
| `BatchSize` | `1000` | **1..1000** |
| `MaxBatchesPerRun` | `100` | ≥1 |
| `IdempotencyGracePeriod` | `00:00:00` | 已完成记录过期后再留多久；`null` = 永久保留，负数抛 |
| `RefreshTokenGracePeriod` | `14d` | 停用后再留多久；`null` = 永久保留 |
| `AuditLogRetention` | `null` | **审计默认一条不删**；设了就必须 ≥1 天 |
| `BlobRetention` | `null` | **存的对象默认一个不删**（对象就是用户数据，不是关于数据的记录）；设了就必须 ≥1 天，删的是元数据行 + 找得到 provider 的字节，provider 已不配的行照删并记 warning |
| `EventInboxRetention` | `2h` | 已处理/已弃 inbox 行的保留时长；设了必须 ≥1 分钟，`null` 永久保留 |
| `EventOutboxRetention` | `7d` | 已弃 outbox 行的保留时长；设了必须 ≥1 分钟，`null` 永久保留 |

## Motte:EventBus —— 集成事件与事件箱

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `UseOutbox` | `true` | 有当前 UoW 且注册了 Outbox 时，`PublishAsync` 只写 `MotteEventOutbox`，不立即发 broker |
| `LocalQueueCapacity` | `1000` | ≥1；本地有界队列容量 |
| `LocalQueueFullMode` | `Reject` | `Reject` 满时抛 `MotteEventQueueFullException`；`Wait` 阻塞到有容量 |
| `LocalWorkerCount` | `1` | ≥1；本地投递 worker 数 |
| `LocalMaxDeliveryAttempts` | `5` | ≥1；本地投递最大尝试次数，耗尽进 `MotteLocalDeadLetterQueue` |
| `LocalRetryDelay` | `200ms` | ≥0；本地重试间隔 |
| `ShutdownDrainTimeout` | `5s` | >0；停机等待本地队列排空的上限，超时后取消剩余等待 |
| `PollInterval` | `2s` | >0；Outbox / Inbox runner 轮询周期 |
| `OutboxBatchSize` | `100` | **1..1000**；一轮每批读取的行数 |
| `OutboxMaxAttempts` | `10` | ≥1；达到后行标 `Abandoned`，不再派发 |
| `OutboxRetryDelay` | `10s` | ≥0；失败退避基数，按尝试次数翻倍（上限 1 天） |
| `DispatcherLeaseDuration` | `30s` | >0；Outbox / Inbox 派发租约时长 |
| `InboxEnabled` | `true` | 入站是否先按 `MessageId` 落 `MotteEventInbox`（重复只入一次），再异步处理 |
| `InboxBatchSize` | `100` | **1..1000**；一轮每批处理的 inbox 行数 |
| `InboxMaxRetryCount` | `10` | ≥0；超过后标记 `Discarded` |
| `InboxRetryBaseDelay` | `10s` | ≥0；失败退避基数，翻倍后受 `InboxMaxRetryDelay` 封顶 |
| `InboxMaxRetryDelay` | `1h` | ≥0；Inbox 重试延迟上限 |

## Motte:EventBus:RabbitMq —— RabbitMQ 传输

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `ConnectionString` | 必填 | AMQP URI；缺失或空白启动即拒。凭据只走宿主配置/环境变量/已忽略的本地文件 |
| `ClientName` | 必填 | durable 队列名（也是重试/死信队列前缀） |
| `ExchangeName` | `Motte` | durable exchange 名 |
| `ExchangeType` | `topic` | exchange 类型；`BindingKey` 依赖它做路由选择 |
| `BindingKey` | `#` | 绑定到队列的 routing key 模式 |
| `PrefetchCount` | `10` | **1..1000**；消费者预取上限 |
| `ReconnectDelay` | `5s` | >0；消费连接失败后的重连延迟 |
| `RetryEnabled` | `true` | 关掉则失败直接 nack 重回主队列（不建 retry/dead 队列） |
| `MaxRetryCount` | `5` | ≥0；重试次数上限，超过进 `.dead` |
| `RetryIntervalMilliseconds` | `[30000,120000,600000,1800000,7200000]` | 每次重试的 TTL（毫秒）；负数拒绝；超出数组长度取最后一项 |
| `RetryQueueSuffix` | `.retry` | 延迟重试队列后缀 |
| `DeadLetterQueueSuffix` | `.dead` | 死信队列后缀 |

## Motte:Jwt

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `Issuer` | `""` | 必填，精确比对 |
| `Audience` | `""` | 必填，精确比对 |
| `AccessTokenLifetime` | `5m` | **必须 ≤1h**：撤销走刷新而不是校验 |
| `ClockSkew` | `60s` | **必须 ≤5m** |
| `SigningKeys[]` | 空 | **空数组启动即抛**。元素字段：`KeyId`（必填且不得重复）、`Base64Secret`（**解码后 ≥32 字节**，HS256 的下限）、`IsActiveForSigning`（**有且只能有一个** active）、`NotBeforeUtc`/`ExpiresUtc`（`Expires` 早于 `NotBefore` 抛）。旧密钥留着只验不签就是靠这张表轮换的 |

密钥值属敏感项：从受保护配置（user-secrets、环境变量、密钥服务）进来，**不许进源码提交**。

## Motte:AuditLogging

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `IsEnabled` | `true` | 总开关：关掉后完全不采集、不写库 |
| `ApplicationName` | 入口程序集名 | 多个应用共用一张审计表时分清是谁写的；取不到入口程序集记 `unknown` |
| `IsEnabledForAnonymousUsers` | `true` | 没有已认证主体的**成功**操作是否记录；失败的照记 |
| `IsEnabledForSafeRequests` | `false` | **GET/HEAD/OPTIONS 默认不进审计**；写过行的读一律补全 |
| `AlwaysRecordOnFailure` | `true` | 安全方法不记时，**失败或被拒的读**仍记；设 `false` 则失败的读也不记（写操作的失败不受影响）。`IgnoredUrlPrefixes` 与 `[DisableMotteAuditing]` 始终优先——它们说的是"这个端点不许记" |
| `IgnoredUrlPrefixes` | 空 | 按路径前缀整条排除（不区分大小写），失败也不记；`/health/live`、`/health/ready` 恒不记，不用列进来 |
| `IgnoredEntityTypeNames` | 空 | 列变更不记的实体，短名或全名，不区分大小写 |
| `CaptureRequestParameters` | `true` | 查询串与 JSON 请求体（超过 1 MiB 的不读）记到动作行，逐值脱敏 |
| `MaxValueLength` | `256` | **16..1000**，超长截断并附短摘要 |
| `SensitiveParameterNames` / `SensitivePropertyNames` | 空 | 额外按名打码的词，子串匹配、不区分大小写；内置清单已含 password、secret、token、credential、authorization、cookie、connectionstring、certificate、privatekey、apikey、accesskey、refreshtoken、securitystamp、concurrencystamp、salt、hash |
| `IgnoredParameterNames` / `IgnoredPropertyNames` | 空 | 丢弃而不是打码：留名、值存 null |
| `CaptureResponses` | `false` | 响应体是否入库——响应体什么都可能装；开了也只存 JSON、只到 `MaxResponseLength` |
| `MaxResponseLength` | `4096` | **16..5120**（等于列宽） |
| `ResponseContentTypes` | `application/json` | **精确列表**（媒体类型全等，不含参数）；`application/vnd.acme+json` 这类要显式加进来 |
| `IgnoredResponsePathPrefixes` | `/api/auth` | 永不存响应体的路径前缀——refresh token 不能进审计库 |
| `IncludeExceptionType` / `IncludeExceptionMessage` | `true` | 异常类型名与消息（消息脱敏并截断） |
| `MaxExceptionMessageLength` | `512` | **16..8192** |
| `IncludeExceptionStackTrace` | `false` | 栈里有路径、参数与内部类型名 |
| `IncludeExceptionData` | `false` | 异常 `Data` 字典，开启前要逐键过脱敏 |
| `HideFailures` | `false` | 审计写失败是否吞掉；默认冒出来，这一条与 ABP 相反 |
| `MachineName` | 环境机器名 | 行上的来源机器，截到 128 |

## 其余各节

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `Motte:Authorization:CacheDuration` | `1m` | >0；授予变更另有代次化失效，两者独立 |
| `Motte:MultiTenancy:AllowClientTenantSelection` | `false` | 开了才允许 header/query 选租户；开了却还是默认的"全拒"成员校验器时启动即拒 |
| `Motte:MultiTenancy:ResolveFromUserClaim` | `true` | 已认证主体的租户 claim 作为兜底 |
| `Motte:MultiTenancy:HeaderName` / `:QueryStringKey` | 内置名 | 候选租户来源；空白启动即拒 |
| `Motte:MultiTenancy:Tenants:<n>:Id` | 必填 | 正整数；重复即拒 |
| `Motte:MultiTenancy:Tenants:<n>:Key` / `:Name` | 必填 | 租户键（不区分大小写查重）与显示名 |
| `Motte:MultiTenancy:Tenants:<n>:StorageMode` | `SharedDatabase` | `DatabasePerTenant` 必须同时给 `ConnectionStringName` |
| `Motte:MultiTenancy:Tenants:<n>:ConnectionStringName` | `null` | 租户库连接串的键，查法见 `Motte:QuickSql:TenantConnectionStrings` |
| `Motte:MultiTenancy:Tenants:<n>:IsEnabled` | `true` | 停用的租户在每一次查找里都不存在（旧 token、域名映射都解析成"没有这个租户"），不是解析出一个不干活的上下文 |
| `Motte:MultiTenancy:DomainMappings:<n>:Host` / `:TenantKey` | — | 不带端口的 host（不区分大小写），先于客户端候选求值；`TenantKey` 指向未登记的租户、host 带端口都启动即拒 |
| `Motte:Settings:CacheDuration` | `30s` | 设置值改就是为了生效，别放大 |
| `Motte:Settings:ConfigurationPrefix` | `Motte:Settings` | 覆盖链"部署级"的前缀 |
| `Motte:Caching:Redis:ConnectionString` | `null` | 设了由模块自己建连接；与 `Motte:Idempotency:Redis:ConnectionString`、`Motte:DistributedLocking:Redis:ConnectionString` 同时配置时三处必须相同，不同在组合期抛 `InvalidOperationException`；宿主显式注册的 `IRedisClient` 优先 |
| `Motte:Caching:Redis:KeyPrefix` | `null` | 空则回落成 `motte:<入口程序集名>:cache:`；容量与淘汰是服务端的事 |
| `Motte:Caching:Redis:ScanPageSize` | `500` | **10..10000** |
| `Motte:Caching:Redis:UseUnlink` | `true` | 开着走 UNLINK（释放在命令循环外，失效模式匹配到大集合时才重要）；服务端或集群代理拒绝时自动回退 DEL，关掉则直接用 DEL |
| `Motte:Idempotency:MaxRequestBodyBytes` | `1 MiB` | 参与摘要的最大请求体 |
| `Motte:Idempotency:MaxResponseBodyBytes` | `1 MiB` | 留存以便重放的最大响应体 |
| `Motte:Idempotency:InProgressLease` | `5m` | 未完成占位挡重试的时长，必须盖过最慢端点 |
| `Motte:Idempotency:RetentionPeriod` | `24h` | 已完成响应可重放多久 |
| `Motte:Idempotency:Redis:ConnectionString` | `null` | 设了由模块自己建连接（与 `Motte:Caching:Redis`、`Motte:DistributedLocking:Redis` 共用同一个 `IRedisClient` 单例；几处同时配置须同值，不同在组合期抛 `InvalidOperationException`）。模块在图中而既未设本键也没有显式 `IMotteIdempotencyStore` 时应用初始化即拒，不静默禁用中间件；宿主显式注册的 `IRedisClient` 优先 |
| `Motte:Idempotency:Redis:KeyPrefix` | `null` | 空则回落成 `motte:<入口程序集名>:idempotency:`；租约与保留期由键级 TTL 实现 |
| `Motte:DistributedLocking:Redis:ConnectionString` | `null` | 设了由模块自己建连接（与 `Motte:Caching:Redis`、`Motte:Idempotency:Redis` 共用同一个 `IRedisClient` 单例；几处同时配置须同值，不同在组合期抛 `InvalidOperationException`）。模块在图中而既未设本键也没有显式 `IMotteDistributedLock` 时应用初始化即拒；宿主显式注册的 `IRedisClient` 优先 |
| `Motte:DistributedLocking:Redis:KeyPrefix` | `null` | 空则回落成 `motte:<入口程序集名>:lock:`；锁名是全局键，租户维度由调用方写进 name |
| `Motte:DistributedLocking:Redis:LeaseDuration` | `60s` | **1s..24h**；未续期时的存活上限（持有者死亡后到期自动可被获取） |
| `Motte:DistributedLocking:Redis:RenewInterval` | `15s` | 看门狗续期间隔，须 **≥100ms 且 < `LeaseDuration`**；`null` 关闭续期（仅临界区可证明短于租约时），关闭后自然过期不会翻转 `IsLost` |
| `Motte:ApiCrypto:Enable` | `false` | 是否启用协商式 API 加解密；中间件与会话端点按它判断 |
| `Motte:ApiCrypto:KeyVersion` | `1` | 公钥版本，用于轮换识别 |
| `Motte:ApiCrypto:SessionKeyTtlMinutes` | `120` | **1..1440**；会话 AES 密钥有效期 |
| `Motte:ApiCrypto:TimestampToleranceSeconds` | `300` | **1..3600**；请求时间戳容差 |
| `Motte:ApiCrypto:MaxBufferBytes` | `20 MiB` | >0；响应加密缓冲上限配置 |
| `Motte:ApiCrypto:RequireEncryptedPassword` | `true` | 启用时是否要求密码字段为 `enc:v1:` RSA 密文 |
| `Motte:ApiCrypto:CryptoExcludedPaths` | 内置列表 | 豁免报文加解密的路径前缀；默认含 `/api/crypto`、`/api/auth`、`/health`、`/alive`、`/openapi`、`/scalar`、`/signalr-hubs` |
| `Motte:ApiCrypto:PasswordCryptoPaths` | `["/api/auth/login"]` | 做密码字段 RSA 解密的 POST JSON 路径 |
| `Motte:ApiCrypto:RsaPublicKey` / `:RsaPrivateKey` | `null` | PEM 密钥对；未配置时生成并缓存到 `IMotteCache` |
| `Motte:BlobStoring:DefaultProvider` | `local` | 容器没点名 provider 时用这颗 |
| `Motte:BlobStoring:LocalRoot` | `null` | 用本地 provider 时必填，否则启动即拒 |
| `Motte:BlobStoring:MaxBytes` | `64 MiB` | ≥1，单个对象上限；容器只能收紧 |
| `Motte:BlobStoring:BufferSize` | `81920` | **1 KiB..16 MiB**，读写两侧的拷贝缓冲，也是流式写入的峰值驻留 |
| `Motte:BlobStoring:MaxSignedUrlLifetimeTicks` | `36000000000`（1h） | **1..7 天**（ticks）。写成数值而不是 TimeSpan：`Range` 校验不吃 TimeSpan |
| `Motte:BlobStoring:Containers:<n>:Name` | — | 小写字母数字加 `.`/`-`，≤32；没声明的容器名一律 `Blob.UnknownContainer` |
| `Motte:BlobStoring:Containers:<n>:Provider` | 继承默认 | 点名一颗已注册的 `IMotteBlobProvider` |
| `Motte:BlobStoring:Containers:<n>:MaxBytes` | 继承根 | 与根上限取小，越界的写在读完那些字节前就拒 |
| `Motte:BlobStoring:Containers:<n>:MaxSignedUrlLifetime` | 继承根 | 与根上限取小；`0` 或负数等于该容器不许签发 |
| `Motte:BlobStoring:Minio:Endpoint` | — | 必填；`host:port` 或绝对 `http`/`https` URL（可带尾 `/`，不允许 path/query）；用于服务端写/读/删与默认签名；绝对 URL 的 scheme 决定是否 TLS，模块在图中时缺失或格式非法启动即拒 |
| `Motte:BlobStoring:Minio:PublicEndpoint` | `null` | 可选；调用方显式请求 `MotteBlobEndpointKind.Public` 时用于签名，规则同 `Endpoint`，未配置时回 `Blob.Unsupported` |
| `Motte:BlobStoring:Minio:IntranetEndpoint` | `null` | 可选；调用方显式请求 `MotteBlobEndpointKind.Intranet` 时用于签名，规则同 `Endpoint`，未配置时回 `Blob.Unsupported` |
| `Motte:BlobStoring:Minio:AccessKey` / `:SecretKey` | — | 必填；服务端操作与预签名 URL 的凭证，错误与探针响应不回显 |
| `Motte:BlobStoring:Minio:WithSSL` | `false` | Endpoint 无 scheme 时是否使用 HTTPS；绝对 `https` URL 自动启用；与 `http` URL 同时配置启动即拒 |
| `Motte:BlobStoring:Minio:Region` | `null` | 可选；留空用 SDK 默认 region 查找 |
| `Motte:BlobStoring:Minio:BucketName` | `null` | 留空则每个逻辑容器用同名桶（容器名须满足 MinIO 桶规则：3..63 位小写字母/数字/`.`/`-`，首尾字母数字）；设了则所有容器共用该桶，key 仍以容器名开头 |
| `Motte:BlobStoring:Minio:CreateBucketIfNotExists` | `false` | 首次写入时桶不存在是否自动创建；默认关，避免拼错桶名就建一个新桶 |
| `Motte:BlobStoring:Aliyun:Endpoint` | — | 必填；`oss-cn-...aliyuncs.com` 或绝对 `http`/`https` URL；不带 scheme 时按 `https://` 规范化后再交给 SDK |
| `Motte:BlobStoring:Aliyun:UseCname` | `false` | Endpoint 是否是绑定到桶的自定义域名（CNAME）；开启后请求与预签名 URL 不带 bucket 子域；必须同时配置 `BucketName` 指向该已存在桶，且不能与 `CreateBucketIfNotExists` 同时开启 |
| `Motte:BlobStoring:Aliyun:AccessKeyId` / `:AccessKeySecret` | — | 必填；静态凭证，或开启 STS 时用于调用 AssumeRole 的凭证 |
| `Motte:BlobStoring:Aliyun:BucketName` | `null` | 留空则每个逻辑容器用同名桶（容器名须满足 OSS 桶规则：3..63 位小写字母/数字/`-`，不含 `.`、无连续 `-`、首尾字母数字）；设了则所有容器共用该桶 |
| `Motte:BlobStoring:Aliyun:CreateBucketIfNotExists` | `false` | 首次写入时桶不存在是否自动创建；默认关 |
| `Motte:BlobStoring:Aliyun:UseSecurityTokenService` | `false` | 开启后用 STS AssumeRole 取临时凭证；进程内缓存并在到期前 60 秒刷新（不依赖 `IMotteCache`） |
| `Motte:BlobStoring:Aliyun:RegionId` | `null` | 开启 STS 时必填 |
| `Motte:BlobStoring:Aliyun:RoleArn` | `null` | 开启 STS 时必填 |
| `Motte:BlobStoring:Aliyun:RoleSessionName` | `null` | 开启 STS 时必填 |
| `Motte:BlobStoring:Aliyun:DurationSeconds` | `3600` | 开启 STS 时须 **900..3600** 秒 |
| `Motte:BlobStoring:Aliyun:Policy` | `null` | 可选内联策略，缩窄临时凭证权限 |
| `Motte:Sms:Aliyun:Endpoint` | `dysmsapi.aliyuncs.com` | 裸 host 或绝对 **HTTPS** URL；不允许 `http`、用户信息、路径、查询或 fragment；交给 SDK 前规范化为 host[:port] 并强制 `Protocol=https` |
| `Motte:Sms:Aliyun:AccessKeyId` / `:AccessKeySecret` | — | 必填；只从受保护配置注入，不进源码/样例/日志；可替换 `IMotteAliyunSmsClientFactory` 改用云角色凭证 |
| `Motte:Sms:Aliyun:SignName` | — | 必填；阿里云已审批签名，≤128 字符 |
| `Motte:Sms:Aliyun:ReadTimeoutMilliseconds` | `10000` | 单次尝试读超时，**100..120000** 毫秒 |
| `Motte:Sms:Aliyun:ConnectTimeoutMilliseconds` | `5000` | 单次尝试连接超时，**100..120000** 毫秒 |
| `Motte:Sms:Aliyun:MaxAttempts` | `3` | 单次发送/回执查询最多尝试次数，**1..5**；`1` 关闭重试 |
| `Motte:Sms:Aliyun:RetryBackoffMilliseconds` | `200` | 第二次尝试前的基础退避，之后指数翻倍并封顶 10 秒，**0..10000**；`0` 立即重试 |
| `Motte:Sms:Aliyun:ProbePhoneNumber` | `null` | 可选单号码；未设置时探针 `sms-aliyun` 不发请求直接报就绪，设置后用 UTC 昨日日期做只读 `QuerySendDetails` 查询；失败码 `Health.AliyunSmsUnavailable` 不回显号码/端点/凭证 |

`Motte.Sms` 没有可绑定选项，也没有默认 sender（`MotteSmsModule` 只声明契约）。短信开关不在配置里：引用并加载 `MotteSmsAliyunModule` 即启用 `aliyun` provider；不引用时解析 `IMotteSmsSender` 失败。模块还登记 `IMotteAliyunSmsClientFactory`（默认客户端缓存且关闭 SDK 用量数据采集）与探针 `sms-aliyun`；错误码/回执/重试语义见 [sms.md](./sms.md)。

provider 名：`local`（内置，本地文件方式）、`minio`、`aliyun`；在 `Motte:BlobStoring:Containers:<n>:Provider` 点名。MinIO/OSS 模块还登记就绪探针 `blob-minio` / `blob-aliyun`（失败码 `Health.MinioUnavailable` / `Health.AliyunOssUnavailable`，响应不含 endpoint/凭证）；`blob-minio` 只检查默认 `Endpoint`，`PublicEndpoint`/`IntranetEndpoint` 是客户端侧地址，不参与服务端探活。

## 代码专属，配置里写了也不读

- `MotteMigrationOptions`（`SyncSchema`/`RunSqlMigrations`/`SeedData`/`TenantTargets`/`SystemPrincipalName`）：DbMigrator 的运行参数，没有绑定调用点。
- `MotteUnitOfWorkOptions`（`IsTransactional`/`IsolationLevel`）：每个工作单元现场指定。
- `MotteAuditLoggingOptions.EntityHistorySelectors`：`List<Func<Type, bool>>`，配置表达不了，只能在代码里往里加；一旦非空就由它单独决定哪些实体参与变更审计。
- `MottePasswordPolicy`、种子与 SQL 脚本历史、权限目录、管线贡献者顺序：都是代码声明式的，不存在对应节。
