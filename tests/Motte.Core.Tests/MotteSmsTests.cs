using Microsoft.Extensions.DependencyInjection;
using Motte.Modularity;
using Motte.Sms;
using Xunit;

namespace Motte.Core.Tests;

/// <summary>Pins the provider-neutral SMS contract validation and the absence of a default sender.</summary>
public sealed class MotteSmsTests
{
    static MotteSmsMessage ValidMessage() => new()
    {
        PhoneNumber = "13800138000",
        TemplateCode = "SMS_123456",
        TemplateParameters = new Dictionary<string, string> { ["code"] = "123456" },
        Purpose = MotteSmsPurpose.Verification,
        IdempotencyKey = "idem-1",
    };

    [Fact]
    public void MessageValidation_AcceptsValidMessages_WithOptionalPlusAndTrimmedPhone()
    {
        Assert.Null(MotteSmsValidation.Validate(ValidMessage()));
        Assert.Null(MotteSmsValidation.Validate(new MotteSmsMessage
        {
            PhoneNumber = "  +8613800138000  ",
            TemplateCode = "SMS_1",
            TemplateParameters = new Dictionary<string, string>(),
            Purpose = MotteSmsPurpose.Transactional,
        }));
    }

    [Fact]
    public void MessageValidation_RejectsMalformedFields_WithoutEchoingValues()
    {
        var invalidPhones = new[]
        {
            "", " ", "1380013800a", "138 0013 8000", "13800138000,13900139000",
            "+", "12345", "123456789012345678901", "+13800138000+", "１３８００１３８０００",
        };
        foreach (var phone in invalidPhones)
        {
            var message = ValidMessage() with { PhoneNumber = phone };
            var error = MotteSmsValidation.Validate(message);
            Assert.NotNull(error);
            Assert.Equal(MotteSmsErrorCodes.InvalidMessage, error.Code);
        }

        Assert.Equal(MotteSmsErrorCodes.InvalidMessage,
            MotteSmsValidation.Validate(ValidMessage() with { TemplateCode = " " })?.Code);
        Assert.Equal(MotteSmsErrorCodes.InvalidMessage,
            MotteSmsValidation.Validate(ValidMessage() with { TemplateCode = new string('T', 65) })?.Code);
        Assert.Equal(MotteSmsErrorCodes.InvalidMessage,
            MotteSmsValidation.Validate(ValidMessage() with { Purpose = (MotteSmsPurpose)99 })?.Code);
        Assert.Equal(MotteSmsErrorCodes.InvalidMessage,
            MotteSmsValidation.Validate(ValidMessage() with { TemplateParameters = null! })?.Code);

        var tooMany = Enumerable.Range(0, 33).ToDictionary(index => "k" + index, _ => "v");
        Assert.Equal(MotteSmsErrorCodes.InvalidMessage,
            MotteSmsValidation.Validate(ValidMessage() with { TemplateParameters = tooMany })?.Code);
        Assert.Equal(MotteSmsErrorCodes.InvalidMessage,
            MotteSmsValidation.Validate(ValidMessage() with
            {
                TemplateParameters = new Dictionary<string, string> { [" "] = "secret-value" },
            })?.Code);
        Assert.Equal(MotteSmsErrorCodes.InvalidMessage,
            MotteSmsValidation.Validate(ValidMessage() with
            {
                TemplateParameters = new Dictionary<string, string> { ["code"] = new string('x', 513) },
            })?.Code);
        Assert.Equal(MotteSmsErrorCodes.InvalidMessage,
            MotteSmsValidation.Validate(ValidMessage() with { IdempotencyKey = " " })?.Code);
        Assert.Equal(MotteSmsErrorCodes.InvalidMessage,
            MotteSmsValidation.Validate(ValidMessage() with { IdempotencyKey = new string('i', 257) })?.Code);
        Assert.Equal(MotteSmsErrorCodes.InvalidMessage,
            MotteSmsValidation.Validate(ValidMessage() with { CorrelationId = new string('c', 257) })?.Code);

        var sensitive = MotteSmsValidation.Validate(ValidMessage() with
        {
            PhoneNumber = "0138001380a",
            TemplateParameters = new Dictionary<string, string> { [" "] = "verification-secret" },
        });
        Assert.DoesNotContain("verification-secret", sensitive!.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("0138001380a", sensitive.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReceiptQueryValidation_AcceptsValidQuery_AndRejectsMalformedFields()
    {
        var valid = new MotteSmsReceiptQuery
        {
            ProviderMessageId = "biz-1",
            PhoneNumber = "+8613800138000",
            SendDate = new DateOnly(2026, 12, 25),
        };
        Assert.Null(MotteSmsValidation.Validate(valid));
        Assert.Equal(MotteSmsErrorCodes.InvalidQuery, MotteSmsValidation.Validate((MotteSmsReceiptQuery?)null)!.Code);
        Assert.Equal(MotteSmsErrorCodes.InvalidQuery,
            MotteSmsValidation.Validate(valid with { ProviderMessageId = " " })?.Code);
        Assert.Equal(MotteSmsErrorCodes.InvalidQuery,
            MotteSmsValidation.Validate(valid with { PhoneNumber = "123" })?.Code);
        Assert.Equal(MotteSmsErrorCodes.InvalidQuery,
            MotteSmsValidation.Validate(valid with { SendDate = default })?.Code);
    }

    [Fact]
    public void SmsModule_RegistersNoSender_AndProviderAssembliesAreNotScannedWithoutTheirModule()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMotteApplication<SmsContractsHostModule>();

        Assert.DoesNotContain(services, static descriptor => descriptor.ServiceType == typeof(IMotteSmsSender));
        Assert.DoesNotContain(services, static descriptor =>
            descriptor.ServiceType == typeof(Motte.Health.IMotteDependencyProbe)
            && descriptor.ImplementationType == typeof(Motte.Sms.Aliyun.MotteAliyunSmsProbe));

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<IMotteSmsSender>());
    }
}

[DependsOn(typeof(MotteSmsModule))]
sealed class SmsContractsHostModule : MotteModule;
