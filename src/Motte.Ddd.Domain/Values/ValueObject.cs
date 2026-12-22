namespace Motte.Domain.Values;

/// <summary>
/// Base class for value objects compared by their atomic values rather than by identity.
/// </summary>
public abstract class ValueObject
{
    /// <summary>Returns the primitive or nested value objects that make up this value.</summary>
    protected abstract IEnumerable<object?> GetAtomicValues();

    /// <summary>Compares this value with another value object of the same type.</summary>
    /// <param name="obj">Candidate value object.</param>
    /// <returns><see langword="true"/> when the types and atomic values match.</returns>
    public bool ValueEquals(object? obj)
    {
        if (obj is null || obj.GetType() != GetType())
        {
            return false;
        }

        var other = (ValueObject)obj;
        using var thisValues = GetAtomicValues().GetEnumerator();
        using var otherValues = other.GetAtomicValues().GetEnumerator();
        var thisMoveNext = thisValues.MoveNext();
        var otherMoveNext = otherValues.MoveNext();
        while (thisMoveNext && otherMoveNext)
        {
            var left = thisValues.Current;
            var right = otherValues.Current;
            if (left is null ^ right is null)
            {
                return false;
            }

            if (left is ValueObject leftValue && right is ValueObject rightValue)
            {
                if (!leftValue.ValueEquals(rightValue))
                {
                    return false;
                }
            }
            else if (left is not null && !left.Equals(right))
            {
                return false;
            }

            thisMoveNext = thisValues.MoveNext();
            otherMoveNext = otherValues.MoveNext();
            if (thisMoveNext != otherMoveNext)
            {
                return false;
            }
        }

        return !thisMoveNext && !otherMoveNext;
    }
}
