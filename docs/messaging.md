# 消息队列、RabbitMQ 与 Outbox/Inbox（Phase 5）

设计口径见 [architecture.md](./architecture.md) §9.2、§10.1 与 §4 模块边界。本文件记录本轮已落地的形状、默认值、实测口径与剩余边界；改了代码没改这册，就算没改完。

**状态**：P1–P3 与收尾项已落地（2026-12-19），并完成一轮独立代码审查修复。离线测试册 491 条 / 0 失败 / 22 skip；2026-12-19 实跑 RabbitMQ 真机 4 条（发布确认、重试死信、断线重连、死信回放）、PostgreSQL/MySQL 活库各 1 条均通过。

## 目标与边界

把集成事件（跨模块/跨进程）这条链路补齐：统一契约 + 本地有界队列 + RabbitMQ provider + QuickSql 上的 Outbox/Inbox。交付语义是 **at-least-once + 幂等去重 + 最终可恢复**，不宣称 exactly-once，也不做跨 SQL 与 broker 的单一事务。

不在本轮：领域事件 `IMotteEventBus`（已是本地同事务路径，见 §9.2）、QuickJob/后台作业（另出计划，见 [todo.md](./todo.md)）、SignalR、短信、对象存储 provider。

## 落地形状

### 模块与依赖

| 项目 | 负责 | 依赖 |
|---|---|---|
| `Motte.EventBus.Abstractions`（扩面） | 集成事件契约、`MotteEventEnvelope`、总线/处理器/传输/收发件箱/派发器接缝、`MotteEventBusOptions`、JSON 工具 | Core |
| `Motte.EventBus.Local`（扩面） | 本地有界 `Channel<T>` 传输、单进程分发 worker（独立 scope + 重试 + 本地死信）、保留领域事件路径 | Core、Uow、Abstractions、MultiTenancy.Abstractions、Security |
| `Motte.EventBus.QuickSql`（新） | `MotteEventOutbox` / `MotteEventInbox` 表与 schema 贡献、UoW 入箱、派发/收件 runner、租约、保留清理 participant | Core、Abstractions、Local、QuickSql、Uow |
| `Motte.EventBus.RabbitMq`（新） | RabbitMQ 传输（publisher confirm）、拓扑声明、消费回执、retry/DLQ、重连、健康探针 | Core、Abstractions、Local、RabbitMQ.Client 7.3.1 |

### 已定口径（评审时确认）

1. **契约命名**：`IMotteIntegrationEvent`（标记）、`IMotteIntegrationEventHandler<TEvent>`（另有无泛型接口供索引派生）、`IMotteIntegrationEventBus.PublishAsync<TEvent>`，与本地领域事件 `IMotteEventBus` / `IMotteDomainEventHandler<T>` 完全不混用。入站接缝是 `IMotteEventReceiver`，派发接缝是 `IMotteIntegrationEventDispatcher`，收发箱接缝是 `IMotteIntegrationEventOutbox` / `IMotteIntegrationEventInbox`。
2. **事件名与版本**：默认事件名是 CLR 全名（`MotteIntegrationEventName.For<T>()`），闭合泛型只拼接泛型定义与类型参数全名、不包含程序集版本/公钥，保证升级后名称稳定；`EventVersion = 1`；`MotteEventEnvelope.MessageId` 为 GUID 字符串，载荷 JSON（Web 默认命名策略、大小写不敏感）。当前未实现跨版本 schema 升级转换；反序列化失败按处理失败进入重试/死信/弃置路径，不无限重试。
3. **本地队列**：`Channel<T>` 有界，默认容量 **1000**、满时 **Reject**（`MotteEventQueueFullException` 带 `Capacity`，不静默丢弃；可配 `Wait` 阻塞等待）、默认 1 个 worker、每事件最多 5 次尝试、间隔 200ms、停机最多等 5s drain；耗尽进入内存死信队列 `MotteLocalDeadLetterQueue`（容量 256，`Snapshot()` 可查）。进程重启丢失是明示语义；持久化由 Outbox + RabbitMQ 提供。`Publish` 在无当前 UoW 或未注册 Outbox 时直接进传输；有 UoW 且注册了 Outbox 且 `UseOutbox = true` 时只写 Outbox 行，不立即发布；事务 UoW 内未走 Outbox 时延后到 commit 成功后的 post-commit 回调再投递，回滚不发布。
4. **Outbox / Inbox 默认值**：`Motte:EventBus` 下表。`UseOutbox = true`、`InboxEnabled = true`；轮询 2s；Outbox 批量 100、最多 10 次尝试、基础退避 10s（指数翻倍、上限 1 天，耗尽 `Status = Abandoned`）；Inbox 批量 100、最多 10 次重试（第 11 次失败标记 `Discarded`）、基础退避 10s、上限 1h。派发/收件租约复用 `IMotteRetentionGate`（`MotteRetentionLease` 表），租约名 `eventbus:outbox` / `eventbus:inbox`，默认 30s；Isolation 不依赖 Redis。两个 runner 每轮先按 `MotteTenantDatabaseTargets` 列出共享库与每个独立库租户，切到完整 `TenantInfo` 后按目标库分别取租约、查询、处理与失败回写；消费入口与 Inbox 处理按信封/行上的租户 id 经 `MotteTenantScope.ResolveAsync` 解析完整 `TenantInfo` 再切租户（`Change(long?)` 会丢掉存储模式，不能用于库路由）。Outbox/Inbox 存储延迟到实际写入时解析作用域 ORM，避免在接收器构造阶段就把 ORM 钉在共享库。
5. **Outbox/Inbox 表**：`MotteEventOutbox` 主键 `MessageId`（`QuickColumn(Length=64)` 兼容 MySQL）、状态 `Pending=0` / `Abandoned=1`、`Attempts`、`NextAttemptAt`；`MotteEventInbox` 主键 `MessageId`、状态 `Pending=0` / `Processed=1` / `Discarded=2`、`RetryCount`、`NextAttemptAt`、`CompletedAtUtc`。Inbox 处理在独立 scope + UoW 中执行：处理器写入与“标 Processed”同事务提交，处理器抛异常则一起回滚，再在事务外更新重试计数/下次时间或 `Discarded`。
6. **RabbitMQ**：选项节 `Motte:EventBus:RabbitMq`，连接串来源是宿主配置 / 环境变量 / 本地忽略文件（`motte-test.rabbitmq.connection.local.txt`，不入库）；默认拓扑是 **durable topic exchange**（`ExchangeName = Motte`，`BindingKey = #` 可收紧）与每客户端 durable queue `ClientName`，开启 publisher confirm 与持久消息；消费手动 ack（无 Inbox 时处理器完成后 ack；有 Inbox 时入箱成功后 ack，由 Inbox runner 异步处理）。失败按 `x-retry-count` 进 `<ClientName>.retry`（per-message TTL 延迟，TTL 到期死信回主队列），超过 `MaxRetryCount` 进 `<ClientName>.dead`，头带 `x-original-routing-key`、`x-exception-type`、`x-exception-message`；重试发布成功后 ack 原消息。连接失败按 `ReconnectDelay`（默认 5s）循环重连；配置缺失/越界启动即拒。健康探针名 `rabbitmq` 只在安装本模块时显式注册，失败只回答 `Health.RabbitMqUnavailable`，不泄露连接串。死信回放由 `RabbitMqDeadLetterReplayer.ReplayAsync(maxMessages, beforeRepublish?, ct)` 提供：从 `.dead` 取消息、按 `x-original-routing-key`（缺失时用信封事件名）重新发布到 exchange 并收到 confirm 后 ack 原死信，剥离重试/异常头以给予新的重试预算；`beforeRepublish` 回调可在重发前按 `MessageId` 重置 Inbox 行，失败则停止本轮回放并把该消息留回死信队列。
7. **保留清理**：`Motte:Retention` 新增 `EventInboxRetention`（默认 2h，清理已处理/已弃且 `CompletedAtUtc` 早于截止的行）与 `EventOutboxRetention`（默认 7d，清理已弃且 `CreatedAtUtc` 早于截止的行）；设了必须 ≥1 分钟，`null` 永久保留。participant 名 `event-boxes`，挂在既有保留轮与租约上。

## 实测与验收

| 阶段 | 用例 | 实测结论 |
|---|---|---|
| P1 本地队列 | `MotteIntegrationEventBusTests` 9 条 | 有界队列容量满 Reject 抛 `MotteEventQueueFullException` 且不增长；Wait 模式在容量释放前阻塞；处理器顺序与约定发现；处理器激活优先使用容器内已自注册的实现实例；首次失败重试成功后恰好投递一次；耗尽记录死信（含尝试次数与异常）；停机等待在途处理完成后再退出。原 `LocalIntegrationEventTransport` 用 `DropWrite` 时 Reject 用例变红（静默丢弃使 `TryWrite` 返回真），已改回 `Wait` + `TryWrite` 判定。 |
| P2 QuickSql 事件箱 | `MotteEventBusQuickSqlTests` 10 条（SQLite）+ `MotteEventBusTenantDbTests` 3 条（SQLite 共享库 + 独立库租户）+ `MotteEventBusLiveDbTests` 2 条（PG / MySQL，`MOTTE_LIVE_DB=1`） | Outbox 行随 UoW 提交/回滚，提交前不发布；Runner 确认发布后删行；发布失败按退避更新次数并最终 Abandoned；租约被占用时第二派发器返回 0，两个并发派发器只有一份发布；Inbox 按 `MessageId` 去重，重复入箱返回 false；处理器写入与 Processed 同事务提交、失败一起回滚；退避、到期才处理、超限 Discarded；保留清理删旧已完结记录并保留新鲜/待处理行。独立库租户：发布与接收分别落入租户库，runner 一轮覆盖共享库与租户库，处理器看到租户上下文；积压 gauge 汇总共享库与租户库待处理行（各 2 合计 2）。PG / MySQL 实跑建表、Outbox 提交派发、Inbox 去重处理通过。租约门禁做过突变验证：去掉 `permit is null` 早退后租约竞争用例变红，恢复后转绿。 |
| P3 RabbitMQ | `MotteRabbitMqEventBusTests` 6 条 | 真机 4 条：发布确认后消费并 ack；处理器抛异常后经 50ms 延迟重试再次投递（共 2 次），按 `MaxRetryCount=1` 进 `.dead`，死信体与 `x-retry-count=2`、原始 routing key、异常消息头正确（含抓出并修复第二次失败覆盖 `x-original-routing-key` 的缺陷）；经本地 TCP 中继断开全部连接并恢复后消费端自动重连、发布链路重建后事件继续投递；`RabbitMqDeadLetterReplayer` 将死信经原 exchange/routing key 重发，处理器修复后成功消费且回调收到信封。另 2 条离线：探针失败（对不可达端点返回 `Health.RabbitMqUnavailable` 不泄露连接串）、缺参/越界配置 `Validate` 拒绝。 |

## 运维与可观测性

- 指标（`MotteDiagnostics`，标签一律低基数）：`motte.eventbus.outbox`（`outcome=published|failed|abandoned`）、`motte.eventbus.inbox`（`outcome=duplicate|processed|failed|discarded`）、`motte.eventbus.broker_failure`（`outcome=retry|dead_letter|requeued`）、`motte.eventbus.duration`（Histogram ms，`stage=outbox_publish|inbox_dispatch|broker_consume`）、`motte.eventbus.outbox_pending`（Gauge long，待派发行跨共享库+独立库合计）、`motte.eventbus.inbox_pending`（Gauge long，待处理行跨共享库+独立库合计，宿主持有并启动 `MotteEventBusBacklogProbe` 时上报）。
- 健康：`/health/ready` 运行 `rabbitmq` 探针（仅安装 `Motte.EventBus.RabbitMq` 时登记），失败响应只说探针名与状态。
- Inbox 排障：查 `MotteEventInbox` 中 `Status = 0`（待处理，看 `RetryCount`/`NextAttemptAt`）、`1`（已处理）、`2`（已弃，看 `CompletedAtUtc` 与日志中的错误）；已弃事件对应死信在 `<ClientName>.dead`。
- DLQ 回放步骤（手工或调用 `RabbitMqDeadLetterReplayer`）：
  1. 先定位根因并修复；用消息 `MessageId` 查 `MotteEventInbox` 与 `MotteEventOutbox` 状态，避免重复或盲放。
  2. 若 Inbox 已有同 `MessageId` 的 `Discarded` 行，先删除该行或把其状态重置为 `Pending` 且 `RetryCount = 0`、`NextAttemptAt = now`（否则唯一键会把重放当重复拒收）。用代码回放时把这一步放进 `beforeRepublish` 回调，可按信封 `MessageId` 自动定位与重置。
  3. 调用 `RabbitMqDeadLetterReplayer.ReplayAsync(maxMessages, beforeRepublish, ct)`：它从 `<ClientName>.dead` 取消息、核对头里的 `x-original-routing-key` 与 `x-exception-*`，剥离内部重试/异常头后按原 routing key 重发到 exchange（收到 confirm 才 ack 原死信；缺失原 routing key 时回退信封事件名）。手工方式则用管理界面或 shovel 做同样的事。
  4. 观察主队列确认 ack、死信队列清空、Inbox 状态转为 `Processed`。不要无审计地批量清空死信队列；回放前确认消息不含访问令牌/敏感个人数据。
- 日志不打印信封 payload 正文；相关性 id 沿 envelope 传递（发布时取 `IMotteCorrelationIdProvider`）。

## 代码审查修复（2026-12-19）

- Inbox 写入不再把所有 `DbUpdateException` 当作重复：只有按 `MessageId` 能查到已存在行才返回 false，其它存储冲突（例如唯一约束/列约束）原样抛出，避免消费者误 ack 丢消息；新增唯一索引冲突用例。
- Outbox/Inbox runner 按目标库隔离故障：某个租户库不可用时继续处理其余目标库，最后抛出首个失败；失败批次立即结束本轮，避免重试延迟为 0 时同一批行在单轮内反复冲刷；租约释放失败只记 warning，不覆盖本轮结果。
- Inbox 失败回写使用目标库对应租户（共享库遇到已移除租户时回退宿主库）并限制 `Status == Pending`，不再因租户解析失败阻塞整批行。
- RabbitMQ 配置校验新增 amqp/amqps URI、重试/死信后缀非空且互异；重试计数头对负数与大数做夹取；消费等待改用 `WaitAsync`；类型解析缓存监听程序集加载，避免延迟加载程序集的事件永久判为未知。
- 积压 gauge 单个租户库读取失败时跳过该库并记 warning，不再用 0 覆盖全部读数。

## 剩余说明

- **事件名与 schema 升级**：版本号固定 1，未实现跨版本载荷转换；需要演进时再引入显式版本映射。
- **未知事件类型**：RabbitMQ 默认 topic exchange + `#` 绑定会收到其他服务事件名；查不到本进程事件类型/处理器的事件由 `IntegrationEventBus.DispatchAsync` 记 debug 后确认消费（跨服务共享 exchange 的预期行为），需要严格隔离时收紧 `BindingKey` 或每服务不同 exchange。
- **本地队列/DLQ 深度**：outbox/inbox 待处理行数已由 gauge 上报；本地内存队列深度与 RabbitMQ 死信队列消息数未出专门 gauge。

## 参考实现（语义借鉴，不直接拷代码）

- `F:\Wingsoft\Wingsoft.Cloud\Framework\src\Volo.Abp.EventBus\Distributed\`：分布式事件基类、OutboxSender、InboxProcessor、失败策略（Retry/RetryLater/Discard）、清理周期。
- `Volo.Abp.EventBus.RabbitMQ` + `Volo.Abp.RabbitMQ`：连接/通道池、序列化、消费回调、publisher confirm、重试与死信队列。
- `Volo.Abp.QuickSql\...\DistributedEvents\`：Outbox/Inbox 表实体与仓储接线。
- `docs/event-outbox-inbox.md`、`docs/rabbitmq-event-retry.md`：Outbox/Inbox 与 broker 重试/死信的分工、2 秒轮询与 20s 起指数退避、死信停车与回放口径。

## 后续

QuickJob Host / QuickSql JobStore、SignalR、短信、对象存储 provider 各自出计划，分别验收。
