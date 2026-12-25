using Aliyun.Acs.Core;
using Aliyun.Acs.Core.Auth.Sts;
using Aliyun.Acs.Core.Http;
using Aliyun.Acs.Core.Profile;
using Aliyun.OSS;
using Aliyun.OSS.Common;
using Microsoft.Extensions.Options;

namespace Motte.BlobStoring.Aliyun;

/// <summary>Creates static-key or STS-backed OSS clients and caches temporary credentials in this process.</summary>
sealed class MotteAliyunOssClientFactory(IOptions<MotteAliyunBlobOptions> options, TimeProvider timeProvider) : IMotteAliyunOssClientFactory
{
    readonly MotteAliyunBlobOptions _options = options.Value;
    readonly Lock _gate = new();
    IOss? _client;
    DateTimeOffset _refreshAfter;

    public IOss Create()
    {
        lock (_gate)
        {
            var now = timeProvider.GetUtcNow();
            if (_client is not null && now < _refreshAfter)
            {
                return _client;
            }

            var endpoint = MotteAliyunBlobNaming.NormalizeEndpoint(_options.Endpoint!);
            var configuration = new ClientConfiguration { IsCname = _options.UseCname };
            if (!_options.UseSecurityTokenService)
            {
                _client = new OssClient(endpoint, _options.AccessKeyId!, _options.AccessKeySecret!, configuration);
                _refreshAfter = DateTimeOffset.MaxValue;
                return _client;
            }

            var profile = DefaultProfile.GetProfile(_options.RegionId, _options.AccessKeyId, _options.AccessKeySecret);
            var sts = new DefaultAcsClient(profile);
            var request = new AssumeRoleRequest
            {
                AcceptFormat = FormatType.JSON,
                RoleArn = _options.RoleArn,
                RoleSessionName = _options.RoleSessionName,
                DurationSeconds = _options.DurationSeconds,
                Policy = string.IsNullOrWhiteSpace(_options.Policy) ? null : _options.Policy,
            };
            var response = sts.GetAcsResponse(request);
            var credentials = response.Credentials
                ?? throw new InvalidOperationException("The STS AssumeRole response contained no credentials.");

            _client = new OssClient(
                endpoint,
                credentials.AccessKeyId,
                credentials.AccessKeySecret,
                credentials.SecurityToken,
                configuration);
            _refreshAfter = timeProvider.GetUtcNow().AddSeconds(Math.Max(60, _options.DurationSeconds - 60));
            return _client;
        }
    }
}
