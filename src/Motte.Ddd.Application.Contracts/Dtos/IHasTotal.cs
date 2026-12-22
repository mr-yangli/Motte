namespace Motte.Application.Dtos;

/// <summary>Standard contract for exposing the total item count of a result.</summary>
public interface IHasTotal
{
    /// <summary>Gets or sets the total count of items.</summary>
    long Total { get; set; }
}
