using System.Data.Common;
using QuickSql.Metadata;
using QuickSql.Schema;

namespace Motte.QuickSql;

/// <summary>Delegates an entity schema while publishing the adjusted Motte contract.</summary>
internal sealed class MotteEntityTypeSchema<T>(
    IEntityTypeSchema<T> inner,
    EntityContract contract) : IEntityTypeSchema<T>
    where T : class
{
    /// <inheritdoc />
    public EntityContract Contract { get; } = contract;

    /// <inheritdoc />
    public T New() => inner.New();

    /// <inheritdoc />
    public object? GetValue(T entity, int ordinal) => inner.GetValue(entity, ordinal);

    /// <inheritdoc />
    public void SetValue(T entity, int ordinal, object? value) => inner.SetValue(entity, ordinal, value);

    /// <inheritdoc />
    public T Read(DbDataReader reader, ReadPlan plan) => inner.Read(reader, plan);

    /// <inheritdoc />
    public Func<DbDataReader, ReadPlan, T> Reader => inner.Reader;
}
