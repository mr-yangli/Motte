using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Motte.Options;

/// <summary>Validation helpers for options bound through <c>Bind&lt;TOptions&gt;</c>.</summary>
public static class MotteOptionsBuilderExtensions
{
    /// <summary>
    /// Adds a validation that runs <paramref name="validate"/> and reports what it throws as the failure.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The exception's own message is the failure text. Wrapping the call in a predicate and one fixed
    /// sentence, the way every module used to, threw that message away: an operator whose configuration
    /// failed validation was told only that some setting of the class was out of range, and had to read
    /// the source to find out which one and by how much.
    /// </para>
    /// <para>
    /// <see cref="ArgumentException"/> and <see cref="InvalidOperationException"/> are the two a validation
    /// method is expected to throw; anything else is a bug in the validation and is left to surface as
    /// itself.
    /// </para>
    /// </remarks>
    public static OptionsBuilder<TOptions> ValidateByThrowing<TOptions>(
        this OptionsBuilder<TOptions> builder,
        Action<TOptions> validate)
        where TOptions : class
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(validate);
        builder.Services.AddSingleton<IValidateOptions<TOptions>>(new ThrowingValidator<TOptions>(validate));
        return builder;
    }

    sealed class ThrowingValidator<TOptions>(Action<TOptions> validate) : IValidateOptions<TOptions>
        where TOptions : class
    {
        public ValidateOptionsResult Validate(string? name, TOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);
            try
            {
                validate(options);
                return ValidateOptionsResult.Success;
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
            {
                return ValidateOptionsResult.Fail(exception.Message);
            }
        }
    }
}
