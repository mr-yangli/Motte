# 对象存储（Phase 5）

设计口径见 [architecture.md](./architecture.md) §11.3，本文件只写**落地的形状、可证伪的门槛、以及什么还没实测**。改了代码没改这册，就算没改完。**状态：契约、本地 provider、QuickSql 元数据、MinIO 与阿里云 OSS provider 已落地（1.8.0，2026-12-25）；两颗远端 provider 有离线模拟 SDK/线协议用例，真实桶活靶默认 skip。**

## 本轮的问题

给业务一个"存字节 + 存元数据"的能力，并且**授权由服务端裁决**：知道 object key 不等于能读，跨租户拿不到别人的对象。这一族回答一个问题——契约、本地文件 provider 与远端 provider 的行为是否被钉住，哪些远端行为还没有真实桶作证。

## 形状

四个项目，跟 `Motte.Idempotency` / `Motte.Idempotency.QuickSql` 同一种拆法：

| 项目 | 内容 | 依赖 |
|---|---|---|
| `Motte.BlobStoring` | `IMotteBlobStorage` 契约、能力声明、`MotteBlobMetadata`、路径/键规则、**local provider**（本地文件方式，开发/测试/单机）、选项与启动校验 | Core |
| `Motte.BlobStoring.QuickSql` | 元数据落库（`MotteBlobRecord`：`OwnerKey` 复合唯一、SHA-256、长度、content type、creator、bucket/provider、时间）+ 按 `DbSet` 自动发布的仓储 | QuickSql |
| `Motte.BlobStoring.Minio` | MinIO 7.0.0 SDK 适配（写/读/删/桶存在/预签名 GET）+ 选项 + 就绪探针 `blob-minio` | BlobStoring、Minio、`Microsoft.Extensions.Http` |
| `Motte.BlobStoring.Aliyun` | 原生阿里云 OSS SDK 2.14.1 适配（写/读/删/桶存在/预签名 GET，可选 STS AssumeRole 临时凭证）+ 选项 + 就绪探针 `blob-aliyun` | BlobStoring、Aliyun.OSS.SDK.NetCore、aliyun-net-sdk-core、`Microsoft.Extensions.Http` |

原计划的 `Motte.BlobStoring.FileSystem` 不单独成包：Wingsoft 参考实现里 `FileSystemBlobProvider` 的**本地文件方式**（受限 `BasePath`、按 host/租户/容器分目录）已由 `Motte.BlobStoring` 内置的 `local` provider 覆盖（受 `Motte:BlobStoring:LocalRoot` 限制、路径穿越防护、流式写、半成品清理）；参考实现用 `Application:Origin` 拼字符串冒充预签名、没有真正签名能力，本框架不照搬（本地 provider 的 `Capabilities = None`，下载走框架授权代理）。参考实现里的 Polly IO 重试也不引入：写路径的失败已经按 `ProviderUnavailable` 上报且工作单元回滚补偿，重试留给调用方/幂等层。

### 契约要点

- **key 由服务端生成**：`{container}/{yyyy}/{MM}/{guid}/{safeName}`。调用方给的是 `container`（逻辑桶名，白名单字符）与一个显示用的文件名，两者都要过清洗；任何含 `..`、路径分隔符、盘符、绝对路径的输入当场拒，不落盘也不发请求。
- **元数据是事实来源**：读、删、签发访问都先查元数据行并按行里的 `OwnerKey` 判租户，再碰 provider。找不到行 = 当作不存在（不给"存在但你不能读"这种泄露）。
- **授权是贡献者**：`IMotteBlobGrantEvaluator` 带 `[MotteCollectionContract(Scoped)]`，框架默认实现只放行创建者本人同租户内访问；业务模块加自己的 evaluator 放宽（例如客服工单场景）。宿主显式注册始终优先（§3.4）。
- **能力声明而不是假设**：`MotteBlobCapabilities` 上有 `SignedReadUrls` 等位。不支持签发时 `CreateReadAccessAsync` 返回 `Blob.Unsupported`，调用方走框架代理下载——不把桶改成公开桶。**`local` 报 `None`；`minio`/`aliyun` 按实现报 `SignedReadUrls`（离线用例钉住预签名路径；真实服务验收仍需活靶）。**
- **写序**：先写字节 → 再插元数据行（同一工作单元）；插行失败时尽力删掉刚写的对象，并且**错误照原样冒出来**，不谎报成功。
- **删除序**：事务边界内元数据行删随事务，字节删除挂到提交后回调——回滚时行与字节都还在；无事务时先删字节再删行，provider 拒绝删字节则行仍在、调用可重试。
- **provider 写长度的口径**：`IMotteBlobProvider.WriteAsync(container, key, source, length, ct)` 的 `length` 是调用方知道的精确剩余长度，未知时为 `-1`。`MotteBlobStorage` 用 `MotteBlobDigestingStream.TryGetRemainingLength()` 传（首轮误传了尚为 0 的 `BytesRead`，1.8.0 修正）；未知长度的远端上传由 SDK 走分段/chunked 流式，不在 Motte 里整份缓冲。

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

## 1.8.0（2026-12-25）· MinIO 与阿里云 OSS provider

### 落了什么

- **`Motte.BlobStoring.Minio`**：`Minio 7.0.0`；选项节 `Motte:BlobStoring:Minio`（`Endpoint`/`PublicEndpoint`/`IntranetEndpoint`/`AccessKey`/`SecretKey`/`WithSSL`/`Region`/`BucketName`/`CreateBucketIfNotExists`）；provider 名 `minio`。写走真 SDK `PutObjectAsync`：已知长度交给 `WithObjectSize`（小对象单段），未知长度传 `-1` 让 SDK 多段流式；失败路径仅在未知长度或 ≥5 MiB 可能走分段时，带 5 秒超时 best-effort `RemoveIncompleteUploadAsync` 清理未完成分片（SDK 在源流中途抛异常时不会自行 abort）；读先 `StatObjectAsync`（缺失/缺桶转 `Blob.NotFound`），再 `PresignedGetObjectAsync(60s)` + 流式 HTTP GET；`CreateReadAccessAsync` 用调用方给的 `lifetime` 算 `WithExpiry`（>7 天回 `Blob.Unsupported`）；删走 `RemoveObjectAsync`，缺桶/缺对象视为成功。`Endpoint` 用于服务端写/读/删和默认签名，`PublicEndpoint`/`IntranetEndpoint` 可选，分别用于调用方显式调用 `CreateReadAccessUrlAsync(..., MotteBlobEndpointKind.Public/Intranet, ct)` 时的签名；三个地址都由 `IMotteMinioClientFactory` 各自缓存一个 `MinioClient`（共享凭证/桶，签名 host 各自正确；宿主自定义客户端通过该工厂覆盖）。地址支持 `host:port` 或绝对 `http`/`https` URL：模块把 URL 规范化为 SDK 需要的 `host[:port]` 并由 scheme 决定 TLS（`https` 自动启用；`http` 与 `WithSSL=true` 组合启动即拒）。调用方未配置所请求的可选地址时返回 `Blob.Unsupported`；核心新增 `MotteBlobEndpointKind` 与 `IMotteBlobStorage`/`IMotteBlobProvider` 的显式地址方法，其他 provider 默认回 `Unsupported`。选项校验要求 `Endpoint`/凭证齐全、`PublicEndpoint`/`IntranetEndpoint` 若配须同规则合法、`BucketName`（若配）符合 MinIO 桶规则；容器名不满足桶规则（如少于 3 位、以 `.`/`-` 结尾、IP 形式）在发请求前回 `Blob.InvalidContainer`（不静默改名）。探针 `blob-minio` 只检查默认 `Endpoint`，可选 `PublicEndpoint`/`IntranetEndpoint` 是客户端侧地址，不参与服务端就绪检查。
- **`Motte.BlobStoring.Aliyun`**：`Aliyun.OSS.SDK.NetCore 2.14.1` + `aliyun-net-sdk-core 1.6.2`；选项节 `Motte:BlobStoring:Aliyun`（`Endpoint`/`UseCname`/`AccessKeyId`/`AccessKeySecret`/`BucketName`/`CreateBucketIfNotExists`，可选 STS `UseSecurityTokenService`/`RegionId`/`RoleArn`/`RoleSessionName`/`DurationSeconds`/`Policy`）；provider 名 `aliyun`。`Endpoint` 不带 scheme 时按 `https://` 规范化再交给 SDK（避免裸 host 被 SDK 默认成 HTTP）。开启 `UseCname` 后映射到 `ClientConfiguration.IsCname`：`Endpoint` 作为绑定到桶的自定义域名，请求与预签名 URL 不再拼 bucket 子域，必须配合 `BucketName` 指向该已存在桶（不能与 `CreateBucketIfNotExists` 同开）。写/读/删走原生 `IOss`（`PutObject`/`DoesBucketExist`+`CreateBucket`/`DoesObjectExist`/`DeleteObject`），读与签发共用 `GeneratePresignedUri` + 流式 HTTP GET；`PutObjectRequest` 对不可寻址流由 SDK 置 `SendChunked`（`MotteBlobDigestingStream.CanSeek=false`），不在 Motte 里整份缓冲；删除缺桶/缺对象按幂等成功处理。容器名不满足 OSS 桶规则（3..63 位小写字母/数字/`-`，不含 `.` 与连续 `-`）同样在发请求前回 `Blob.InvalidContainer`。
- **STS**：开启 `UseSecurityTokenService` 后 `MotteAliyunOssClientFactory` 用 `DefaultAcsClient` 调 `AssumeRole`，进程内缓存临时凭证并在到期前 60 秒刷新（刷新时间按 STS 响应返回后计算）；`DurationSeconds` 校验 900..3600，`RegionId`/`RoleArn`/`RoleSessionName` 必填。不依赖 `IMotteCache`（宿主未装缓存 provider 也能用）；多节点各自缓存，不跨进程共享。
- **模块装配**：两个 provider 与探针都显式登记（类上 `[MotteRegisterServices(Ignore = true)]`，模块里 `TryAddEnumerable` 注册 `IMotteBlobProvider` 与 `IMotteDependencyProbe`）。原因：`IMotteBlobProvider` 是集合契约，若只用 `TryAddSingleton` 会被 `Motte.BlobStoringModule` 已登记的 `local` 挡住第二个实现（本轮实际踩中并修正）；若不 Ignore，引用包但未加载对应模块的宿主会被约定扫描误注册 provider 并在解析时缺依赖。探针 `blob-minio` / `blob-aliyun` 从配置的 `BucketName` 或声明里使用该 provider 的容器名取一个桶检查，取不到桶时不发请求直接就绪；失败码 `Health.MinioUnavailable` / `Health.AliyunOssUnavailable`，消息不回显 endpoint/凭证。
- **写长度修正**：`IMotteBlobProvider.WriteAsync` 的 `length` 改为“精确剩余长度或 `-1`”，`MotteBlobStorage` 改用 `MotteBlobDigestingStream.TryGetRemainingLength()`；未知长度时远端 provider 交由 SDK 流式分段/chunked。
- **离线门槛与读数**（2026-12-25 实跑；MinIO 用真 `MinioClient` 对模拟 S3 `HttpMessageHandler`，OSS 用 `DispatchProxy` 假 `IOss` + 假 HTTP）：

| 断言 | 用例 | 读数 |
|---|---|---|
| MinIO 读写删往返、字节数与 ETag | `MotteBlobStoringMinioTests.WriteOpenDelete_RoundTripsThroughTheMinioSdk` | 写入后对象字节一致，`Stat`+预签名 GET 读回一致，删除后再读 `Blob.NotFound`，二次删除仍成功 |
| MinIO 配置桶与按容器分桶 | `ConfiguredBucket_...` 等 | `BucketName=shared-bucket` 时请求打到 `/shared-bucket/...`，key 仍以 `docs/` 开头；非法容器名四种在零请求前回 `InvalidContainer` |
| MinIO 建桶、预签名与错误映射 | `CreateBucketIfNotExists_...` / `SignedRead_...` / `ProviderFailure_...` / `MissingObject_...` | 缺桶时 HEAD→PUT 建桶；5 分钟签名含 `X-Amz-Expires=300`，8 天回 `Unsupported`；5xx 映射 `ProviderUnavailable` 且不含 secret；缺对象 `NotFound`、读 GET 失败 `ProviderUnavailable` |
| MinIO 选项/探针/模块 | `Options_...` / `Probe_...` / `Module_...` | 必填项与非法桶名启动期校验；探针名称 `blob-minio`，缺桶失败不回显 endpoint；配置绑定出 provider 与探针 |
| OSS 读写删往返与共享桶 | `MotteBlobStoringAliyunTests.WriteOpenDelete_...` / `ConfiguredBucket_...` | 经 `IOss` 写读删一致；`BucketName` 共用桶与 key 前缀正确；缺对象 `NotFound`、预签名 GET 5xx 映射 `ProviderUnavailable` |
| OSS 非法容器/键、建桶、签名时长 | `ContainerThatCannotBeAnOssBucketName_...` / `CreateBucketIfNotExists_...` / `SignedRead_...` | 非法容器四种零调用前拒；缺桶按开关 `CREATE`；5 分钟签名到期时间落在 `UtcNow+5m` 邻域，0/8 天回 `Unsupported` |
| OSS 错误/大小上限/取消保留 | `ProviderFailure_IsReportedUnavailable_AndPreservesSizeLimitAndCancellation` | `PutObject` 失败回 `ProviderUnavailable` 且不含 secret；`MotteBlobDigestingStream` 超限仍抛 `MotteBlobSizeExceededException`（不被折叠成不可达）；已取消 token 抛取消 |
| OSS 选项/STS 选项/探针/模块 | `Options_...` / `StsOptions_...` / `StaticFactory_...` / `Probe_...` / `Module_...` | 静态与 STS 必填字段/`DurationSeconds` 校验；静态工厂无网络且缓存同一 `IOss`；探针 `blob-aliyun` 失败不回显 endpoint；模块绑定出 provider 与探针 |
| 写长度契约 | `MotteBlobStoringTests.KnownLength_IsReportedForSeekableSources_AndUnknownForOpaqueOnes` | 可寻址源从非零位置报剩余字节数，不可寻址源报 `null`（传给 provider 即 `-1`） |
| MinIO Endpoint URL 规范化与失败清理 | `MotteBlobStoringMinioTests.EndpointUrl_IsNormalized_AndHttpsUrlEnablesTls` / `MidStreamFailure_RemovesIncompleteMultipartUpload` / `UnknownLength_StartsFromCurrentPositionAndUploadsOnlyTheRemainder` | `https://host:port` 经模块规范化后预签名走 HTTPS；源流中途抛错后发出 `uploadId` abort 请求；`length=-1` 从当前 Position 起的剩余字节上传 |
| OSS 裸 host 规范化 | `MotteBlobStoringAliyunTests.StaticFactory_CachesTheClient_WithoutNetworkAccess` | `Endpoint=oss.example` 时真实 `OssClient` 生成的预签名 URI 以 `https://docs.oss.example/` 开头 |
| OSS CNAME 配置 | `MotteBlobStoringAliyunTests.StaticFactory_WithCname_UsesCustomHostWithoutBucketPrefix` | `UseCname=true` 且配置 `BucketName` 时真实 `OssClient` 生成的预签名 URI 主机为自定义域名且不带 bucket 子域；缺 `BucketName` 或与 `CreateBucketIfNotExists` 同开启动即拒 |
| MinIO 显式公网/内网地址 | `MotteBlobStoringMinioTests.EndpointUrl_IsNormalized_AndHttpsUrlEnablesTls` / `ExplicitEndpointKind_UsesTheRequestedEndpoint_AndMissingOneIsUnsupported` / `MotteBlobStoringTests.SignedAccess_WithExplicitAddress_IsPassedToTheProvider` | `Public`/`Intranet` 分别签出配置的 host，缺该地址回 `Unsupported`；核心存储层把显式地址传给 provider，未实现的可选地址回 `Unsupported` |
| 跨包未加载模块不误注册 | `MotteBlobStoringTests.ProviderAssemblies_ReferencedWithoutTheirModules_AreNotScannedIntoTheApplication` | 只加载 `MotteBlobStoring` 时枚举出的 `IMotteBlobProvider` 只有 `local`，`blob-minio`/`blob-aliyun` 探针不在集合里 |

新增离线用例 38 条（MinIO 18 + OSS 17 + 核心写长度/地址与跨包扫描守卫 3），两条活靶用例各 1 条（`LiveMinio_MultipartRoundTripAndPresignedRead` / `LiveAliyunOss_RoundTripsAndPresigns`，默认 skip）。整册 580 条 / 556 通过 / 24 skip / 0 失败（skip = 既有 22 条活库行 + 2 条活靶行），Release 构建零警零错。

### 改坏看红（2026-12-25）

| 突变 | 变红用例 |
|---|---|
| 实现期：模块里用 `TryAddSingleton<IMotteBlobProvider, ...>` 而非 `TryAddEnumerable` | `Module_BindsOptions_AndRegistersProviderAndProbe` 只拿到 `local`，断言 `minio` 失败（已改回 `TryAddEnumerable`） |
| 摘掉 `MotteMinioBlobProvider` 的 `[MotteRegisterServices(Ignore = true)]` | `MotteBlobStoringTests` 24 条失败（扫描误注册 MinIO provider，解析缺 `IMinioClient`） |
| MinIO `CreateReadAccessAsync` 固定 60s，不用请求的 `lifetime` | `SignedRead_UsesRequestedLifetime_AndRefusesBeyondTheCeiling`（断言 `X-Amz-Expires=300` 失败） |
| MinIO `ResolveBucket` 忽略配置的 `BucketName`，总用容器名 | `ConfiguredBucket_IsSharedByEveryContainer_AndTheKeyKeepsItsContainerSegment`（共享桶对象不存在） |
| 阿里云 `WriteAsync` 去掉 `MotteBlobSizeExceededException` 保留 | `ProviderFailure_IsReportedUnavailable_AndPreservesSizeLimitAndCancellation`（不再抛超限异常） |

## 什么还没验证

- **真实 MinIO / OSS 活靶**：上述离线用例只到 SDK 契约与模拟线协议（MinIO 用真 SDK + 假 S3 handler；OSS 用假 `IOss` + 假 HTTP），以下均无真实桶作证：私有桶默认（匿名/无签名访问拒绝）、真实预签名 URL 可下载、MinIO 多段上传与 6 MiB 边界、`BucketName` 留空时按容器名建/用桶、OSS 对不可寻址流走 chunked 上传、OSS CNAME 自定义域名绑定与真实签名访问、STS `AssumeRole` 临时凭证调用与到期前刷新、endpoint 不可达/时钟偏差/权限不足等故障行为。两条活靶用例在配置 `motte-test.minio.local.txt` / `motte-test.aliyun-oss.local.txt`（或环境变量）后会真跑；本仓不读取兄弟仓的凭据文件。
- **OSS 同步阻塞与取消**：OSS SDK 的 `PutObject`/`DoesObjectExist`/`DeleteObject`/`GeneratePresignedUri` 是同步 API，写入/删除期间只能检查取消令牌，不能中途打断进行中的同步网络调用；读与下载走异步 HTTP，可取消。
- **重启恢复、multipart 分片边界、provider 故障切换**：等活靶接上再定，现在一句都不宣称。

## 待确认

1. **MinIO / OSS 活靶**：当前两条活靶用例默认 skip。要接活靶时，给 MinIO 一份 `Endpoint/AccessKey/SecretKey/Bucket`（可选 `WithSSL`/`Region`），给 OSS 一份 `Endpoint/AccessKeyId/AccessKeySecret/Bucket`，写成根目录 `motte-test.minio.local.txt` / `motte-test.aliyun-oss.local.txt`（`key=value` 每行一项，已在 `.gitignore` 口径内）或对应环境变量（见 `docs/testing.md`）；不要把凭据贴进聊天或入库。STS 的活靶还需 `UseSecurityTokenService` 所需的角色与区域配置，本轮不伪造靶。
2. 默认授权：只放行"创建者本人"够不够，还是要框架默认放行"同租户任意成员"、由业务收紧？
3. 元数据表是否随 `Motte:Retention` 加一种可删数据 —— **已接**：`MotteBlobRetentionParticipant`（`stored-objects`）挂 `Motte:Retention:BlobRetention`，默认 `null` 一个不删（与审计同口径），设了必须 ≥1 天；删的顺序是"先问 provider 要字节、再删行"，provider 已从配置里消失的行照删并记一条 warning（留着只会让每轮重试同一个够不着的对象）。两条用例分别证：默认关时 400 天前的对象仍在，开了以后行与文件一起消失；把 participant 用环境变量摘掉、或把默认值改成 30 天，各自精准变红。

## 补偿也补不掉的那个窗口

进程在"字节已写进 provider、事务尚未提交"之间被杀：数据库里没有行，内存里没有工作单元，没有任何东西会来删那个对象。**跨桶与数据库不存在一个事务**，所以这不是能靠挂回调解掉的——诚实的做法是承认它是孤儿，并留一个部署侧的清扫：按 provider 列 key、比对元数据表、删掉没有主的名（清扫规则仍未实现，等活靶与部署侧一起定，不在没有靶的时候编规则）。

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
