using System.Security.Cryptography;
using Ag1.Domain.Authority;

namespace Ag1.AnalyzerCanary;

// This project must NOT compile. The gate (step G4) builds it and requires every diagnostic named below, which
// proves that each analyzer package is loaded and reporting. Do not fix these lines.

/// <summary>AG1001: a single-use type that is a struct.</summary>
[SingleUse]
public struct CopyableAuthority
{
}

/// <summary>A well-formed single-use type for the flow rules below.</summary>
[SingleUse]
public sealed class Pass
{
    private Pass()
    {
    }

    public static Pass Issue() => new();

    [Consumes]
    public void Use()
    {
    }
}

/// <summary>AG1005: a secret whose ToString reveals it.</summary>
[Secret]
public sealed class LeakySecret
{
    private readonly string _value = "value";

    public override string ToString() => _value;
}

public sealed class Violations
{
    private Pass? _stored;

    /// <summary>AG1002: a single-use value stored in a field.</summary>
    public void Store(Pass pass) => _stored = pass;

    /// <summary>AG1003: a single-use value read after it was consumed.</summary>
    public static void UseTwice(Pass pass)
    {
        pass.Use();
        pass.Use();
    }

    /// <summary>AG1004: a single-use value given a second name.</summary>
    public static void Alias(Pass pass)
    {
        Pass copy = pass;
        copy.Use();
    }

    /// <summary>MA0002: a string-keyed dictionary without a comparer.</summary>
    public static Dictionary<string, int> NoComparer() => new();

    /// <summary>RCS1075: an empty catch of System.Exception.</summary>
    public static void SwallowEverything()
    {
        try
        {
            NoComparer();
        }
        catch (Exception)
        {
        }
    }

    /// <summary>SCS0005 and RS0030: a non-cryptographic random number generator, which is also a banned symbol.</summary>
    public static int WeakRandom() => new Random().Next();

    /// <summary>AG1006: a blocking wait on a task outside a Main method.</summary>
    public static int BlockOn(Task<int> task) => task.Result;

    /// <summary>CA5351: a broken hash algorithm.</summary>
    public static byte[] BrokenHash(byte[] data) => MD5.HashData(data);
}