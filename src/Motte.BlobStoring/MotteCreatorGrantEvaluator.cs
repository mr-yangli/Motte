namespace Motte.BlobStoring;

/// <summary>
/// The framework's own rule: an object is readable and removable by the subject that stored it.
/// </summary>
/// <remarks>
/// Deliberately narrow. A default that lets a whole tenant read each other's uploads is a decision an application
/// makes, not one a framework makes on its behalf, so this evaluator abstains for everyone else and a contributed
/// evaluator is what widens access. Hosts that register their own evaluator first keep precedence (§3.4).
/// </remarks>
public sealed class MotteCreatorGrantEvaluator : IMotteBlobGrantEvaluator
{
    /// <inheritdoc />
    public MotteBlobGrant Evaluate(MotteBlobAccess access, MotteBlobMetadata metadata, string? subjectId)
        => subjectId is not null && string.Equals(subjectId, metadata.CreatorId, StringComparison.Ordinal)
            ? MotteBlobGrant.Allow
            : MotteBlobGrant.NoOpinion;
}
