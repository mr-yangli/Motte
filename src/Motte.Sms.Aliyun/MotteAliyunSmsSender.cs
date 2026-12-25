using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using AlibabaCloud.SDK.Dysmsapi20170525;
using AlibabaCloud.SDK.Dysmsapi20170525.Models;
using Microsoft.Extensions.Options;
using Motte.Conventions;
using Motte.Results;
using Tea;

namespace Motte.Sms.Aliyun;

/// <summary>Aliyun Dysmsapi provider with template sends, receipt queries, mapped errors and bounded retries.</summary>
/// <remarks>
/// <para>
/// Sends map to <c>SendSms</c> with the configured signature and the template parameters serialized as JSON.
/// The message's idempotency key, or its correlation id when no key is set, travels in <c>OutId</c>; Aliyun
/// does not deduplicate on that field, so callers remain responsible for not issuing duplicate logical sends.
/// </para>
/// <para>
/// Retries are bounded by <see cref="MotteAliyunSmsOptions.MaxAttempts"/> and use exponential backoff for
/// transport failures, 5xx responses and throttling. Business rejections such as template, signature, target,
/// balance and quota errors are returned immediately. Errors never include credentials, phone numbers,
/// template parameters, or raw provider text.
/// </para>
/// </remarks>
[MotteRegisterServices(Ignore = true)]
public sealed class MotteAliyunSmsSender : IMotteSmsSender
{
    const string SendUnconfirmedMessage =
        "The SMS provider could not confirm acceptance; the message may have been sent. Retry only with a stable idempotency key.";

    const string QueryUnavailableMessage = "The SMS provider receipt query failed.";

    readonly MotteAliyunSmsOptions _options;
    readonly IMotteAliyunSmsClientFactory _clientFactory;

    /// <summary>Creates the sender from bound options and the client factory.</summary>
    public MotteAliyunSmsSender(IOptions<MotteAliyunSmsOptions> options, IMotteAliyunSmsClientFactory clientFactory)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clientFactory);
        _options = options.Value;
        _clientFactory = clientFactory;
    }

    /// <inheritdoc />
    public string Name => MotteAliyunSmsOptions.ProviderName;

    /// <inheritdoc />
    public ValueTask<MotteResult<MotteSmsSendResult>> SendAsync(
        MotteSmsMessage message,
        CancellationToken cancellationToken = default)
    {
        var invalid = MotteSmsValidation.Validate(message);
        if (invalid is not null)
        {
            return ValueTask.FromResult(MotteResult<MotteSmsSendResult>.Failure(invalid));
        }

        var request = new SendSmsRequest
        {
            PhoneNumbers = message.PhoneNumber.Trim(),
            SignName = _options.SignName!.Trim(),
            TemplateCode = message.TemplateCode.Trim(),
            TemplateParam = message.TemplateParameters.Count == 0
                ? null
                : JsonSerializer.Serialize(message.TemplateParameters),
            OutId = message.IdempotencyKey?.Trim() ?? message.CorrelationId?.Trim(),
        };

        return SendCoreAsync(request, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask<MotteResult<MotteSmsReceipt>> QueryAsync(
        MotteSmsReceiptQuery query,
        CancellationToken cancellationToken = default)
    {
        var invalid = MotteSmsValidation.Validate(query);
        if (invalid is not null)
        {
            return ValueTask.FromResult(MotteResult<MotteSmsReceipt>.Failure(invalid));
        }

        var request = new QuerySendDetailsRequest
        {
            BizId = query.ProviderMessageId.Trim(),
            PhoneNumber = query.PhoneNumber.Trim(),
            SendDate = query.SendDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
            CurrentPage = 1,
            PageSize = 10,
        };

        return QueryCoreAsync(request, query.ProviderMessageId.Trim(), cancellationToken);
    }

    async ValueTask<MotteResult<MotteSmsSendResult>> SendCoreAsync(
        SendSmsRequest request,
        CancellationToken cancellationToken)
    {
        return await ExecuteWithRetryAsync(
            static (client, sendRequest) => client.SendSmsAsync(sendRequest),
            request,
            MapSendResponse,
            SendUnconfirmedMessage,
            cancellationToken);
    }

    async ValueTask<MotteResult<MotteSmsReceipt>> QueryCoreAsync(
        QuerySendDetailsRequest request,
        string providerMessageId,
        CancellationToken cancellationToken)
    {
        return await ExecuteWithRetryAsync(
            static (client, queryRequest) => client.QuerySendDetailsAsync(queryRequest),
            request,
            response => MapQueryResponse(response, providerMessageId),
            QueryUnavailableMessage,
            cancellationToken);
    }

    async ValueTask<MotteResult<TResult>> ExecuteWithRetryAsync<TRequest, TResponse, TResult>(
        Func<Client, TRequest, Task<TResponse>> operation,
        TRequest request,
        Func<TResponse, ProviderAttempt<TResult>> map,
        string unavailableMessage,
        CancellationToken cancellationToken)
        where TResponse : class
        where TResult : class
    {
        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            ProviderAttempt<TResult> outcome;
            try
            {
                var response = await operation(_clientFactory.Create(), request).WaitAsync(cancellationToken);
                outcome = map(response);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                outcome = ClassifyException<TResult>(exception, unavailableMessage);
            }

            if (outcome.Value is not null)
            {
                return MotteResult<TResult>.Success(outcome.Value);
            }

            if (!outcome.Retryable || attempt >= _options.MaxAttempts)
            {
                return MotteResult<TResult>.Failure(
                    outcome.Error ?? new MotteError(MotteSmsErrorCodes.ProviderUnavailable, unavailableMessage));
            }

            await DelayBeforeRetryAsync(attempt, cancellationToken);
        }
    }

    async ValueTask DelayBeforeRetryAsync(int attempt, CancellationToken cancellationToken)
    {
        if (_options.RetryBackoffMilliseconds == 0)
        {
            return;
        }

        var delay = (long)_options.RetryBackoffMilliseconds << (attempt - 1);
        await Task.Delay(TimeSpan.FromMilliseconds(Math.Min(delay, 10000)), cancellationToken);
    }

    static ProviderAttempt<MotteSmsSendResult> MapSendResponse(SendSmsResponse response)
    {
        var body = response.Body;
        if (body is null)
        {
            return ProviderAttempt<MotteSmsSendResult>.Failure(
                new MotteError(MotteSmsErrorCodes.ProviderUnavailable, SendUnconfirmedMessage),
                retryable: true);
        }

        if (string.Equals(body.Code, "OK", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(body.BizId))
            {
                return ProviderAttempt<MotteSmsSendResult>.Failure(
                    new MotteError(MotteSmsErrorCodes.ProviderUnavailable, "The SMS provider accepted the message but returned no message id."));
            }

            return ProviderAttempt<MotteSmsSendResult>.Success(new MotteSmsSendResult(
                MotteAliyunSmsOptions.ProviderName,
                body.BizId,
                string.IsNullOrWhiteSpace(body.RequestId) ? null : body.RequestId));
        }

        var mapped = MapProviderCode(body.Code, response.StatusCode, SendUnconfirmedMessage);
        return ProviderAttempt<MotteSmsSendResult>.Failure(mapped.Error, mapped.Retryable);
    }

    static ProviderAttempt<MotteSmsReceipt> MapQueryResponse(QuerySendDetailsResponse response, string providerMessageId)
    {
        var body = response.Body;
        if (body is null)
        {
            return ProviderAttempt<MotteSmsReceipt>.Failure(
                new MotteError(MotteSmsErrorCodes.ProviderUnavailable, QueryUnavailableMessage),
                retryable: true);
        }

        if (!string.Equals(body.Code, "OK", StringComparison.OrdinalIgnoreCase))
        {
            var mapped = MapProviderCode(body.Code, response.StatusCode, QueryUnavailableMessage);
            return ProviderAttempt<MotteSmsReceipt>.Failure(mapped.Error, mapped.Retryable);
        }

        var detail = body.SmsSendDetailDTOs?.SmsSendDetailDTO?.FirstOrDefault();
        if (detail is null)
        {
            return ProviderAttempt<MotteSmsReceipt>.Failure(
                new MotteError(MotteSmsErrorCodes.ReceiptNotFound, "The SMS provider has no receipt for that message."));
        }

        var status = detail.SendStatus switch
        {
            1 => MotteSmsDeliveryStatus.Pending,
            2 => MotteSmsDeliveryStatus.Failed,
            3 => MotteSmsDeliveryStatus.Delivered,
            _ => MotteSmsDeliveryStatus.Unknown,
        };
        return ProviderAttempt<MotteSmsReceipt>.Success(
            new MotteSmsReceipt(MotteAliyunSmsOptions.ProviderName, providerMessageId, status));
    }

    static ProviderAttempt<TResult> ClassifyException<TResult>(Exception exception, string unavailableMessage)
        where TResult : class
    {
        if (exception is TeaException teaException)
        {
            var mapped = MapProviderCode(teaException.Code, teaException.StatusCode, unavailableMessage);
            return ProviderAttempt<TResult>.Failure(mapped.Error, mapped.Retryable);
        }

        return exception switch
        {
            TeaRetryableException => ProviderAttempt<TResult>.Failure(
                new MotteError(MotteSmsErrorCodes.ProviderUnavailable, unavailableMessage), retryable: true),
            TeaUnretryableException => ProviderAttempt<TResult>.Failure(
                new MotteError(MotteSmsErrorCodes.ProviderUnavailable, unavailableMessage)),
            TimeoutException or OperationCanceledException or HttpRequestException or WebException or IOException or SocketException =>
                ProviderAttempt<TResult>.Failure(
                    new MotteError(MotteSmsErrorCodes.ProviderUnavailable, unavailableMessage), retryable: true),
            _ => ProviderAttempt<TResult>.Failure(
                new MotteError(MotteSmsErrorCodes.ProviderUnavailable, unavailableMessage)),
        };
    }

    static MappedFailure MapProviderCode(string? providerCode, int? httpStatus, string unavailableMessage)
    {
        var code = providerCode?.Trim() ?? string.Empty;

        if (httpStatus == 429 || Contains(code, "Throttl"))
        {
            return new MappedFailure(
                new MotteError(MotteSmsErrorCodes.RateLimited, "The SMS provider rate-limited the request."),
                Retryable: true);
        }

        if (httpStatus >= 500
            || Contains(code, "ServiceUnavailable")
            || Contains(code, "InternalError")
            || Contains(code, "ServerError"))
        {
            return new MappedFailure(
                new MotteError(MotteSmsErrorCodes.ProviderUnavailable, unavailableMessage),
                Retryable: true);
        }

        if (StartsWith(code, "InvalidAccessKeyId")
            || Contains(code, "SignatureDoesNotMatch")
            || StartsWith(code, "Forbidden")
            || StartsWith(code, "Unauthorized")
            || Contains(code, "SecurityToken"))
        {
            return new MappedFailure(
                new MotteError(MotteSmsErrorCodes.AuthorizationFailed, "The SMS provider rejected the configured credentials."),
                Retryable: false);
        }

        if (Contains(code, "AMOUNT_NOT_ENOUGH") || Contains(code, "BALANCE"))
        {
            return new MappedFailure(
                new MotteError(MotteSmsErrorCodes.InsufficientBalance, "The SMS provider account has insufficient balance."),
                Retryable: false);
        }

        if (Contains(code, "OUT_OF_SERVICE") || Contains(code, "ACCOUNT_NOT_EXISTS") || Contains(code, "ACCOUNT_DISABLED"))
        {
            return new MappedFailure(
                new MotteError(MotteSmsErrorCodes.AccountUnavailable, "The SMS provider account cannot send messages."),
                Retryable: false);
        }

        if (Contains(code, "LIMIT_CONTROL") || Contains(code, "LIMIT_EXCEEDED") || Contains(code, "OVER_LIMIT"))
        {
            return new MappedFailure(
                new MotteError(MotteSmsErrorCodes.RateLimited, "The SMS provider rate-limited or quota-limited the request."),
                Retryable: false);
        }

        if (Contains(code, "TEMPLATE"))
        {
            return new MappedFailure(
                new MotteError(MotteSmsErrorCodes.TemplateRejected, "The SMS provider rejected the template or its parameters."),
                Retryable: false);
        }

        if (Contains(code, "SIGN"))
        {
            return new MappedFailure(
                new MotteError(MotteSmsErrorCodes.SignatureRejected, "The SMS provider rejected the configured signature."),
                Retryable: false);
        }

        if (Contains(code, "MOBILE") || Contains(code, "PHONE"))
        {
            return new MappedFailure(
                new MotteError(MotteSmsErrorCodes.TargetRejected, "The SMS provider rejected the target phone number."),
                Retryable: false);
        }

        return new MappedFailure(
            new MotteError(MotteSmsErrorCodes.Rejected, "The SMS provider rejected the request."),
            Retryable: false);
    }

    static bool Contains(string value, string fragment)
        => value.Contains(fragment, StringComparison.OrdinalIgnoreCase);

    static bool StartsWith(string value, string prefix)
        => value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

    readonly record struct MappedFailure(MotteError Error, bool Retryable);

    readonly record struct ProviderAttempt<T>(T? Value, MotteError? Error, bool Retryable)
        where T : class
    {
        public static ProviderAttempt<T> Success(T value) => new(value, null, false);

        public static ProviderAttempt<T> Failure(MotteError error, bool retryable = false) => new(null, error, retryable);
    }
}
