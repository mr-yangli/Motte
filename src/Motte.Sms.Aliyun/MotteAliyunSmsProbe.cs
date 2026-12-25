using System.Globalization;
using AlibabaCloud.SDK.Dysmsapi20170525.Models;
using Microsoft.Extensions.Options;
using Motte.Conventions;
using Motte.Health;
using Motte.Results;

namespace Motte.Sms.Aliyun;

/// <summary>Proves the configured Aliyun SMS credentials and endpoint can run a read-only receipt query.</summary>
/// <remarks>
/// Registered explicitly by <see cref="MotteSmsAliyunModule"/>. When no <c>ProbePhoneNumber</c> is configured the
/// probe reports ready without making a request, because every Aliyun SMS API requires a target and there is no
/// harmless account-level ping. Credentials and phone numbers stay out of the returned error.
/// </remarks>
[MotteRegisterServices(Ignore = true)]
public sealed class MotteAliyunSmsProbe(
    IOptions<MotteAliyunSmsOptions> options,
    IMotteAliyunSmsClientFactory clientFactory,
    TimeProvider timeProvider) : IMotteDependencyProbe
{
    /// <inheritdoc />
    public string Name => "sms-aliyun";

    /// <inheritdoc />
    public async ValueTask<MotteResult> CheckAsync(CancellationToken cancellationToken)
    {
        var phone = options.Value.ProbePhoneNumber;
        if (string.IsNullOrWhiteSpace(phone))
        {
            return MotteResult.Success();
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Yesterday in UTC is always within Aliyun's 30-day query window regardless of the host time zone.
            var request = new QuerySendDetailsRequest
            {
                PhoneNumber = phone.Trim(),
                SendDate = timeProvider.GetUtcNow().AddDays(-1).ToString("yyyyMMdd", CultureInfo.InvariantCulture),
                CurrentPage = 1,
                PageSize = 1,
            };
            var response = await clientFactory.Create().QuerySendDetailsAsync(request).WaitAsync(cancellationToken);
            return string.Equals(response.Body?.Code, "OK", StringComparison.OrdinalIgnoreCase)
                ? MotteResult.Success()
                : Unavailable();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return Unavailable();
        }
    }

    static MotteResult Unavailable()
        => MotteResult.Failure(new MotteError("Health.AliyunSmsUnavailable", "The Aliyun SMS service did not answer."));
}
