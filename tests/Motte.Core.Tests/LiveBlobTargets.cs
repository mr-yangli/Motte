using Xunit;

namespace Motte.Core.Tests;

sealed record MinioLiveTarget(string Endpoint, string AccessKey, string SecretKey, string Bucket, bool WithSSL, string? Region);

sealed record AliyunOssLiveTarget(string Endpoint, string AccessKeyId, string AccessKeySecret, string Bucket);

/// <summary>
/// Configuration for live MinIO / OSS tests. Environment variables win; otherwise a key=value file at the
/// repository root (<c>motte-test.minio.local.txt</c>, <c>motte-test.aliyun-oss.local.txt</c>) is read.
/// Missing configuration skips the live tests instead of passing without checking anything.
/// </summary>
static class LiveBlobTargets
{
    public static MinioLiveTarget? Minio()
    {
        var values = Read(
            "motte-test.minio.local.txt",
            ("Endpoint", "MOTTE_MINIO_ENDPOINT"),
            ("AccessKey", "MOTTE_MINIO_ACCESS_KEY"),
            ("SecretKey", "MOTTE_MINIO_SECRET_KEY"),
            ("Bucket", "MOTTE_MINIO_BUCKET"),
            ("WithSSL", "MOTTE_MINIO_WITH_SSL"),
            ("Region", "MOTTE_MINIO_REGION"));
        if (!TryRequired(values, "Endpoint", "AccessKey", "SecretKey", "Bucket", out var endpoint, out var accessKey, out var secretKey, out var bucket))
        {
            return null;
        }

        var withSsl = values.TryGetValue("WithSSL", out var ssl)
            && bool.TryParse(ssl, out var parsed)
            && parsed;
        values.TryGetValue("Region", out var region);
        return new MinioLiveTarget(endpoint, accessKey, secretKey, bucket, withSsl, string.IsNullOrWhiteSpace(region) ? null : region);
    }

    public static AliyunOssLiveTarget? AliyunOss()
    {
        var values = Read(
            "motte-test.aliyun-oss.local.txt",
            ("Endpoint", "MOTTE_ALIYUN_OSS_ENDPOINT"),
            ("AccessKeyId", "MOTTE_ALIYUN_OSS_ACCESS_KEY_ID"),
            ("AccessKeySecret", "MOTTE_ALIYUN_OSS_ACCESS_KEY_SECRET"),
            ("Bucket", "MOTTE_ALIYUN_OSS_BUCKET"));
        return TryRequired(values, "Endpoint", "AccessKeyId", "AccessKeySecret", "Bucket", out var endpoint, out var accessKeyId, out var accessKeySecret, out var bucket)
            ? new AliyunOssLiveTarget(endpoint, accessKeyId, accessKeySecret, bucket)
            : null;
    }

    public static void SkipUnlessMinio(MinioLiveTarget? target)
        => Assert.SkipUnless(target is not null,
            "未配置 MinIO 活靶（环境变量或 motte-test.minio.local.txt 都没有）。");

    public static void SkipUnlessAliyunOss(AliyunOssLiveTarget? target)
        => Assert.SkipUnless(target is not null,
            "未配置阿里云 OSS 活靶（环境变量或 motte-test.aliyun-oss.local.txt 都没有）。");

    static bool TryRequired(
        Dictionary<string, string> values,
        string first,
        string second,
        string third,
        string fourth,
        out string firstValue,
        out string secondValue,
        out string thirdValue,
        out string fourthValue)
    {
        string? a = null, b = null, c = null, d = null;
        var ok = values.TryGetValue(first, out a)
            && values.TryGetValue(second, out b)
            && values.TryGetValue(third, out c)
            && values.TryGetValue(fourth, out d);
        firstValue = a ?? string.Empty;
        secondValue = b ?? string.Empty;
        thirdValue = c ?? string.Empty;
        fourthValue = d ?? string.Empty;
        return ok;
    }

    static Dictionary<string, string> Read(string fileName, params (string Key, string Environment)[] entries)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, fileName);
            if (!File.Exists(path))
            {
                continue;
            }

            foreach (var raw in File.ReadLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#'))
                {
                    continue;
                }

                var equals = line.IndexOf('=');
                if (equals <= 0)
                {
                    continue;
                }

                values[line[..equals].Trim()] = line[(equals + 1)..].Trim();
            }

            break;
        }

        foreach (var (key, environment) in entries)
        {
            var fromEnvironment = Environment.GetEnvironmentVariable(environment);
            if (!string.IsNullOrWhiteSpace(fromEnvironment))
            {
                values[key] = fromEnvironment.Trim();
            }
        }

        return values;
    }
}
