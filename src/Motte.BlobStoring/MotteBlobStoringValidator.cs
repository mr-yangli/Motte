using Microsoft.Extensions.Options;

namespace Motte.BlobStoring;

/// <summary>
/// The configuration rules for this family, checked before the host starts.
/// </summary>
/// <remarks>
/// Written as <see cref="IValidateOptions{TOptions}"/> rather than data annotations because the framework's
/// binding path never runs <c>ValidateDataAnnotations</c> — an attribute on an options class is a rule nobody
/// reads here. A validator also gets to say which rule broke, which a boolean predicate cannot.
/// </remarks>
sealed class MotteBlobStoringValidator : IValidateOptions<MotteBlobStoringOptions>
{
    public ValidateOptionsResult Validate(string? name, MotteBlobStoringOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.DefaultProvider))
        {
            return ValidateOptionsResult.Fail("Motte:BlobStoring:DefaultProvider must name a registered provider.");
        }

        if (options.MaxBytes < 1)
        {
            return ValidateOptionsResult.Fail($"Motte:BlobStoring:MaxBytes must be at least 1, found {options.MaxBytes}.");
        }

        if (options.BufferSize is < MotteBlobStoringOptions.MinBufferSize or > MotteBlobStoringOptions.MaxBufferSize)
        {
            return ValidateOptionsResult.Fail(
                $"Motte:BlobStoring:BufferSize must be between {MotteBlobStoringOptions.MinBufferSize} and "
                + $"{MotteBlobStoringOptions.MaxBufferSize} bytes, found {options.BufferSize}.");
        }

        if (options.MaxSignedUrlLifetimeTicks < 1
            || options.MaxSignedUrlLifetimeTicks > MotteBlobStoringOptions.SignedUrlLifetimeCeiling.Ticks)
        {
            return ValidateOptionsResult.Fail("Motte:BlobStoring:MaxSignedUrlLifetimeTicks must be between 1 tick and 7 days.");
        }

        if (string.Equals(options.DefaultProvider, MotteBlobStoringOptions.LocalProviderName, StringComparison.Ordinal)
            && string.IsNullOrWhiteSpace(options.LocalRoot))
        {
            return ValidateOptionsResult.Fail("Motte:BlobStoring:LocalRoot is required while the local provider is the default.");
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var container in options.Containers)
        {
            if (!MotteBlobKey.IsSafeContainer(container.Name))
            {
                return ValidateOptionsResult.Fail(
                    $"Motte:BlobStoring container name '{container.Name}' is not a safe container name.");
            }

            if (!names.Add(container.Name))
            {
                return ValidateOptionsResult.Fail($"Motte:BlobStoring declares container '{container.Name}' twice.");
            }

            if (container.MaxBytes is { } limit && limit < 1)
            {
                return ValidateOptionsResult.Fail(
                    $"Motte:BlobStoring container '{container.Name}' has a MaxBytes below 1.");
            }

            if (container.MaxSignedUrlLifetime is { } lifetime
                && (lifetime <= TimeSpan.Zero || lifetime > MotteBlobStoringOptions.SignedUrlLifetimeCeiling))
            {
                return ValidateOptionsResult.Fail(
                    $"Motte:BlobStoring container '{container.Name}' asks for a signed-URL lifetime beyond 7 days.");
            }
        }

        return ValidateOptionsResult.Success;
    }
}
