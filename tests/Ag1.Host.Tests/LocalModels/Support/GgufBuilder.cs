using System.Buffers.Binary;
using System.Text;

namespace Ag1.Host.Tests.LocalModels.Support;

/// <summary>Writes small GGUF files by hand, as llama.cpp's <c>gguf.c</c> lays them out, for the reader and the library to read.</summary>
internal sealed class GgufBuilder
{
    private readonly List<(string Key, uint Type, Action<BinaryWriter> Write)> _values = [];
    private readonly List<(string Name, long[] Dimensions, uint Type, int Bytes)> _tensors = [];
    private uint _version = 3;
    private byte[]? _tail;

    /// <summary>A model of architecture <paramref name="architecture"/> with the keys every model has.</summary>
    public static GgufBuilder Model(string architecture, string name, int layers, int context = 4_096) =>
        new GgufBuilder()
            .Text("general.architecture", architecture)
            .Text("general.name", name)
            .U32(architecture + ".block_count", (uint)layers)
            .U32(architecture + ".context_length", (uint)context)
            .U32(architecture + ".embedding_length", 64)
            .U32(architecture + ".attention.head_count", 8)
            .U32(architecture + ".attention.head_count_kv", 2)
            .U32("general.file_type", 15);

    public GgufBuilder Version(uint version)
    {
        _version = version;
        return this;
    }

    public GgufBuilder Text(string key, string value) => Add(key, 8, writer => WriteText(writer, value));

    public GgufBuilder U32(string key, uint value) => Add(key, 4, writer => writer.Write(value));

    public GgufBuilder F32(string key, float value) => Add(key, 6, writer => writer.Write(value));

    /// <summary>An array of <paramref name="count"/> strings, as a tokenizer's vocabulary is.</summary>
    public GgufBuilder Strings(string key, int count) => Add(key, 9, writer =>
    {
        writer.Write(8u);
        writer.Write((ulong)count);
        for (int index = 0; index < count; index++)
        {
            WriteText(writer, "token" + index.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    });

    /// <summary>An array of 32-bit values.</summary>
    public GgufBuilder Numbers(string key, params uint[] values) => Add(key, 9, writer =>
    {
        writer.Write(4u);
        writer.Write((ulong)values.Length);
        foreach (uint value in values)
        {
            writer.Write(value);
        }
    });

    /// <summary>A tensor whose data takes <paramref name="bytes"/> bytes.</summary>
    public GgufBuilder Tensor(string name, long[] dimensions, int bytes, uint type = 12)
    {
        _tensors.Add((name, dimensions, type, bytes));
        return this;
    }

    /// <summary>Each of <paramref name="layers"/> layers with an attention tensor of <paramref name="bytes"/>, and experts of <paramref name="experts"/>.</summary>
    public GgufBuilder Layers(int layers, int bytes, int experts = 0)
    {
        for (int layer = 0; layer < layers; layer++)
        {
            Tensor($"blk.{layer}.attn_q.weight", [64, 64], bytes);
            if (experts > 0)
            {
                Tensor($"blk.{layer}.ffn_up_exps.weight", [64, 32, 4], experts);
            }
        }

        return this;
    }

    /// <summary>Bytes after the data, so that two files of the same header differ at their end.</summary>
    public GgufBuilder Tail(byte[] tail)
    {
        _tail = tail;
        return this;
    }

    public byte[] Build()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        writer.Write(0x46554747u);
        writer.Write(_version);
        writer.Write((ulong)_tensors.Count);
        writer.Write((ulong)_values.Count);
        foreach ((string key, uint type, Action<BinaryWriter> write) in _values)
        {
            WriteText(writer, key);
            writer.Write(type);
            write(writer);
        }

        long offset = 0;
        foreach ((string name, long[] dimensions, uint type, int bytes) in _tensors)
        {
            WriteText(writer, name);
            writer.Write((uint)dimensions.Length);
            foreach (long dimension in dimensions)
            {
                writer.Write((ulong)dimension);
            }

            writer.Write(type);
            writer.Write((ulong)offset);
            offset += Align(bytes);
        }

        writer.Write(new byte[Align(stream.Position) - stream.Position]);
        foreach ((_, _, _, int bytes) in _tensors)
        {
            writer.Write(new byte[Align(bytes)]);
        }

        writer.Write(_tail ?? []);
        writer.Flush();
        return stream.ToArray();
    }

    public string Write(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Build());
        return path;
    }

    private static long Align(long value) => (value + 31) / 32 * 32;

    private static void WriteText(BinaryWriter writer, string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        writer.Write((ulong)bytes.Length);
        writer.Write(bytes);
    }

    private GgufBuilder Add(string key, uint type, Action<BinaryWriter> write)
    {
        _values.Add((key, type, write));
        return this;
    }

    /// <summary>Overwrites the 64-bit value at <paramref name="offset"/> of <paramref name="file"/>.</summary>
    public static void Patch(byte[] file, int offset, ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(offset), value);
}
