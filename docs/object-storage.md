# 对象存储（Phase 5 · 本轮计划）

设计口径见 [architecture.md](./architecture.md) §11.3，本文件只写**本轮要落的形状、可证伪的门槛、以及什么还没实测**。改了代码没改这册，就算没改完。

## 本轮的问题

给业务一个"存字节 + 存元数据"的能力，并且**授权由服务端裁决**：知道 object key 不等于能读，跨租户拿不到别人的对象。这一族的第一版只回答一个问题——契约与本地 provider 的行为是否可钉住，远端 provider 是否有靶可验。

## 形状

三个项目，跟 `Motte.Idempotency` / `Motte.Idempotency.QuickSql` 同一种拆法：

| 项目 | 内容 | 依赖 |
|---|---|---|
| `Motte.BlobStoring` | `IMotteBlobStorage` 契约、能力声明、`MotteBlobMetadata`、路径/键规则、**local provider**（开发/测试）、选项与启动校验 | Core |
| `Motte.BlobStoring.QuickSql` | 元数据落库（`MotteBlobRecord`：`OwnerKey` 复合唯一、SHA-256、长度、content type、creator、bucket/provider、时间）+ 按 `DbSet` 自动发布的仓储 | QuickSql |
| `Motte.BlobStoring.Minio` | MinIO SDK 适配（写/读/删/`StatObject`/预签名 GET-PUT），能力声明按实测填 | BlobStoring、Minio SDK |

阿里云 OSS 与短信、SignalR 一样属于"没有靶就不写"的一类，见最后一节。

### 契约要点

- **key 由服务端生成**：`{bucket}/{tenantScope}/{yyyy}/{MM}/{guid}/{safeName}`。调用方给的是 `container`（逻辑桶名，白名单字符）与一个显示用的文件名，两者都要过清洗；任何含 `..`、路径分隔符、盘符、绝对路径的输入当场拒，不落盘也不发请求。
- **元数据是事实来源**：读、删、签发访问都先查元数据行并按行里的 `OwnerKey` 判租户，再碰 provider。找不到行 = 当作不存在（不给"存在但你不能读"这种泄露）。
- **授权是贡献者**：`IMotteBlobGrantEvaluator` 带 `[MotteCollectionContract(Scoped)]`，框架默认实现只放行创建者本人同租户内访问；业务模块加自己的 evaluator 放宽（例如客服工单场景）。宿主显式注册始终优先（§3.4）。
- **能力声明而不是假设**：`MotteBlobCapabilities` 上有 `SignedReadUrls` 等位。不支持签发时 `CreateReadAccessAsync` 返回 `null`，调用方走框架代理下载——不把桶改成公开桶。
- **写序**：先写字节 → 再插元数据行（同一工作单元）；插行失败时尽力删掉刚写的对象，并且**错误照原样冒出来**，不谎报成功。
- **删除序**：事务边界内元数据行删随事务，字节删除挂到提交后回调——回滚时行与字节都还在；无事务时先删字节再删行，provider 拒绝删字节则行仍在、调用可重试。

## 门槛（每条都要能红）

| 断言 | 量具 | 读数 |
|---|---|---|
| 大文件流式，不整份进内存 | 喂超过容器上限的按需生成流，读**源流被消费到的位置** | 拒绝时只读了 ≤ ceiling + BufferSize 字节；库里不留对象。**不用 `GC.GetAllocatedBytesForCurrentThread`**：`await` 续延可能落到别的线程池线程，那前后差量的不是同一张账（实测在纯缓冲路径上报出过 11 MB） |
| 路径穿越被拒 | key/文件名注入 `..`、`%2e%2e`、绝对路径、盘符 | 每种都返回 `Blob.InvalidKey`，磁盘上无任何新文件 |
| 跨租户读/删/签发全拿不到 | A 租户写、B 租户四件操作 | 全部按"不存在"处理；B 的删除不影响 A 的对象 |
| 越界的预签名时长启动即拒 | `Motte:BlobStoring:MaxSignedUrlLifetime` 写成 7 天 | 启动抛，指名哪个键越界（`ValidateOnStart`） |
| provider 故障不谎报 | 本地 provider 指向只读目录 / 不存在的根 | `SaveAsync` 失败，元数据表零行 |
| 元数据与字节一致 | 写入后 `StatAsync` 对长度与 content type | 与行内记录一致；不一致时报 `Blob.Drift` |

## 不做什么

- 不做客户端直传表单（`PresignedPostPolicy`）、不做版本化/对象锁/生命周期规则、不做服务端加密与 KMS、不做病毒扫描（只留 `IMotteBlobScanParticipant` 之外的余地，本轮不建接口）、不做 CDN 签名、不做跨桶/跨区复制。
- ~~保留期不接数据保留轮~~ —— 已接（见待确认第 3 项），但**每个桶各自的配额与保留期**仍不做：现在只有根上的一档 `BlobRetention`，按容器分档要等真实用量逼出来再加。
- 不做"任意 provider 通用适配器"：MinIO 与 OSS 各写各的，不共享未经验证的签名语义（§11.3）。

## 本轮落了什么

两颗新包：`Motte.BlobStoring`（契约 + 本地 provider + 框架默认授权）与 `Motte.BlobStoring.QuickSql`（`MotteBlob` 元数据表 + 结构贡献）。门槛册的读数（2026-12-16 实跑，20 条用例全在 `MotteBlobStoringTests`，无服务器）：

| 断言 | 读数 |
|---|---|
| 流式而非整份进内存 | 容器上限 4 MiB，喂 8 MiB 的按需流：`Blob.TooLarge`，源流只被读了 ≤ ceiling + BufferSize 字节（断言 `payload.Position`），库里无对象、表里 0 行 |
| 路径穿越 | 五种恶意显示名（`../../etc/passwd`、`C:\...`、绝对路径、`....`、纯空格）全部 `Blob.InvalidKey`；直接给 provider 递 `../../escape` 同样被拒（provider 二次核 root 前缀） |
| 跨租户 | 另一租户 find/open/delete/share 四种问法都回 `Blob.NotFound`，原租户仍可读；**同租户不同主体**也一样（授权走贡献者，不靠过滤器） |
| 预签名上限 | 支持签名的 provider 在 3 天请求时回 `Blob.Unsupported`，10 分钟放行；本地 provider 从不签（没有可信签发方） |
| provider 谎报长度 | 少报一字节的 provider → `Blob.Drift`，元数据表 **0 行** |
| provider 不可达 | root 指向一个普通文件 → `Blob.ProviderUnavailable`，元数据表 **0 行** |
| 未声明的容器 | 一个字节都没读之前 `Blob.UnknownContainer` |

两条门禁按"改坏再看红"验过：把默认授权贡献者改成永远弃权，`StrangerCannotReadEvenWithTheKey` 当场红；把长度核对比去掉，`ProviderOverstatingItsLength` 当场红。全仓 Release 零警零错，离线册 459 条 / 0 失败 / 20 skip（skip 仍是跨 Provider 活库行）。

## 什么还没验证

- **MinIO**：包还没写。局域网那台 228 上的 minio 容器活着（`/minio/health/live` 200、根 403 = 默认私有），但没有桶与访问密钥就没法证——`Minio 7.0.0` 的 `PutObjectAsync`/`GetObjectAsync`/`StatObjectAsync`/`PresignedGetObjectAsync`/`PresignedPutObjectAsync` 已按发布件核对存在（读 `lib/net8.0/Minio.xml`），**但能力位要等真跑过才写**。
- **阿里云 OSS**：无靶，整颗包未写。§11.3 明写两者不共享未经验证的签名语义，所以不做"通用 S3 适配"糊过去。
- 重启恢复、multipart 分片边界、provider 故障切换：等 MinIO 活靶接上再定，现在一句都不宣称。

## 待确认

1. MinIO 活靶：给我一台可用 endpoint + bucket + 一对 access key（写成 `motte-test.minio.local.txt`，已在 `.gitignore` 口径内），还是这轮先只落本地 provider？
2. 默认授权：只放行"创建者本人"够不够，还是要框架默认放行"同租户任意成员"、由业务收紧？
3. 元数据表是否随 `Motte:Retention` 加一种可删数据 —— **已接**：`MotteBlobRetentionParticipant`（`stored-objects`）挂 `Motte:Retention:BlobRetention`，默认 `null` 一个不删（与审计同口径），设了必须 ≥1 天；删的顺序是"先问 provider 要字节、再删行"，provider 已从配置里消失的行照删并记一条 warning（留着只会让每轮重试同一个够不着的对象）。两条用例分别证：默认关时 400 天前的对象仍在，开了以后行与文件一起消失；把 participant 用环境变量摘掉、或把默认值改成 30 天，各自精准变红。

## 补偿也补不掉的那个窗口

进程在"字节已写进 provider、事务尚未提交"之间被杀：数据库里没有行，内存里没有工作单元，没有任何东西会来删那个对象。**跨桶与数据库不存在一个事务**，所以这不是能靠挂回调解掉的——诚实的做法是承认它是孤儿，并留一个部署侧的清扫：按 provider 列 key、比对元数据表、删掉没有主的名（MinIO 那轮接活靶时一起定，别在没有靶的时候编规则）。

## 审查记录（2026-12-16，审的是本轮自己的产出）

两路并行审（新包产品码一路、可观测性一路），逐条自己复核后才动手。全部已修，除注明：

| # | 症状 | 触发 | 修法 | 证据 |
|---|---|---|---|---|
| 1 | `LocalRoot` 带尾分隔符时**每个操作都报 `Blob.InvalidKey`**，谎称路径逃逸 | 配置文件写 `"C:/blobs/"`，极常见；测试用的 root 恰好没尾分隔符所以全绿 | 边界比较前 `TrimEnd` 两种分隔符 | 新用例 `LocalRootWithTrailingSeparator_StillStoresAndReads`；改回去后当场红 |
| 2 | 超限或 IO 中途失败留下**无人可名的孤儿文件**（GUID 段从没入库，谁也删不掉） | 每次攻击性超限上传净增 ≤ ceiling 字节磁盘占用 | provider 写循环套 catch：先关句柄再删半成品；`OperationCanceledException` 也算 | 新用例断言拒绝后 root 为空；去掉 `TryDelete` 后 `Assert.Empty` 报"Collection was not empty" |
| 3 | 元数据库不可达被改写成 `Blob.NotFound` | DB 抖动时调用方可能据此清理自己的业务引用 | 只有 store 自己说 `NotFound` 才折叠，其余原样上报 | 新用例 `StoreBeingUnreachable_IsNotReportedAsMissing`；改回折叠后红 |
| 4 | `Capabilities` 永远返回**默认 provider** 的，容器点名别的 provider 也说错 | 默认 local + 容器走可签名 provider 时，调用方以为不能签发 | 改成 `CapabilitiesFor(container)`（未发布，直接换签名）；签发前还查 provider 能力位 | 新用例 `Capabilities_AnswerForTheContainerAskedAbout`；改回硬编码默认后红 |
| 5 | `MotteBlobStoringOptions` 上的 `[Range]/[Required]` **一条都不生效** | 框架的 `context.Bind` 不跑 `ValidateDataAnnotations`（全仓 grep 无一处） | 删掉装饰性特性，规则集中到 `MotteBlobStoringValidator`（`IValidateOptions`）并 `ValidateOnStart`；报错能指到具体键 | 新用例 `ImpossibleBufferSizes_StopTheHostInsteadOfTheRequest`；摘掉注册后红 |
| 6 | 外层工作单元回滚时字节成孤儿 | **已修**：写成功后把 `MotteBlobWriteCompensation` 挂进**事务型**环境工作单元（`IMotteUnitOfWorkParticipant.RollbackAsync` 覆盖显式回滚、提交失败、未提交即释放三条路），回滚时删对象，删不掉只记 warning 绝不让清理盖住真错误 | 三条用例 `RollbackAfterWrite_…` / `AbandonedUnitOfWorkAlsoCompensates` / `CommitKeepsTheObjectAndTheRowTogether`；把补偿用环境变量关掉后**恰好前两条红、提交那条仍绿** |
| 7 | `Stat` 能力位是空承诺（枚举里有，接口上没有任何对应方法），本地 provider 却举着 | 调用方按能力分支时拿到无法兑现的旗标 | 删掉该枚举位，本地 provider 报 `None` | — |
| 8 | `File.Exists` 与 open 之间文件被删 → 报 `ProviderUnavailable` | 竞态窗口极窄，但违反"缺失答 NotFound" | 单独 catch `FileNotFoundException` → `NotFound` | UNVERIFIED（竞态无法稳定复现，只按代码路径确认） |
| 9 | Windows 保留名（`CON`/`NUL.txt`/`COM1`）能进 leaf | 本机新版 Windows 已放宽，老部署上会变成一个永久性错误配上"暂不可达"的码 | 清洗时拒保留设备名 | UNVERIFIED（本机复现不了老行为，属防御性收紧） |
| 10 | 调用方的源流到底谁关，契约没写 | 传 FileStream/请求体的调用方按"框架收下了"就会漏关句柄 | 文档定死：**调用方保留所有权**，框架不关（`MotteBlobWriteRequest` 与接口注释都写了） | — |

审查还确认了三件我当时不确定、但**查过没问题**的事：扫描按 `ServiceType+ImplementationType` 去重，所以模块里的 `TryAdd*` 不会让 provider 变成两份；Scoped 的 `MotteBlobStorage` 注入 Singleton provider 合法且必要；写侧 `TenantId` 由 AOP 盖章、读侧由强制过滤器兜，跨租户与非创建者两条路各自都能测红（它们是独立的闸，不是一个开关的两种表现）。

同轮在可观测性那路审出并已修的，记在 [todo.md](./todo.md) 与本文件同级：探针从"引用包就登记"改为"依赖存在才登记"（否则引用 QuickRedis 而未配连接串的宿主，`/health/ready` 是 500 而不是 503）、ready 端点对探针列表本身建不起来兜成 503、每颗探针 5 秒预算、迁移耗时直方图补失败样本、跨租户重入计 `rejected`、幂等计数器把没查库就拒的三条也计上、以及指标文档写的取值集合与代码实际发的不一致。

## 续审（2026-12-19，对写/删事务边界与约定注册的追补）

| # | 症状 | 修法 | 证据 |
|---|---|---|---|
| 11 | 非事务工作单元的边界退出时仍调用回滚钩子：插入已即时提交，补偿却删掉字节，留下指向空对象的行 | 写补偿只在 `Options.IsTransactional` 时挂载 | 新用例 `NonTransactionalWrite_IsNotCompensatedWhenItsBoundaryIsAbandoned`；去掉 `IsTransactional` 守卫后红 |
| 12 | 事务内删对象先删字节再删行，之后回滚把行找回来而字节已经不在 | 事务边界内行删随事务、字节删挪到 post-commit 回调（提交后才删）；无事务保持先删字节再删行，provider 拒绝时行仍在可重试 | 新用例 `TransactionalDelete_WaitsForCommitAndLeavesBothUntouchedOnRollback`（回滚后行与字节都在，提交后两者才一起消失） |
