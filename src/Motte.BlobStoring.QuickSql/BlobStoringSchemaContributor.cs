using QuickSql;
using Motte.QuickSql;

namespace Motte.BlobStoring.QuickSql;

/// <summary>
/// Tells the DbMigrator that the object metadata table belongs to this module.
/// </summary>
public sealed class BlobStoringSchemaContributor : IQuickSqlSchemaContributor
{
    /// <inheritdoc />
    public void RegisterEntities(QuickSqlOrm orm) => orm.Schemas.Contract<MotteBlobRecord>();
}
