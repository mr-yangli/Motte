using System.Globalization;
using Microsoft.Extensions.Options;

namespace Motte.Localization;

/// <summary>Ambient culture holder backed by a flow-local value.</summary>
internal sealed class MotteCurrentCulture : IMotteCurrentCulture
{
    readonly AsyncLocal<CultureInfo?> _ambient = new();
    readonly CultureInfo _defaultCulture;
    readonly Dictionary<string, CultureInfo> _supported;

    public MotteCurrentCulture(IOptions<MotteLocalizationOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var value = options.Value;
        _supported = new Dictionary<string, CultureInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in value.SupportedCultures)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                _supported.TryAdd(name.Trim(), CultureInfo.GetCultureInfo(name.Trim()));
            }
        }

        _defaultCulture = _supported.TryGetValue(value.DefaultCulture?.Trim() ?? string.Empty, out var configured)
            ? configured
            : CultureInfo.GetCultureInfo(MotteCultures.SimplifiedChinese);
    }

    public CultureInfo Culture => _ambient.Value ?? _defaultCulture;

    public IDisposable Change(CultureInfo? culture)
    {
        var target = culture is null ? _defaultCulture : ResolveSupported(culture);
        if (Equals(Culture, target))
        {
            return NullScope.Instance;
        }

        var previous = _ambient.Value;
        _ambient.Value = target;
        return new ChangeScope(this, previous);
    }

    CultureInfo ResolveSupported(CultureInfo culture)
    {
        if (_supported.TryGetValue(culture.Name, out var supported))
        {
            return supported;
        }

        throw new ArgumentException(
            $"Culture '{culture.Name}' is not listed in {nameof(MotteLocalizationOptions)}.{nameof(MotteLocalizationOptions.SupportedCultures)}.",
            nameof(culture));
    }

    sealed class ChangeScope(MotteCurrentCulture owner, CultureInfo? previous) : IDisposable
    {
        int _restored;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _restored, 1) != 0)
            {
                return;
            }

            owner._ambient.Value = previous;
        }
    }

    sealed class NullScope : IDisposable
    {
        public static readonly NullScope Instance = new();

        public void Dispose()
        {
        }
    }
}
