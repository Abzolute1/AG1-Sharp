namespace Ag1.Domain.Errors;

/// <summary>A model provider failed, or what it sent is not a well-formed response (design spec P3.4 contract 5).</summary>
public sealed class ProviderException : Ag1Exception
{
    /// <summary>Creates the exception with the code <see cref="ErrorCodes.ProviderStreamIncomplete"/>.</summary>
    public ProviderException()
        : base(ErrorCodes.ProviderStreamIncomplete, "The model's response ended without a stop event.")
    {
    }

    /// <summary>Creates the exception with the code <see cref="ErrorCodes.ProviderStreamIncomplete"/>.</summary>
    public ProviderException(string message)
        : base(ErrorCodes.ProviderStreamIncomplete, message)
    {
    }

    /// <summary>Creates the exception with the code <see cref="ErrorCodes.ProviderStreamIncomplete"/>.</summary>
    public ProviderException(string message, Exception innerException)
        : base(ErrorCodes.ProviderStreamIncomplete, message, innerException)
    {
    }

    /// <summary>Creates the exception with <paramref name="code"/>.</summary>
    public ProviderException(ErrorCode code, string message)
        : base(code, message)
    {
    }

    /// <summary>Creates the exception with <paramref name="code"/>.</summary>
    public ProviderException(ErrorCode code, string message, Exception innerException)
        : base(code, message, innerException)
    {
    }
}
