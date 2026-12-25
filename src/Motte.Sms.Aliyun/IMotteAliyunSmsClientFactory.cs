using AlibabaCloud.SDK.Dysmsapi20170525;

namespace Motte.Sms.Aliyun;

/// <summary>Builds the Aliyun SMS client used by <see cref="MotteAliyunSmsSender"/> and its readiness probe.</summary>
/// <remarks>
/// A host may replace this registration to inject a preconfigured client or a different credential source such
/// as cloud role credentials, without changing the sender.
/// </remarks>
public interface IMotteAliyunSmsClientFactory
{
    /// <summary>Returns the client holding the configured credentials and endpoint.</summary>
    Client Create();
}
