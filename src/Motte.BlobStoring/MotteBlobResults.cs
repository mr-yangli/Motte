using Motte.Results;

namespace Motte.BlobStoring;

/// <summary>
/// Builds the failures this surface answers with, so a code and its message stay together.
/// </summary>
public static class MotteBlobResults
{
    /// <summary>A refusal with a stable code.</summary>
    public static MotteResult<T> Failure<T>(string code, string message) where T : notnull
        => MotteResult<T>.Failure(new MotteError(code, message));

    /// <summary>The answer to "not yours, or not there".</summary>
    public static MotteResult<T> NotFound<T>() where T : notnull
        => Failure<T>(MotteBlobErrorCodes.NotFound, "No stored object with that identifier is available to this subject.");

    /// <summary>A provider that refused or could not be reached.</summary>
    public static MotteResult<T> Unavailable<T>(string message, Exception? cause = null) where T : notnull
        => Failure<T>(MotteBlobErrorCodes.ProviderUnavailable, cause is null ? message : message + " " + cause.Message);
}
