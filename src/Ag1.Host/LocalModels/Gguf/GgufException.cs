namespace Ag1.Host.LocalModels.Gguf;

/// <summary>A file that is not a GGUF model this reader understands; the message says why in words, starting in lower case.</summary>
internal sealed class GgufException : Exception
{
    public GgufException()
    {
    }

    public GgufException(string message)
        : base(message)
    {
    }

    public GgufException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
