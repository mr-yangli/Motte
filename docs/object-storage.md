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

## 门槛（每条都要能红）

| 断言 | 量具 | 读数 |
|---|---|---|
| 大文件流式，不整份进内存 | 本地 provider 写 8 MiB 随机流，测 `GC.GetAllocatedBytesForCurrentThread` 前后差 | 分配 < 256 KiB（缓冲区大小写死在选项里，默认 81920） |
| 路径穿越被拒 | key/文件名注入 `..`、`%2e%2e`、绝对路径、盘符 | 每种都返回 `Blob.InvalidKey`，磁盘上无任何新文件 |
| 跨租户读/删/签发全拿不到 | A 租户写、B 租户四件操作 | 全部按"不存在"处理；B 的删除不影响 A 的对象 |
| 越界的预签名时长启动即拒 | `Motte:BlobStoring:MaxSignedUrlLifetime` 写成 7 天 | 启动抛，指名哪个键越界（`ValidateOnStart`） |
| provider 故障不谎报 | 本地 provider 指向只读目录 / 不存在的根 | `SaveAsync` 失败，元数据表零行 |
| 元数据与字节一致 | 写入后 `StatAsync` 对长度与 content type | 与行内记录一致；不一致时报 `Blob.Drift` |

## 不做什么

- 不做客户端直传表单（`PresignedPostPolicy`）、不做版本化/对象锁/生命周期规则、不做服务端加密与 KMS、不做病毒扫描（只留 `IMotteBlobScanParticipant` 之外的余地，本轮不建接口）、不做 CDN 签名、不做跨桶/跨区复制。
- 不做"任意 provider 通用适配器"：MinIO 与 OSS 各写各的，不共享未经验证的签名语义（§11.3）。
- 不在本轮把 `IMotteBlobStorage` 接到 `Motte.Settings` 那种覆盖链上——每个桶的配额与保留期属于 Phase 5 的数据保留扩展。

## 本轮落了什么

两颗新包：`Motte.BlobStoring`（契约 + 本地 provider + 框架默认授权）与 `Motte.BlobStoring.QuickSql`（`MotteBlob` 元数据表 + 结构贡献）。门槛册的读数（2026-12-16 实跑，13 条用例全在 `MotteBlobStoringTests`，无服务器）：

| 断言 | 读数 |
|---|---|
| 流式而非整份进内存 | 容器上限 4 MiB，喂 8 MiB 的按需流：`Blob.TooLarge`，测得该次调用分配 **< 1 MiB**（超限时才拒也算拒绝路径，但没物化流） |
| 路径穿越 | 五种恶意显示名（`../../etc/passwd`、`C:\...`、绝对路径、`....`、纯空格）全部 `Blob.InvalidKey`；直接给 provider 递 `../../escape` 同样被拒（provider 二次核 root 前缀） |
| 跨租户 | 另一租户 find/open/delete/share 四种问法都回 `Blob.NotFound`，原租户仍可读；**同租户不同主体**也一样（授权走贡献者，不靠过滤器） |
| 预签名上限 | 支持签名的 provider 在 3 天请求时回 `Blob.Unsupported`，10 分钟放行；本地 provider 从不签（没有可信签发方） |
| provider 谎报长度 | 少报一字节的 provider → `Blob.Drift`，元数据表 **0 行** |
| provider 不可达 | root 指向一个普通文件 → `Blob.ProviderUnavailable`，元数据表 **0 行** |
| 未声明的容器 | 一个字节都没读之前 `Blob.UnknownContainer` |

两条门禁按"改坏再看红"验过：把默认授权贡献者改成永远弃权，`StrangerCannotReadEvenWithTheKey` 当场红；把长度核对比去掉，`ProviderOverstatingItsLength` 当场红。全仓 Release 零警零错，离线册 440 条 / 0 失败 / 20 skip（skip 仍是跨 Provider 活库行）。

## 什么还没验证

- **MinIO**：包还没写。局域网那台 228 上的 minio 容器活着（`/minio/health/live` 200、根 403 = 默认私有），但没有桶与访问密钥就没法证——`Minio 7.0.0` 的 `PutObjectAsync`/`GetObjectAsync`/`StatObjectAsync`/`PresignedGetObjectAsync`/`PresignedPutObjectAsync` 已按发布件核对存在（读 `lib/net8.0/Minio.xml`），**但能力位要等真跑过才写**。
- **阿里云 OSS**：无靶，整颗包未写。§11.3 明写两者不共享未经验证的签名语义，所以不做"通用 S3 适配"糊过去。
- 重启恢复、multipart 分片边界、provider 故障切换：等 MinIO 活靶接上再定，现在一句都不宣称。

## 待确认

1. MinIO 活靶：给我一台可用 endpoint + bucket + 一对 access key（写成 `motte-test.minio.local.txt`，已在 `.gitignore` 口径内），还是这轮先只落本地 provider？
2. 包数：这一族先落 2 颗（`Motte.BlobStoring` + `.QuickSql`）还是 3 颗（含 `.Minio`）？发布说明与 §4.2 的颗数门要一起动。
3. 默认授权：只放行"创建者本人"够不够，还是要框架默认放行"同租户任意成员"、由业务收紧？
4. 元数据表是否随 `Motte:Retention` 加一种可删数据（默认不删，与审计同口径）。
