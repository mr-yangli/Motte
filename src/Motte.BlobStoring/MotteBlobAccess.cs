namespace Motte.BlobStoring;

/// <summary>What a caller is asking to do with an object, used when consulting the grant evaluators.</summary>
public enum MotteBlobAccess
{
    /// <summary>Read the bytes.</summary>
    Read = 0,

    /// <summary>Replace or add the bytes.</summary>
    Write = 1,

    /// <summary>Remove the object.</summary>
    Delete = 2,

    /// <summary>Mint a time-limited URL that lets a third party read the bytes.</summary>
    Share = 3,
}
