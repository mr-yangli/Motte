using Motte.Application.Dtos;
using Motte.Data;
using QuickSql.Query;

namespace System.Linq;

/// <summary>QuickSql query extensions used by application services.</summary>
public static class QuickSqlQueryExtensions
{
    /// <summary>Applies one-based paging to a QuickSql query.</summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="queryable">The query to page.</param>
    /// <param name="input">The paging input.</param>
    /// <returns>The paged query.</returns>
    public static IQuery<TEntity> PageBy<TEntity>(this IQuery<TEntity> queryable, IPagedRequestInput input)
        where TEntity : class, IEntity
    {
        ArgumentNullException.ThrowIfNull(queryable);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentOutOfRangeException.ThrowIfLessThan(input.PageIndex, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(input.PageSize, 1);

        var skipCount = ((long)input.PageIndex - 1) * input.PageSize;
        if (skipCount > int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(input), "The requested page is outside the supported range.");
        }

        return queryable.Skip((int)skipCount).Take(input.PageSize);
    }
}
