# 短信与阿里云 provider

> 设计口径见 [architecture.md](./architecture.md) §11.4；本文件只写**落地的形状、可证伪的边界，以及什么还没实测**。改了代码没改这册，就算没改完。**状态：`Motte.Sms` 契约与 `Motte.Sms.Aliyun` provider 已落地（1.9.0，2026-12-25）；全部用例离线可跑，没有真实阿里云短信账号活靶。**

## 包形状

- `Motte.Sms`：provider-neutral 契约与共享校验，`MotteSmsModule` **不注册任何 sender**。宿主必须显式组合一个 provider 模块；没配 provider 时解析 `IMotteSmsSender` 直接失败，不会回落到 no-op 把验证码静默吞掉。
- `Motte.Sms.Aliyun`：阿里云 Dysmsapi provider，依赖 `AlibabaCloud.SDK.Dysmsapi20170525 5.1.0`，模块 `MotteSmsAliyunModule`（`[DependsOn(typeof(MotteSmsModule))]`）。发送器、客户端工厂与探针由模块显式登记（`[MotteRegisterServices(Ignore = true)]`），引用包但没加载模块不会被约定扫描误注册。

## 契约

```csharp
public interface IMotteSmsSender
{
    string Name { get; }
    ValueTask<MotteResult<MotteSmsSendResult>> SendAsync(MotteSmsMessage message, CancellationToken cancellationToken = default);
    ValueTask<MotteResult<MotteSmsReceipt>> QueryAsync(MotteSmsReceiptQuery query, CancellationToken cancellationToken = default);
}
```

`MotteSmsMessage` 携带：

| 属性 | 约束 |
| --- | --- |
| `PhoneNumber` | **单目标号码**：可选前导 `+` 加 6..20 位 ASCII 数字；不接受逗号分隔多号码、空格或全角数字；首尾空白在校验与发送前裁剪 |
| `TemplateCode` | 必填，≤64 字符 |
| `TemplateParameters` | 字符串字典；≤32 项，键非空且 ≤64 字符，值非 null 且 ≤512 字符；默认空字典 |
| `Purpose` | `Verification` / `Transactional` / `Marketing`，必须显式指定 |
| `IdempotencyKey` | 可选；非空白且 ≤256 字符 |
| `CorrelationId` | 可选；非空白且 ≤256 字符 |

- `SendAsync` 成功只表示**供应商已受理**，返回 `Provider`、`ProviderMessageId` 与可选 `RequestId`；送达状态通过 `QueryAsync` 查询。
- `QueryAsync` 需要 `ProviderMessageId`、`PhoneNumber` 与 `SendDate`（供应商本地日期）；返回 `MotteSmsDeliveryStatus`：`Pending`（排队/未出回执）、`Delivered`、`Failed`、`Unknown`（供应商状态未分类）。
- 共享校验 `MotteSmsValidation.Validate(message/query)` 让所有 provider 给出同一套 `Sms.InvalidMessage` / `Sms.InvalidQuery` 失败，**错误文本不回显号码或模板参数**。
- 业务用途的同意/退订、验证码有效期、按用途的频控、验证码不明文落库由应用层策略负责；契约只把用途显式带出来。发送调度建议接现有事件箱（业务事务提交后的 Outbox 集成事件处理器调用 `IMotteSmsSender`），短信包本身不持有事件箱或后台任务依赖。

### 稳定错误码

| 错误码 | 含义 |
| --- | --- |
| `Sms.InvalidMessage` / `Sms.InvalidQuery` | 调用前校验失败，未触达 provider |
| `Sms.ReceiptNotFound` | 回执查询没有匹配记录 |
| `Sms.ProviderUnavailable` | 不可达、5xx、超时或响应无法确认；**发送可能已经成功**，重试须复用稳定幂等键 |
| `Sms.Provider.RateLimited` | 频率/配额/限流拒绝 |
| `Sms.Provider.InsufficientBalance` | 余额不足 |
| `Sms.Provider.AccountUnavailable` | 账号停用、不存在或欠费停服 |
| `Sms.Provider.TemplateRejected` | 模板或模板参数被拒 |
| `Sms.Provider.SignatureRejected` | 签名被拒 |
| `Sms.Provider.TargetRejected` | 目标号码被拒 |
| `Sms.Provider.AuthorizationFailed` | 凭证或 RAM 权限被拒 |
| `Sms.Provider.Rejected` | 其他业务拒绝（不暴露供应商原文） |

## Motte:Sms:Aliyun

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `Endpoint` | `dysmsapi.aliyuncs.com` | 裸 host 或绝对 **HTTPS** URL；不允许 `http`、用户信息、路径、查询或 fragment；交给 SDK 时规范化为 host[:port] 并强制 `Protocol = https` |
| `AccessKeyId` / `AccessKeySecret` | — | 必填；只从受保护配置或密钥服务注入，不进源码/样例/日志 |
| `SignName` | — | 必填；阿里云已审批签名，≤128 字符 |
| `ReadTimeoutMilliseconds` | `10000` | 单次尝试读超时，**100..120000** |
| `ConnectTimeoutMilliseconds` | `5000` | 单次尝试连接超时，**100..120000** |
| `MaxAttempts` | `3` | 单次发送/查询最多尝试次数，**1..5**；`1` 关闭重试 |
| `RetryBackoffMilliseconds` | `200` | 第二次尝试前的基础退避，之后指数翻倍，封顶 10 秒；**0..10000**；`0` 立即重试 |
| `ProbePhoneNumber` | `null` | 可选；设置后探针用它做只读回执查询；未设置时探针跳过请求直接报就绪 |

配置样例（占位值，不是真实凭证）：

```json
{
  "Motte": {
    "Sms": {
      "Aliyun": {
        "Endpoint": "dysmsapi.aliyuncs.com",
        "AccessKeyId": "<from-secret-store>",
        "AccessKeySecret": "<from-secret-store>",
        "SignName": "<approved-sign>",
        "MaxAttempts": 3,
        "RetryBackoffMilliseconds": 200
      }
    }
  }
}
```

模块登记：

- `IMotteSmsSender` → `MotteAliyunSmsSender`（`TryAddSingleton`，provider 名 `aliyun`，宿主预先注册的 sender 优先）；
- `IMotteAliyunSmsClientFactory` → `MotteAliyunSmsClientFactory`（`TryAddSingleton`；可替换为预配置 `Client` 或云角色凭证来源，替换点不动 sender）；
- `IMotteDependencyProbe` → `MotteAliyunSmsProbe`（探针名 `sms-aliyun`）；
- `TimeProvider.System`（`TryAddSingleton`）。

默认工厂创建 `AlibabaCloud.SDK.Dysmsapi20170525.Client` 并缓存单例，显式设置 `EnableUsageDataCollection = false`，不发起网络调用。

## 发送、幂等与重试

- `SendSms` 字段：`PhoneNumbers`（裁剪后的单号码）、`SignName`、`TemplateCode`、`TemplateParam`（模板参数字典序列化为 JSON；无参数时省略该字段）、`OutId`。
- `OutId` 取 `IdempotencyKey`，未设时取 `CorrelationId`，两者都无则省略。**阿里云不会按 `OutId` 去重**：本 provider 只负责把稳定引用带给供应商并随回执保留，调用方/Outbox 处理器必须保证同一逻辑发送不重复派发；失败重试复用同一 `IdempotencyKey`。
- 成功判定：HTTP 响应体 `Code == "OK"` 且存在 `BizId`；`OK` 但缺 `BizId` 映射为 `Sms.ProviderUnavailable`（“已受理但没有消息 ID”，无法查询回执）。
- 自动重试仅覆盖：传输异常、超时、HTTP 5xx、HTTP 429/`Throttling`。业务拒绝（模板、签名、号码、余额、账号、配额、凭证）不重试。重试复用同一请求与同一 `OutId`，退避为 `base * 2^(attempt-1)`，封顶 10 秒，总次数受 `MaxAttempts` 限制。
- 重试耗尽或传输中断返回 `Sms.ProviderUnavailable`，消息明确写出**“可能已经发送，只有带稳定幂等键时才应重试”**；验证码类短信不要按普通通知无限重发。
- 调用方取消令牌在每次尝试前检查，取消以 `OperationCanceledException` 传播（不是供应商失败）；已被 SDK 发出的请求可能仍在途。

## 回执

- `QueryAsync` 调 `QuerySendDetails`，按 `BizId`、`PhoneNumber`、`SendDate(yyyyMMdd)` 查第一页（`PageSize = 10`）。
- 响应体 `Code != "OK"` 按错误码映射；`OK` 但详情为空 → `Sms.ReceiptNotFound`。
- `SendStatus` 映射：`1` → `Pending`，`2` → `Failed`，`3` → `Delivered`，其他/缺失 → `Unknown`。
- 回执查询同样使用有界重试；只读查询可以安全重试。未实现回调 endpoint，也不保存发送状态；持久化状态、Outbox 调度与后续轮询由应用层/后台任务承接。
- 阿里云 `QuerySendDetails` 通常只允许查最近 30 天，过期记录会返回无匹配或参数错误；应用侧归档应在此之前完成。

## 错误映射与脱敏

映射只看供应商错误码/HTTP 状态并输出固定文案，**不拼接供应商 `Message`**，因此号码、模板参数、AccessKey 与原始错误不会进入 `MotteError`：

| 供应商信号 | 映射 | 可重试 |
| --- | --- | --- |
| HTTP 429 / `Throttling*` | `RateLimited` | 是（退避后） |
| HTTP 5xx / `ServiceUnavailable` / `InternalError` / `ServerError` | `ProviderUnavailable` | 是（退避后） |
| `InvalidAccessKeyId*` / `SignatureDoesNotMatch` / `Forbidden*` / `Unauthorized*` / `*SecurityToken*` | `AuthorizationFailed` | 否 |
| `*AMOUNT_NOT_ENOUGH*` / `*BALANCE*` | `InsufficientBalance` | 否 |
| `*OUT_OF_SERVICE*` / `*ACCOUNT_NOT_EXISTS*` / `*ACCOUNT_DISABLED*` | `AccountUnavailable` | 否 |
| `*LIMIT_CONTROL*` / `*LIMIT_EXCEEDED*` / `*OVER_LIMIT*` | `RateLimited` | 否 |
| `*TEMPLATE*` | `TemplateRejected` | 否 |
| `*SIGN*` | `SignatureRejected` | 否 |
| `*MOBILE*` / `*PHONE*` | `TargetRejected` | 否 |
| 其他业务码 | `Rejected` | 否 |

provider 自身不写日志；宿主若记录发送失败，只应记录 `MotteError.Code` 与本地业务关联 ID，不得记录手机号、验证码、模板参数、请求 URL（含 `OutId`）或供应商原始响应。

## 就绪探针

- 名称 `sms-aliyun`，失败码 `Health.AliyunSmsUnavailable`，响应只带固定文案。
- 阿里云短信没有无参数的只读 ping；未配置 `ProbePhoneNumber` 时探针**不发请求直接报就绪**（避免用假号码制造无效调用）。
- 配置 `ProbePhoneNumber` 后，探针用 UTC 昨日（在任何主机时区下都落在阿里云 30 天查询窗口内）发起一次 `QuerySendDetails`（只读、不发送短信）；`Code == "OK"` 视为就绪，其他响应或异常视为不可用。配置号码与凭证不会出现在探针错误里。

## 与 Wingsoft 参考实现的差异

- Wingsoft `Volo.Abp.Sms.Aliyun` 直接把 `SignName`/`TemplateCode` 放在消息 `Properties`、发送文本放 `Text`，没有回执查询、错误码映射、重试、就绪探针与脱敏约束；本实现把签名收进 provider 配置，模板参数结构化为字典，模板码与用途显式建模。
- `Motte.Sms` 不提供 `NullSmsSender`；验证码链路不允许“没配 provider 时静默成功”。
- 幂等仅做 `OutId` 透传，不做 provider 侧本地去重；这是阿里云能力边界，不包装成“绝不重复发送”。

## 尚未实测 / 明确边界

- **没有真实阿里云账号活靶用例**：不自动发送真实短信（有费用与外部副作用），模板审批、签名审批、配额、国际/地区策略与真实送达率需在目标账号按上面配置手工验证。离线用例用真 SDK 访问本地环回 HTTP 端点，验证线协议字段、错误分类、重试、回执与探针。
- 不实现 provider 侧幂等存储/去重、不实现回执回调 endpoint、不内置 Outbox 调度、不内置按用途的同意/退订/频控/验证码过期与存储策略；这些由应用层或后续模块承接（现有事件箱可作为 Outbox 底座）。
- 不自动走 STS/云角色凭证；需要时替换 `IMotteAliyunSmsClientFactory`。
- 每个 provider 模块只绑定一个 `SignName`；多签名场景由应用自定义 sender 或按用途部署独立实例承接。
- 不支持一次发送多个号码（`PhoneNumbers` 逗号列表按契约拒绝）；需要批量时由应用逐条命令发送并自行控制配额。
