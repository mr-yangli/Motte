using QuickSql.Tracking;

namespace Motte.QuickSql;

/// <summary>Collects the tracked entities a save changed, by operation, for entity change event dispatch.</summary>
internal sealed class MotteTrackedEntityChanges
{
    /// <summary>Entities inserted by the save, in change-tracker order.</summary>
    public List<object>? Added { get; private set; }

    /// <summary>Entities updated by the save, in change-tracker order.</summary>
    public List<object>? Modified { get; private set; }

    /// <summary>Entities deleted by the save, in change-tracker order.</summary>
    public List<object>? Deleted { get; private set; }

    /// <summary>Whether no entity was changed.</summary>
    public bool IsEmpty => Added is null && Modified is null && Deleted is null;

    /// <summary>Records one changed entity under its tracker state.</summary>
    /// <param name="state">State reported by the change tracker.</param>
    /// <param name="entity">The changed entity.</param>
    public void Record(EntityState state, object entity)
    {
        switch (state)
        {
            case EntityState.Added:
                (Added ??= []).Add(entity);
                break;
            case EntityState.Modified:
                (Modified ??= []).Add(entity);
                break;
            case EntityState.Deleted:
                (Deleted ??= []).Add(entity);
                break;
        }
    }
}
