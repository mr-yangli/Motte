using AlibabaCloud.OpenApiClient.Models;
using AlibabaCloud.SDK.Dysmsapi20170525;
using Microsoft.Extensions.Options;

namespace Motte.Sms.Aliyun;

/// <summary>Creates and caches the SDK client from validated options; no network call happens here.</summary>
sealed class MotteAliyunSmsClientFactory(IOptions<MotteAliyunSmsOptions> options) : IMotteAliyunSmsClientFactory
{
    readonly Lock _gate = new();
    Client? _client;

    public Client Create()
    {
        var existing = _client;
        if (existing is not null)
        {
            return existing;
        }

        lock (_gate)
        {
            return _client ??= CreateClient(options.Value);
        }
    }

    static Client CreateClient(MotteAliyunSmsOptions options)
    {
        var config = new Config
        {
            AccessKeyId = options.AccessKeyId,
            AccessKeySecret = options.AccessKeySecret,
            Endpoint = MotteAliyunSmsEndpoint.Parse(options.Endpoint),
            Protocol = "https",
            ReadTimeout = options.ReadTimeoutMilliseconds,
            ConnectTimeout = options.ConnectTimeoutMilliseconds,
            EnableUsageDataCollection = false,
        };
        return new Client(config);
    }
}
