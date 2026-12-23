using QuickSql.Metadata;

namespace Motte.QuickSql;

/// <summary>
/// Applies Motte's application-assigned key convention to entities that derive from the DDD entity base.
/// </summary>
internal static class MotteEntityKeyConvention
{
    /// <summary>Marks primary-key columns of Motte entities as application supplied, never database identities.</summary>
    public static EntityContract Adjust(EntityContract contract)
    {
        ArgumentNullException.ThrowIfNull(contract);

        if (!typeof(Motte.Domain.Entities.Entity).IsAssignableFrom(contract.ClrType))
        {
            return contract;
        }

        var hasIdentity = false;
        foreach (var column in contract.Columns)
        {
            if (column.IsPrimary && column.IsIdentity)
            {
                hasIdentity = true;
                break;
            }
        }

        if (!hasIdentity)
        {
            return contract;
        }

        var columns = new ColumnContract[contract.Columns.Length];
        for (var index = 0; index < columns.Length; index++)
        {
            var column = contract.Columns[index];
            columns[index] = column.IsPrimary && column.IsIdentity
                ? column with { IsIdentity = false }
                : column;
        }

        return new EntityContract(
            contract.ClrType,
            contract.Table,
            columns,
            contract.Indexes,
            contract.Relationships,
            contract.Collections,
            contract.SkipIndexes,
            contract.Stable);
    }
}
