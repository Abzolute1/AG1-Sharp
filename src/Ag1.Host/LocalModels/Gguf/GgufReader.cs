using System.Globalization;

namespace Ag1.Host.LocalModels.Gguf;

/// <summary>
/// Reads the header of a GGUF file (format versions 2 and 3, as llama.cpp's <c>gguf.c</c> writes them) and nothing after it: the
/// weights are never read. The file is untrusted: every count and length is bounded, and a header that does not fit in its file
/// is refused with a reason in words.
/// </summary>
internal static class GgufReader
{
    /// <summary>The most elements of a numeric array that are kept; longer ones are skipped and only their length is kept.</summary>
    public const int MaxKeptArray = 4_096;

    private const uint Magic = 0x46554747; // "GGUF", little-endian.
    private const int MaxKeyBytes = 64 * 1024;
    private const int MaxTextBytes = 16 * 1024 * 1024;
    private const ulong MaxValues = 1 << 16;
    private const ulong MaxTensors = 1 << 20;
    private const ulong MaxArray = 1 << 27;
    private const uint MaxDimensions = 8;
    private const long DefaultAlignment = 32;

    /// <summary>The header of the file at <paramref name="path"/>.</summary>
    /// <exception cref="GgufException">It is not a GGUF file this reader understands.</exception>
    /// <exception cref="IOException">It could not be read.</exception>
    public static GgufHeader Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1, FileOptions.RandomAccess);
        return Read(stream, stream.Length);
    }

    /// <summary>The header of a file of <paramref name="length"/> bytes that <paramref name="stream"/> reads.</summary>
    /// <exception cref="GgufException">It is not a GGUF file this reader understands.</exception>
    public static GgufHeader Read(Stream stream, long length)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var cursor = new GgufCursor(stream, length);
        if (length < 24 || cursor.U32() != Magic)
        {
            throw new GgufException("it is not a GGUF file");
        }

        uint version = cursor.U32();
        if (version is not (2 or 3))
        {
            throw new GgufException(string.Create(CultureInfo.InvariantCulture, $"it is GGUF version {version}; versions 2 and 3 are read"));
        }

        ulong tensorCount = cursor.U64();
        ulong valueCount = cursor.U64();
        if (tensorCount > MaxTensors || valueCount > MaxValues)
        {
            throw new GgufException("its header claims more tensors or values than any model has");
        }

        var values = new Dictionary<string, object>(StringComparer.Ordinal);
        var arrays = new Dictionary<string, long>(StringComparer.Ordinal);
        for (ulong index = 0; index < valueCount; index++)
        {
            string key = cursor.Text(MaxKeyBytes);
            ReadValue(cursor, key, cursor.U32(), values, arrays);
        }

        var described = new List<(string Name, long[] Dimensions, uint Type, long Offset)>((int)tensorCount);
        for (ulong index = 0; index < tensorCount; index++)
        {
            described.Add(ReadTensor(cursor));
        }

        long alignment = values.TryGetValue("general.alignment", out object? aligned) && aligned is long { } given && given > 0 && (given & (given - 1)) == 0 ? given : DefaultAlignment;
        long dataStart = (cursor.Position + alignment - 1) / alignment * alignment;
        return new GgufHeader((int)version, values, arrays, Sized(described, dataStart, length), dataStart);
    }

    /// <summary>Each tensor with its size: the distance to the next tensor's data, and for the last, to the end of the file.</summary>
    private static List<GgufTensor> Sized(List<(string Name, long[] Dimensions, uint Type, long Offset)> described, long dataStart, long length)
    {
        long dataLength = length - dataStart;
        long[] starts = [.. described.Select(static tensor => tensor.Offset).Distinct().Order(), dataLength];
        var tensors = new List<GgufTensor>(described.Count);
        foreach ((string name, long[] dimensions, uint type, long offset) in described)
        {
            if (offset < 0 || offset >= dataLength)
            {
                throw new GgufException($"the data of tensor '{name}' lies past the end of the file");
            }

            int at = Array.BinarySearch(starts, offset);
            tensors.Add(new GgufTensor(name, dimensions, type, offset, starts[at + 1] - offset));
        }

        return tensors;
    }

    private static (string Name, long[] Dimensions, uint Type, long Offset) ReadTensor(GgufCursor cursor)
    {
        string name = cursor.Text(MaxKeyBytes);
        uint count = cursor.U32();
        if (count is 0 or > MaxDimensions)
        {
            throw new GgufException($"tensor '{name}' has {count} dimensions");
        }

        long[] dimensions = new long[count];
        for (int index = 0; index < count; index++)
        {
            ulong dimension = cursor.U64();
            dimensions[index] = dimension is 0 or > long.MaxValue / 2 ? throw new GgufException($"tensor '{name}' has a dimension of {dimension}") : (long)dimension;
        }

        uint type = cursor.U32();
        ulong offset = cursor.U64();
        return (name, dimensions, type, offset > long.MaxValue ? -1 : (long)offset);
    }

    private static void ReadValue(GgufCursor cursor, string key, uint type, Dictionary<string, object> values, Dictionary<string, long> arrays)
    {
        if (type != (uint)GgufType.Array)
        {
            values[key] = Scalar(cursor, (GgufType)type);
            return;
        }

        var element = (GgufType)cursor.U32();
        ulong count = cursor.U64();
        if (count > MaxArray || element == GgufType.Array)
        {
            throw new GgufException($"the array '{key}' is longer or deeper than this reader accepts");
        }

        arrays[key] = (long)count;
        bool numeric = element is not (GgufType.Text or GgufType.Float32 or GgufType.Float64);
        if (numeric && count <= MaxKeptArray)
        {
            long[] kept = new long[count];
            for (int index = 0; index < kept.Length; index++)
            {
                kept[index] = Scalar(cursor, element) switch
                {
                    bool flag => flag ? 1 : 0,
                    object whole => (long)whole,
                };
            }

            values[key] = kept;
            return;
        }

        SkipArray(cursor, element, (long)count);
    }

    private static void SkipArray(GgufCursor cursor, GgufType element, long count)
    {
        if (element == GgufType.Text)
        {
            for (long index = 0; index < count; index++)
            {
                cursor.SkipText();
            }

            return;
        }

        cursor.Skip(count * Width(element));
    }

    private static object Scalar(GgufCursor cursor, GgufType type) => type switch
    {
        GgufType.UInt8 => (long)cursor.U8(),
        GgufType.Int8 => (long)(sbyte)cursor.U8(),
        GgufType.UInt16 => (long)cursor.U16(),
        GgufType.Int16 => (long)(short)cursor.U16(),
        GgufType.UInt32 => (long)cursor.U32(),
        GgufType.Int32 => (long)(int)cursor.U32(),
        GgufType.UInt64 => cursor.U64() is var big && big <= long.MaxValue ? (long)big : long.MaxValue,
        GgufType.Int64 => (long)cursor.U64(),
        GgufType.Float32 => (double)cursor.F32(),
        GgufType.Float64 => cursor.F64(),
        GgufType.Bool => cursor.U8() != 0,
        GgufType.Text => cursor.Text(MaxTextBytes),
        _ => throw new GgufException(string.Create(CultureInfo.InvariantCulture, $"a value has the unknown type {(uint)type}")),
    };

    private static long Width(GgufType type) => type switch
    {
        GgufType.UInt8 or GgufType.Int8 or GgufType.Bool => 1,
        GgufType.UInt16 or GgufType.Int16 => 2,
        GgufType.UInt32 or GgufType.Int32 or GgufType.Float32 => 4,
        GgufType.UInt64 or GgufType.Int64 or GgufType.Float64 => 8,
        _ => throw new GgufException(string.Create(CultureInfo.InvariantCulture, $"an array has elements of the unknown type {(uint)type}")),
    };
}
