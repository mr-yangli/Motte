using QuickSql;
using Motte.QuickSql;

namespace Motte.EventBus.QuickSql;

/// <summary>Tells the DbMigrator that the outbox and inbox tables belong to this module.</summary>
public sealed class EventBusSchemaContributor : IQuickSqlSchemaContributor
{
    /// <inheritdoc />
    public void RegisterEntities(QuickSqlOrm orm)
    {
        orm.Schemas.Contract<MotteEventOutboxRecord>();
        orm.Schemas.Contract<MotteEventInboxRecord>();
    }
}
