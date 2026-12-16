using Microsoft.Extensions.DependencyInjection;
using Motte.Conventions;

namespace Motte.BlobStoring;

/// <summary>The answer one grant evaluator gives about a requested access.</summary>
public enum MotteBlobGrant
{
    /// <summary>This evaluator has no rule for the case; ask the next one.</summary>
    NoOpinion = 0,

    /// <summary>Allow, and stop asking.</summary>
    Allow = 1,

    /// <summary>Refuse, and stop asking. A refusal is final so a broad module rule cannot undo a narrow one.</summary>
    Deny = 2,
}

/// <summary>
/// Contributor that decides whether the current subject may do this to this object.
/// </summary>
/// <remarks>
/// Access is a question the application answers, not a property of a key (§11.3). Evaluators run in registration
/// order; if every one abstains, access is refused. That fail-closed default is deliberate: an object nobody
/// claimed is an object nobody may read.
/// </remarks>
[MotteCollectionContract(ServiceLifetime.Scoped)]
public interface IMotteBlobGrantEvaluator
{
    /// <summary>Evaluates one access for the current subject.</summary>
    MotteBlobGrant Evaluate(MotteBlobAccess access, MotteBlobMetadata metadata, string? subjectId);
}
