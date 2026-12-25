using Microsoft.Extensions.Options;
using Minio;

namespace Motte.BlobStoring.Minio;

/// <summary>Builds one MinIO client per configured endpoint and keeps them for the singleton lifetime.</summary>
sealed class MotteMinioClientFactory(IOptions<MotteMinioBlobOptions> options, IHttpClientFactory httpClientFactory)
    : IMotteMinioClientFactory
{
    readonly MotteMinioBlobOptions _options = options.Value;
    readonly Lock _gate = new();
    readonly Dictionary<MotteBlobEndpointKind, IMinioClient> _clients = [];

    public IMinioClient Create(MotteBlobEndpointKind endpoint)
    {
        lock (_gate)
        {
            if (_clients.TryGetValue(endpoint, out var existing))
            {
                return existing;
            }

            var configured = MotteMinioBlobNaming.ResolveEndpoint(_options, endpoint);
            if (string.IsNullOrWhiteSpace(configured))
            {
                throw new InvalidOperationException($"Motte:BlobStoring:Minio has no endpoint configured for {endpoint}.");
            }

            var parsed = MotteMinioBlobNaming.ParseEndpoint(configured, _options.WithSSL);
            var http = httpClientFactory.CreateClient(MotteMinioBlobProvider.HttpClientName);
            var builder = new MinioClient()
                .WithEndpoint(parsed.HostPort)
                .WithCredentials(_options.AccessKey!, _options.SecretKey!)
                .WithHttpClient(http);
            if (parsed.UseSsl)
            {
                builder.WithSSL();
            }

            if (!string.IsNullOrWhiteSpace(_options.Region))
            {
                builder.WithRegion(_options.Region);
            }

            var client = builder.Build();
            _clients[endpoint] = client;
            return client;
        }
    }
}
