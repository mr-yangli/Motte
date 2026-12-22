using System.ComponentModel.DataAnnotations;

namespace Motte.Application.Dtos;

/// <summary>Default page-size input with an upper bound validated through DataAnnotations.</summary>
[Serializable]
public class PagedSizeRequestInput : IPagedSizeRequestInput, IValidatableObject
{
    /// <summary>Gets or sets the default page size. Defaults to 10.</summary>
    public static int DefaultPageSize { get; set; } = 10;

    /// <summary>Gets or sets the maximum accepted page size. Defaults to 1,000.</summary>
    public static int MaxPageSizeCount { get; set; } = 1000;

    /// <inheritdoc />
    [Range(1, int.MaxValue)]
    public virtual int PageSize { get; set; } = DefaultPageSize;

    /// <inheritdoc />
    public virtual IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        ArgumentNullException.ThrowIfNull(validationContext);

        if (PageSize > MaxPageSizeCount)
        {
            yield return new ValidationResult(
                $"{nameof(PageSize)} can not be more than {MaxPageSizeCount}! "
                + $"Increase {typeof(PagedSizeRequestInput).FullName}.{nameof(MaxPageSizeCount)} on the server side to allow more results.",
                [nameof(PageSize)]);
        }
    }
}
