# 测试册运行口径

> 本仓的测试册是 xUnit v3 + Microsoft.Testing.Platform（与 QuickRedis、QuickSql 同口径），不是旧的 VSTest。

## 怎么跑

```bash
dotnet test Motte.slnx                                   # 还原 + 构建 + 运行
dotnet build Motte.slnx -c Release && ./tests/Motte.Core.Tests/bin/Release/net11.0/Motte.Core.Tests.exe
```

根目录 `global.json` 里的 `test.runner = Microsoft.Testing.Platform` 是 `dotnet test` 能走 MTP 的开关；
去掉它就会退回 `.NET 10+ SDK` 已不再支持的 VSTest 路径并报硬错。

直接跑可执行文件时用**单横线**过滤参数（`--filter-class` 会被拒）：

```bash
./tests/Motte.Core.Tests/bin/Debug/net11.0/Motte.Core.Tests.exe -method "*MotteRedisCachingTests*"
./tests/Motte.Core.Tests/bin/Debug/net11.0/Motte.Core.Tests.exe -class "*MotteTenantResolutionTests"
```

## 真靶与环境变量

册子里有些断言必须打真库，靶不在时应**报 skip**，不能静默通过；skip 数要如实计入结论。

| 靶 | 环境变量 | 默认 | 说明 |
|---|---|---|---|
| SQLite | 无 | 系统临时目录下的一次性库 | 用例自建自删，覆盖租户隔离、幂等、UoW、审计与实体写路径、集成事件事件箱 |
| Redis | `MOTTE_REDIS_CONNECTION` | `127.0.0.1:6379,defaultDatabase=13` | 只用 13 号库自己的前缀命名空间，`ClearAsync` 不执行 FLUSHDB |
| RabbitMQ | `MOTTE_RABBITMQ_CONNECTION` | 本仓根 `motte-test.rabbitmq.connection.local.txt` | 缺配置或连不上时真机用例 skip；只创建带 GUID 的临时 exchange/queue 并在结束时删除 |
| MinIO | `MOTTE_MINIO_ENDPOINT` / `_ACCESS_KEY` / `_SECRET_KEY` / `_BUCKET`（可选 `_WITH_SSL` / `_REGION`） | 本仓根 `motte-test.minio.local.txt` | 缺配置或桶不可达时活靶用例 skip；只写/读/删带 GUID 的临时 key，桶由配置指定 |
| 阿里云 OSS | `MOTTE_ALIYUN_OSS_ENDPOINT` / `_ACCESS_KEY_ID` / `_ACCESS_KEY_SECRET` / `_BUCKET` | 本仓根 `motte-test.aliyun-oss.local.txt` | 同上；STS 临时凭证尚无活靶用例 |

**缓存面也要在服务端版本对上的靶上跑一遍**：本机 Windows 版 Redis 只有 5.0.14，而 `QuickRedisMotteCache` 依赖的是 SCAN 游标翻页、`TTL` 的 `-1/-2` 两种回复、ZSet 命令族这些**跨版本行为**——它们在 5.0 与线上常见的 6.2/7.x 上不完全同源，跑在旧靶上通过不等于跑在生产版本上通过。局域网那台 7.4.9 是现成的：

```bash
MOTTE_REDIS_CONNECTION="192.168.0.228:6379,defaultDatabase=13" \
  ./tests/Motte.Core.Tests/bin/Release/net11.0/Motte.Core.Tests.exe
```

2026-12-16 这样跑过整册：425 条 / 0 失败 / 20 skip（skip 全是 `MOTTE_LIVE_DB` 未开的跨 Provider 行），其中 `MotteRedisCachingTests` 9 条全绿。本机靶仍适合日常快速回归——两条路的差别只是**命令语义**，不是通过与否。

本机 Redis 需要以 `--save ""` 启动：Windows 版在内存吃紧时 BGSAVE 失败会让服务进入 `-MISCONF` 拒写状态，
表现为缓存用例莫名报错而不是靶的问题。

## 过滤器要写全名

`-class` / `-method` 匹配的是**完整类型名**：`-class MotteAuditLoggingTests` 不会命中任何用例，运行器只打印
`Starting:` 后以 `Total: 0` 结束，看起来像挂死。正确写法是 `-class Motte.Core.Tests.MotteAuditLoggingTests`，
`-method` 还要带方法名。真挂死与"没匹配到"用 CPU 区分：卡住的进程若持续吃 CPU 是自旋，`CPU` 增量为 0 且线程
数不变是阻塞（用 `Get-Process` 两次采样即可判断，再决定要不要上 `dotnet-stack`）。

## 跨 Provider 活靶（默认关）

`MotteLiveDbTests` 只在 `MOTTE_LIVE_DB=1` 时参与运行；连接串按"环境变量 `MOTTE_<PROVIDER>_CONNECTION` → 本仓根 `motte-test.<provider>.connection.local.txt` → 兄弟仓 `../sql/quicksql-test.<provider>.connection.local.txt`"顺序取，`*.connection.local.txt` 已在 `.gitignore` 里。测试只用独立的 `motte_it` 库（自己 `CREATE DATABASE`，无权限则跳过），不会写共用库。

```bash
MOTTE_LIVE_DB=1 ./tests/Motte.Core.Tests/bin/Release/net11.0/Motte.Core.Tests.exe -class Motte.Core.Tests.MotteLiveDbTests
```

`MotteEventBusLiveDbTests` 用同一开关在 PG / MySQL 实跑事件箱建表、Outbox 派发删行与 Inbox 去重处理：

```bash
MOTTE_LIVE_DB=1 ./tests/Motte.Core.Tests/bin/Release/net11.0/Motte.Core.Tests.exe -class Motte.Core.Tests.MotteEventBusLiveDbTests
```

独立库租户事件箱与积压 gauge 在 SQLite 上由 `MotteEventBusTenantDbTests`（共享库 + 独立库租户，2 条）覆盖。

## 消息队列真靶

`MotteRabbitMqEventBusTests` 的 4 条真机用例（发布确认、重试死信、TCP 中继断线重连、死信回放）默认读取 `MOTTE_RABBITMQ_CONNECTION`，否则从本仓根 `motte-test.rabbitmq.connection.local.txt`（已忽略，不入库）读第一行非注释；两者都没有或 broker 连不上时这几条用例 skip。测试用唯一 GUID 命名 exchange/queue，结束时删除；断线重连用本地 TCP 中继断开全部连接并短暂拒绝新连接，不重启共享 broker。探针失败与配置校验 2 条不依赖 broker 照常运行。

```bash
./tests/Motte.Core.Tests/bin/Release/net11.0/Motte.Core.Tests.exe -class Motte.Core.Tests.MotteRabbitMqEventBusTests
```

2026-12-19 本机整册：491 条 / 0 失败 / 22 skip（20 条既有 `MOTTE_LIVE_DB` 活库行 + 2 条事件箱活库行；RabbitMQ 真机已配置因而 4 条真机用例实跑）。`MOTTE_LIVE_DB=1` 另跑 `MotteEventBusLiveDbTests` 2 条通过。2026-12-22 新增 `MotteAggregateRootTests`（7 条）后本机整册：450 条 / 428 通过 / 22 skip / 0 失败。2026-12-23 新增 `MotteDddApplicationTests`（6 条）、对象映射更新器用例（2 条）与端点生成器新标记用例（1 条）后本机整册：459 条 / 437 通过 / 22 skip / 0 失败；同日分层修复新增非跟踪读取、实体构造租户捕获、`DomainService` 便利属性与审计名称断言后：462 条 / 440 通过 / 22 skip / 0 失败；补齐实体变更事件管线（`MotteEntityChangePipelineTests` 7 条，含 Outbox 同事务与同步器约定登记）后：469 条 / 447 通过 / 22 skip / 0 失败；同日代码审查修复与回归补充（回滚后同 scope 队列清理、事务 UoW 直接传输 post-commit、缺失 mapper、事件名稳定、命名空间边界、显式租户初始化、处理器自注册解析、Bearer 方案条件文档）后：475 条 / 453 通过 / 22 skip / 0 失败。2026-12-25 分布式锁（1.7.0）后整册：540 条 / 518 通过 / 22 skip / 0 失败；同日对象存储 MinIO / 阿里云 OSS provider（1.8.0）离线用例后整册：574 条 / 550 通过 / 24 skip / 0 失败（两条新增 skip 为 MinIO/OSS 活靶未配置）；同日对象存储审查修复（MinIO Endpoint URL 规范化/TLS、未知长度剩余字节、failed multipart abort、OSS 裸 host 规范化）补 3 条离线用例后整册：577 条 / 553 通过 / 24 skip / 0 失败；同日 OSS CNAME 配置（`UseCname` 去掉 bucket 子域）补 1 条离线用例后整册：578 条 / 554 通过 / 24 skip / 0 失败；同日 MinIO 显式公网/内网地址选择（`MotteBlobEndpointKind` + `PublicEndpoint`/`IntranetEndpoint`）补 2 条离线用例后整册：580 条 / 556 通过 / 24 skip / 0 失败。同日短信契约与阿里云 provider（1.9.0）补 36 条离线用例（`MotteSmsTests` 4 + `MotteSmsAliyunTests` 32）后整册：616 条 / 592 通过 / 24 skip / 0 失败（skip 仍为 22 条既有活库行 + 2 条 MinIO/OSS 活靶行）。

## 对象存储活靶（MinIO / 阿里云 OSS）

`MotteBlobStoringMinioTests.LiveMinio_MultipartRoundTripAndPresignedRead` 与 `MotteBlobStoringAliyunTests.LiveAliyunOss_RoundTripsAndPresigns` 默认 skip；没有活靶时离线用例照常跑（MinIO 用真 SDK + 模拟 S3 HTTP handler，OSS 用假 `IOss` + 假 HTTP）。

配置文件是本仓根下的 `key=value` 文本（每行一项，`#` 注释）；环境变量优先：

```text
# motte-test.minio.local.txt
Endpoint=127.0.0.1:9000
AccessKey=...
SecretKey=...
Bucket=...
WithSSL=false
Region=us-east-1        # 可选
```

```text
# motte-test.aliyun-oss.local.txt
Endpoint=https://oss-cn-hangzhou.aliyuncs.com
AccessKeyId=...
AccessKeySecret=...
Bucket=...
```

对应环境变量：`MOTTE_MINIO_ENDPOINT` / `MOTTE_MINIO_ACCESS_KEY` / `MOTTE_MINIO_SECRET_KEY` / `MOTTE_MINIO_BUCKET`（可选 `MOTTE_MINIO_WITH_SSL` / `MOTTE_MINIO_REGION`）与 `MOTTE_ALIYUN_OSS_ENDPOINT` / `MOTTE_ALIYUN_OSS_ACCESS_KEY_ID` / `MOTTE_ALIYUN_OSS_ACCESS_KEY_SECRET` / `MOTTE_ALIYUN_OSS_BUCKET`。文件已被 `*.local.txt` 忽略，不入库。活靶用例只写/读/删带 GUID 的临时 key；桶需预先存在且为私有读取策略，测试不创建/删除桶。STS 临时凭证的活靶尚未编写。

## 短信 provider（离线，无真实账号活靶）

`MotteSmsAliyunTests` 共 32 条用例（其中 11 条错误映射与 4 条回执状态为参数化理论用例），用真 `AlibabaCloud.SDK.Dysmsapi20170525` 对**本地环回 TCP 假端点**跑：验证 `SendSms`/`QuerySendDetails` 的请求字段与模板 JSON、`OutId` 透传、HTTP/业务错误映射与脱敏、5xx/传输失败的有界重试与指数退避、回执状态映射、无回执、探针跳过/成功/失败、选项校验与模块装配；`MotteSmsTests` 4 条钉住契约校验、错误码、无默认 sender 与“引用 provider 包未加载模块不被约定扫描”。**没有真实短信发送活靶用例**：真实发送有费用与外部副作用，不随测试自动执行；目标账号的模板/签名审批、配额与送达需按 [sms.md](./sms.md) 手工验证。`*.local.txt` 不会开启短信发送测试。

## 分析器口径

`tests/Directory.Build.props` 关掉 `xUnit1051`（要求每个可接受 CancellationToken 的调用都显式传
`TestContext.Current.CancellationToken`）与 AOT/裁剪分析器，并沿用仓库根的 `TreatWarningsAsErrors`。
理由：测试册不发布、不是 AOT 目标；而 1051 会波及 `HttpClient.GetAsync`、`JsonDocument.ParseAsync`
这类 BCL 调用，逐处传 token 只会淹没断言。兄弟仓的测试册用同一条 NoWarn。
