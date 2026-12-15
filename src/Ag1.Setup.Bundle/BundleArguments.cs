namespace Ag1.Setup.Bundle;

/// <summary>
/// The command line of <c>AG1Sharp-Setup.exe</c>: either <c>--extract-to &lt;folder&gt;</c> alone (unpack there, start nothing, open no
/// window), or anything else, which is handed on to <c>ag1s-setup.exe</c> unchanged.
/// </summary>
internal sealed record BundleArguments(string? ExtractTo, IReadOnlyList<string> PassThrough, string? Error)
{
    /// <summary>The switch of the headless mode.</summary>
    public const string ExtractSwitch = "--extract-to";

    public static BundleArguments Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        bool names = args.Any(static arg => string.Equals(arg, ExtractSwitch, StringComparison.OrdinalIgnoreCase));
        if (!names)
        {
            return new BundleArguments(null, args, null);
        }

        return args.Count == 2 && string.Equals(args[0], ExtractSwitch, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(args[1])
            ? new BundleArguments(args[1], [], null)
            : new BundleArguments(null, [], $"{ExtractSwitch} takes one folder and nothing else: AG1Sharp-Setup.exe {ExtractSwitch} <folder>");
    }
}
