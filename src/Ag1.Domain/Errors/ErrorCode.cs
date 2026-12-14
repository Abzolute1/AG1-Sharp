namespace Ag1.Domain.Errors;

/// <summary>A stable error identifier of the form <c>AG1-&lt;AREA&gt;-&lt;nnn&gt;</c> together with its class.</summary>
public readonly record struct ErrorCode
{
    private const string Scheme = "AG1-";
    private readonly string? _value;

    /// <summary>Creates a code after checking its shape.</summary>
    /// <exception cref="ArgumentException">The text is not <c>AG1-&lt;AREA&gt;-&lt;nnn&gt;</c>.</exception>
    public ErrorCode(string value, ErrorClass errorClass)
    {
        if (!IsWellFormed(value))
        {
            throw new ArgumentException("An error code has the form AG1-<AREA>-<nnn>.", nameof(value));
        }

        _value = value;
        Class = errorClass;
    }

    /// <summary>The identifier text.</summary>
    public string Value => _value ?? ErrorCodes.Unspecified.Value;

    /// <summary>The handling class.</summary>
    public ErrorClass Class { get; }

    /// <inheritdoc />
    public override string ToString() => Value;

    /// <summary>Whether <paramref name="value"/> has the form <c>AG1-&lt;AREA&gt;-&lt;nnn&gt;</c>.</summary>
    public static bool IsWellFormed(string? value)
    {
        if (value is null || !value.StartsWith(Scheme, StringComparison.Ordinal))
        {
            return false;
        }

        ReadOnlySpan<char> rest = value.AsSpan(Scheme.Length);
        int dash = rest.IndexOf('-');
        if (dash is < 2 or > 4 || rest.Length != dash + 4)
        {
            return false;
        }

        foreach (char c in rest[..dash])
        {
            if (c is < 'A' or > 'Z')
            {
                return false;
            }
        }

        foreach (char c in rest[(dash + 1)..])
        {
            if (c is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }
}
