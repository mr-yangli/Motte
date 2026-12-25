using Aliyun.OSS;

namespace Motte.BlobStoring.Aliyun;

/// <summary>Builds the OSS client used by <see cref="MotteAliyunBlobProvider"/>.</summary>
/// <remarks>A host may replace this registration to inject a preconfigured client or a different credential source.</remarks>
public interface IMotteAliyunOssClientFactory
{
    /// <summary>Returns a client holding currently valid credentials.</summary>
    IOss Create();
}
