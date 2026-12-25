# 分布式锁（Phase 5 · 本轮计划）

设计口径见 [architecture.md](./architecture.md) §2/§3 与 §11.8。**状态：已实现并实测（1.7.0，2026-12-25）**。本文件写清本轮落地的形状、可证伪的门槛与实测读数、明确不做什么，以及已拍板的决定；改代码没改这册，就算没改完。

## 本轮的问题

多个实例共享同一份部署时，需要一把跨进程的互斥锁：

- 后台任务/定时作业在多个副本同时醒来时只让一个干（QuickJob 的持久 store 之外，业务侧也有自己的临界区）。
- 业务里"同一订单/同一租户同时只允许一个流程在跑"这类跨实例互斥，目前只能各模块自己拼 Redis 命令，没有统一契约、键前缀与失锁感知。

上一轮架构口径（§3）写的是"不单独提供通用分布式锁……若将来出现无法由这些能力满足的跨模块锁需求，再单独评估锁抽象"。本轮即这次评估的结论：**补契约 + QuickRedis provider**，并同步修订该口径。现有 `IMotteRetentionGate`（QuickSql 行租约）与 Outbox/Inbox 租约**保持不动**——它们是表内协调，不引入 Redis 依赖，也不该被"锁"这个概念吞并。

## 形状

两颗新包，跟 `Motte.Caching` / `Motte.Caching.QuickRedis` 同一种拆法：

| 项目 | 内容 | 依赖 |
|---|---|---|
| `Motte.DistributedLocking` | `IMotteDistributedLock`、`IMotteDistributedLockHandle`、`MotteDistributedLockingModule`；**不注册任何实现** | Core |
| `Motte.DistributedLocking.QuickRedis` | QuickRedis provider、选项、注册扩展、就绪探针 | DistributedLocking、Quick.Redis |

不提供 `Local`/内存 provider：与 `Motte.Caching` 同一条理由——进程内锁在多副本下看起来正常、实际各自锁各自的；需要单进程实现时由测试/宿主自备替身。本轮也不写 `Motte.DistributedLocking.QuickSql`（无 Redis 的单库部署可后续照 `MotteRetentionGate` 的租约写法补，见待确认）。

### 契约

```csharp
public interface IMotteDistributedLock
{
    /// <summary>
    /// 尝试获取名为 <paramref name="name"/> 的锁。拿不到返回 null，不抛异常。
    /// timeout 是等待上限，默认 0（只试一次）；Timeout.InfiniteTimeSpan 表示等到取消。
    /// </summary>
    ValueTask<IMotteDistributedLockHandle?> TryAcquireAsync(
        string name,
        TimeSpan timeout = default,
        CancellationToken cancellationToken = default);
}

public interface IMotteDistributedLockHandle : IAsyncDisposable
{
    string Name { get; }
    /// <summary>看门狗续期失败或锁已被别人拿走时为 true；未开启续期时不会因自然过期翻转。</summary>
    bool IsLost { get; }
    /// <summary>失锁时取消，供业务流程中止可能已经越界的写操作。</summary>
    CancellationToken HandleLostToken { get; }
}
```

语义口径：

- **拿不到返回 `null`**，不抛超时异常（与 ABP `IAbpDistributedLock` 一致）；参数非法（空白名字、负的 timeout）抛 `ArgumentException`。
- **释放靠 `DisposeAsync`**：属主令牌 + Lua 比较删除，过期后被别人接管的锁不会被旧持有者误删；重复释放无操作。
- **释放是尽力而为**：传输错误不向调用方抛出（租约到期会自然解开）；`CancellationToken` 不参与释放（`DisposeAsync` 没有取消口）。
- **不可重入、不保证公平**：同名再次获取会失败，重试是带抖动的退避轮询，不承诺 FIFO。
- **名字是全局键**：调用方自己把租户/业务维度写进 name（例如 `t7:orders:42:close`）；框架不做隐式租户拼接，避免同进程不同租户上下文拿到不同键而误以为互斥。
- **只保证单 Redis 主节点下的互斥**：`SET key token PX NX` 原子获取；主从异步复制切换窗口内可能两节点同时持锁（不是 RedLock 多数派），关键写入仍应由数据库唯一约束/幂等兜底。
- **崩溃自愈**：持有者死亡后不续期，锁在 `LeaseDuration` 到期后自动可被获取；但过期≠自动失锁感知，需要 `IsLost` 的流程必须开看门狗（默认开）。

### 选项（节名 `Motte:DistributedLocking:Redis`）

| 键 | 默认 | 说明 |
|---|---|---|
| `ConnectionString` | `null` | standalone Redis；与 `Motte:Caching:Redis`、`Motte:Idempotency:Redis` 共用同一个 `IRedisClient` 单例；三处同时配置须同值，不同在组合期抛 `InvalidOperationException`；宿主显式注册的 `IRedisClient` 优先 |
| `KeyPrefix` | `null` | 空则回落成 `motte:<入口程序集名>:lock:`；两个应用共用一个 Redis 库时键不互踩 |
| `LeaseDuration` | `60s` | 未续期时的存活上限；**1s..24h** |
| `RenewInterval` | `15s` | 看门狗续期间隔；`null` 关闭续期（仅当临界区可证明短于 `LeaseDuration`）；设了须 **≥100ms** 且 < `LeaseDuration` |

注册方式（与 Caching/Idempotency 一致）：配 `ConnectionString` 即自动装配；自定义拓扑（哨兵/集群/副本集）由宿主 `AddMotteRedisDistributedLocking(IRedisClient)` 或 `(string connectionString)` 接入。模块在依赖图中却没有 `IMotteDistributedLock` 时，应用初始化阶段直接失败，不静默禁用。就绪探针名 `distributed-lock`，仅随 provider 注册（`[MotteRegisterServices(Ignore = true)]` 手动登记，不在扫描闭包里误挂）。

## 门槛（每条都要能红，真 Redis 不可用时 skip）

| 断言 | 验证方式 | 读数 |
|---|---|---|
| 互斥 | 两个独立客户端/两个 `IRedisClient` 同名竞争 | 后者立即 `TryAcquireAsync(timeout:0)` 得 `null`；前者释放后后者立刻拿到 |
| 等待不空转 | 持锁时另一实例 `timeout:200ms` / `timeout:5s` | 200ms 等待在 <4s 内返回 `null`（不死等）；5s 等待在持有者释放后拿到，等待期间任务未完成 |
| 租约到期 | `LeaseDuration=1s`、`RenewInterval=null`，持有不释放 | 1.5s 后另一实例可拿；**旧持有者此时 Dispose 不会删掉新持有者的锁**（属主令牌校验），旧持有者再取仍拿不到；新持有者释放后可拿 |
| 看门狗续期 | `LeaseDuration=2s`、`RenewInterval=300ms`，持有 3.2s | 全程第二实例拿不到；释放后第二实例立即拿到 |
| 失锁感知 | 持锁期间从外部删除键（或让续期命令失败） | 一个续期周期内 `IsLost` 变 true、`HandleLostToken` 被取消；随后 Dispose 不抛 |
| 前缀隔离 | 两个 provider 用不同 `KeyPrefix`，同名 | 互不阻塞；默认前缀按入口程序集名生成 |
| 配置/注册 | `AddMotteApplication` 与直接 `AddMotteRedisDistributedLocking` 两条路 | 同值三处共享同一 `IRedisClient`、不同值组合期抛；显式宿主客户端优先；只引包不配连接串且模块在图中 → 应用初始化抛，且探针不在集合里 |
| 参数与选项 | 空白名字、负 timeout、`LeaseDuration` 越界、`RenewInterval` 50ms 或 ≥ `LeaseDuration` | 分别抛参数/选项异常，启动期报错指名键 |
| 探针 | 真 Redis / 不可达端点（`127.0.0.1:1,connectTimeout=300`） / 抛出或 `false` 的桩 / 非 QuickRedis 实现 | `distributed-lock` 成功；失败只回 `Health.DistributedLockingUnavailable`，响应不含地址；未注册 provider 时探针不存在 |

## 不做什么

- 不做内存/Local provider，不做 `QuickSql` provider（本轮）；不把现有 `IMotteRetentionGate`、Outbox/Inbox 租约迁到本契约上。
- 不做 RedLock/多数派、不做可重入锁、不做公平队列、不做读写锁/信号量、不做锁自动续到天荒地老的看门狗（续期失败按失锁处理，不做无限重试）。
- 不把锁当消息投递或作业调度用；不带租户/用户上下文魔法。
- 不在锁内代管工作单元或事务——锁只负责互斥，提交/回滚仍由调用方边界决定。

## 已确认口径（2026-12-25）

1. 包拆法：`Motte.DistributedLocking`（契约，无默认实现）+ `Motte.DistributedLocking.QuickRedis`（provider），沿用 Caching / Idempotency 拆法；不提供内存 provider。
2. 契约形状：`TryAcquireAsync(name, timeout, cancellationToken)` 返回句柄或 null，句柄带 `IsLost` / `HandleLostToken`；默认等待 0，`Timeout.InfiniteTimeSpan` 表示无限等；不另加 `AcquireAsync`（要抛异常的调用方自己 `?? throw`）。
3. 默认值：`LeaseDuration = 60s`、`RenewInterval = 15s`（看门狗默认开）、`KeyPrefix` 空则 `motte:<入口程序集名>:lock:`、节名 `Motte:DistributedLocking:Redis`。
4. 本轮只做 QuickRedis provider；`QuickSql` provider 不在本轮范围（等确有"不用 Redis 的单库部署"需求再加）。

## 实现时再定

- 版本号：`1.7.0`（新增能力、无破坏性变更；README 包数 39 → 41，docs/architecture、configuration、CHANGELOG、todo 已同步）。

## 本轮落了什么（2026-12-25，1.7.0）

两颗新包 + 测试 + 文档，另把 Caching / Idempotency 两处 QuickRedis 注册扩展的冲突提示语从「caching and idempotency」改为「caching, idempotency and distributed locking」（三处共用同一个 `IRedisClient` 的规则不变）：

| 项目 | 内容 |
|---|---|
| `src/Motte.DistributedLocking` | `IMotteDistributedLock`、`IMotteDistributedLockHandle`、`MotteDistributedLockingModule`（只出契约，不注册实现） |
| `src/Motte.DistributedLocking.QuickRedis` | `MotteRedisDistributedLockingOptions`（节名 `Motte:DistributedLocking:Redis`，默认 `LeaseDuration=60s`/`RenewInterval=15s`，`KeyPrefix` 空则 `motte:<入口程序集名>:lock:`）、`QuickRedisMotteDistributedLock`（包装 QuickRedis 的 `AcquireAsync`；`SET NX PX` 获取、Lua 属主比较删除/续期、看门狗默认开）、`QuickRedisMotteDistributedLockHandle`（捕获失锁令牌、释放错误不抛）、`MotteDistributedLockingQuickRedisModule`（配置绑定 + `ValidateOnStart` + 应用初始化缺 provider 即拒）、`MotteRedisDistributedLockingServiceCollectionExtensions`（`AddMotteRedisDistributedLocking(IRedisClient)` / `(string)`，三处连接串共享与冲突检查）、`MotteRedisDistributedLockingProbe`（`distributed-lock`，`Health.DistributedLockingUnavailable` 不泄露地址） |

门槛读数（2026-12-25 实跑本机整册：540 条 / 518 通过 / 22 skip / 0 失败；skip 全是既有 `MOTTE_LIVE_DB` 活库行，本机 Redis 靶可用，9 条锁用例实测全绿）：

| 断言 | 用例（`MotteRedisDistributedLockingTests`） | 实测读数 |
|---|---|---|
| 互斥与即时释放 | `TryAcquire_IsMutuallyExclusive_AndReleaseLetsAnotherClientAcquireImmediately` | 两独立客户端同名：后者立即 `null`；释放后后者立即拿到；另一名字互不阻塞 |
| 等待与超时 | `Waiter_AcquiresWhenTheHolderReleases_AndGivesUpAfterTheTimeout` | 200ms 等待约在超时后返回 `null`（断言 <4s）；5s 等待在持有者释放后拿到，等待期间任务未完成 |
| 租约过期与属主保护 | `ExpiredLease_AllowsTakeover_AndTheStaleHolderCannotReleaseTheNewLock` | 1s 租约不续期：1.5s 后第二客户端接管；旧持有者 Dispose 后第三实例仍拿不到新锁；新持有者释放后恢复可拿 |
| 看门狗续期 | `Watchdog_RenewsTheLeaseBeyondItsDuration` | 2s 租约 / 300ms 续期持锁 3.2s：`IsLost=false`，第二实例始终拿不到；释放后立即可拿 |
| 失锁感知 | `LostLock_IsReportedAndCancelsTheHandleLostToken` | 外部 `DEL` 键后 3s 内 `IsLost` 变 true、`HandleLostToken` 已取消，Dispose 不抛 |
| 取消无限等待 | `CancellingAnUnboundedWait_ThrowsInsteadOfReturningNull` | `Timeout.InfiniteTimeSpan` 等待中取消令牌 → `OperationCanceledException` |
| 释放失败不抛 | `Dispose_IsBestEffortWhenTheReleasePathIsGone` | 持锁后先销毁客户端再 `DisposeAsync`：不抛异常（租约为兜底），测试结尾清掉残留键 |
| 前缀隔离 | `DifferentPrefixes_DoNotContendOnTheSameName` | 两个前缀同名同时持有 |
| 探针就绪 | `Probe_ReportsTheRedisEndpointReady_AndKeepsItsStableName` | 名称 `distributed-lock`，真 Redis 下 `CheckAsync` 成功 |

离线用例（`MotteDistributedLockingTests` 9 条 + `MotteRedisConfigurationTests` 新增 6 条）：模块初始化缺 provider 在 `InitializeAsync` 抛 `MotteModuleException`（内层 `InvalidOperationException` 指名 `Motte:DistributedLocking:Redis` 与 `AddMotteRedisDistributedLocking`），初始化前 `IMotteDependencyProbe` 集合里没有 `distributed-lock`；配置绑定与显式注册均装配 `QuickRedisMotteDistributedLock`；选项越界（租约 500ms / 25h、续期 ≥ 租约、续期 50ms）在构造期抛 `ArgumentOutOfRangeException`；空白名字/负 timeout 在碰 Redis 前抛参数异常；默认前缀按入口程序集名；`AddMotteRedisDistributedLocking` 注册单例与探针；探针遇非 QuickRedis 实现返回成功、遇抛出/`false` 返回 `Health.DistributedLockingUnavailable` 且不包含底层消息（`secret-host` 不出现）；真不可达端点（`127.0.0.1:1,connectTimeout=300`）下 5s 预算内返回 `Health.DistributedLockingUnavailable`，消息不含 `127.0.0.1`；三处连接串同值共享单例、不同值任一顺序与模块配置路径都在组合期抛 `Conflicting Redis connection strings`、显式宿主客户端优先。

## 审查修复与改坏看红（2026-12-25）

代码审查发现 4 条低级别项并已修：计划文档 `RenewInterval` 下限与门槛表数字对齐实现/用例；补不可达端点探针用例与「模块无 provider 时探针不在集合」断言；看门狗用例从 1s/200ms/2.3s 放宽到 2s/300ms/3.2s；新增「先销毁客户端再 DisposeAsync 不抛」用例并把释放失败从"未验证"移出。

四条守卫逐条改坏确认变红后已恢复：

| 突变 | 变红用例 |
|---|---|
| `RenewInterval` 下限 100ms 改成 1ms | `Options_RejectImpossibleLeaseAndRenewalBounds`（1 failed） |
| 模块初始化检查 `is null` 反转成 `is not null` | 三条模块用例同时红（缺 provider 的初始化失败不再抛） |
| 句柄 `DisposeAsync` 去掉 try/catch | `Dispose_IsBestEffortWhenTheReleasePathIsGone`（`ObjectDisposedException`） |
| 摘掉探针上的 `[MotteRegisterServices(Ignore = true)]` | `Module_InitializationFailsWithoutAConfiguredConnectionStringOrExplicitLock`（扫描误挂探针，解析缺 `IMotteDistributedLock`） |

## 还没验证

- **主从切换窗口**：按口径只保证单 Redis 主节点下的互斥；未在真实 failover 上测"锁未复制即切换导致短暂双持"，文档已诚实写明，不宣称 RedLock 强度。
- **`QuickSql` provider**：本轮不做，单库无 Redis 的部署暂只能用 QuickRedis provider；`MotteRetentionGate` 的行租约仍独立存在。
- **`RenewInterval=null` 下的自然过期失锁感知**：QuickRedis 的看门狗关闭时不会主动探测自然过期，`IsLost` 保持 `false` 直到显式续期/释放；契约文档已写清，未额外造包装层去改这一上游语义。
- **释放失败**：已覆盖「客户端已销毁时 `DisposeAsync` 不抛」；未对真实网络中断/协议错误做故障注入。
