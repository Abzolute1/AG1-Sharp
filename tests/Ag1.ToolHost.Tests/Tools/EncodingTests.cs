using System.Text;
using System.Text.Json;
using Ag1.Domain.Errors;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.ToolHost.Tests.Support;
using Ag1.Tools.Data;
using Ag1.Tools.Text;

namespace Ag1.ToolHost.Tests.Tools;

/// <summary>
/// Audit T7: <c>read</c> and <c>grep</c> decode UTF-16 by its byte order mark and name the encoding; <c>edit</c> and
/// <c>write</c> keep a file's encoding, byte order mark and line endings; a file in a legacy code page is never
/// converted by <c>edit</c> behind the model's back.
/// </summary>
public sealed class EncodingTests : IDisposable
{
    private readonly ToolBench _bench = new();

    public static TheoryData<string> Encodings => ["utf-16le", "utf-16be", "utf-8-bom"];

    public void Dispose() => _bench.Dispose();

    [Theory]
    [MemberData(nameof(Encodings))]
    public async Task Read_and_grep_decode_UTF_16_and_a_byte_order_mark_and_read_names_the_encoding(string name)
    {
        (byte[] content, string expectedName) = Encode(name, "first line\r\nsécond — needle\r\nthird 🙂\r\n");
        _bench.Put("out.txt", content);

        ToolRun read = await _bench.RunAsync("read", """{"path":"out.txt"}""");
        ToolRun grep = await _bench.RunAsync("grep", """{"pattern":"needle|🙂"}""");

        ReadData data = read.Data<ReadData>();
        Assert.Equal(("     1\tfirst line\n     2\tsécond — needle\n     3\tthird 🙂\n", 3, expectedName), (data.Text, data.TotalLines, data.Encoding));
        Assert.Equal(ExpectedDigest.Hex(Sha256Digest.Compute(content)), data.Sha256);
        Assert.Contains($"encoding: {expectedName}; write and edit keep it\n", read.Text, StringComparison.Ordinal);
        Assert.Equal([(2, "sécond — needle"), (3, "third 🙂")], grep.Data<GrepData>().Matches.Select(static match => (match.Line, match.Text)));
    }

    [Fact]
    public async Task Read_decodes_UTF_16_across_its_64_KiB_buffers()
    {
        string text = string.Concat(Enumerable.Range(0, 20_000).Select(static n => $"ligne {n} é\n"));
        (byte[] content, _) = Encode("utf-16le", text);
        _bench.Put("big.txt", content);

        ToolRun read = await _bench.RunAsync("read", """{"path":"big.txt","offset":19999,"limit":2}""");

        Assert.Equal((" 19999\tligne 19998 é\n 20000\tligne 19999 é\n", 20_000), (read.Data<ReadData>().Text, read.Data<ReadData>().TotalLines));
    }

    [Fact]
    public async Task Read_says_when_a_file_is_not_UTF_8_and_shows_it_with_replacement_characters()
    {
        _bench.Put("legacy.txt", [0x63, 0x61, 0x66, 0xE9, 0x0A]);
        _bench.Put("split.txt", [.. Enumerable.Repeat((byte)'a', (64 * 1024) - 1), 0xC3, 0xA9, 0x0A]);

        ToolRun legacy = await _bench.RunAsync("read", """{"path":"legacy.txt"}""");
        ToolRun split = await _bench.RunAsync("read", """{"path":"split.txt"}""");

        Assert.Equal(("     1\tcaf�\n", ReadData.NotUtf8), (legacy.Data<ReadData>().Text, legacy.Data<ReadData>().Encoding));
        Assert.Contains("encoding: not UTF-8", legacy.Text, StringComparison.Ordinal);
        // A character split between two reads is still UTF-8.
        Assert.Equal("utf-8", split.Data<ReadData>().Encoding);
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public async Task Edit_keeps_the_encoding_the_byte_order_mark_and_each_lines_ending(string name)
    {
        (byte[] content, _) = Encode(name, "keep\r\nold one\nold two\r\nend\n");
        _bench.Put("f.txt", content);

        ToolRun run = await _bench.RunAsync("edit", Edit("f.txt", content, "old one\nold two", "new one\nnew two"));

        Assert.Equal(ToolStatus.Succeeded, run.Status);
        (byte[] expected, _) = Encode(name, "keep\r\nnew one\nnew two\r\nend\n");
        Assert.Equal(expected, _bench.Bytes("f.txt"));
        Assert.Equal(Sha256Digest.Compute(expected), run.Receipt.Target!.After);
    }

    [Fact]
    public async Task Edit_refuses_a_file_in_a_legacy_code_page_and_names_what_to_do_instead()
    {
        byte[] legacy = [0x63, 0x61, 0x66, 0xE9, 0x0A];
        _bench.Put("legacy.txt", legacy);

        ToolRun run = await _bench.RunAsync("edit", Edit("legacy.txt", legacy, "caf", "tea"));

        Assert.Equal((ToolStatus.Failed, ErrorCodes.FileNotText.Value), (run.Status, run.ErrorCode));
        Assert.Contains("is not well-formed utf-8 (perhaps a legacy code page such as Windows-1252)", run.Text, StringComparison.Ordinal);
        Assert.Contains("Replace the file whole with write", run.Text, StringComparison.Ordinal);
        Assert.Equal(legacy, _bench.Bytes("legacy.txt"));
    }

    [Theory]
    [MemberData(nameof(Encodings))]
    public async Task Write_keeps_an_existing_files_encoding_and_uniform_line_endings(string name)
    {
        (byte[] content, string expectedName) = Encode(name, "a\r\nb\r\n");
        _bench.Put("w.txt", content);

        ToolRun run = await _bench.RunAsync("write", Write("w.txt", content, "x\ny\n"));

        (byte[] expected, _) = Encode(name, "x\r\ny\r\n");
        Assert.Equal(expected, _bench.Bytes("w.txt"));
        Assert.Equal((expectedName, true), (run.Data<WriteData>().Encoding, run.Data<WriteData>().WindowsLineEndings));
        Assert.StartsWith($"wrote w.txt: {expected.Length} bytes, {expectedName} kept, CRLF line endings kept\n", run.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Write_takes_line_endings_as_given_when_the_file_mixes_them_and_makes_a_legacy_file_UTF_8_saying_so()
    {
        _bench.Put("mixed.txt", "a\r\nb\n"u8.ToArray());
        _bench.Put("unix.txt", "a\nb\n"u8.ToArray());
        byte[] legacy = [0x63, 0x61, 0x66, 0xE9, 0x0A];
        _bench.Put("legacy.txt", legacy);

        _ = await _bench.RunAsync("write", Write("mixed.txt", "a\r\nb\n"u8.ToArray(), "x\r\ny\n"));
        _ = await _bench.RunAsync("write", Write("unix.txt", "a\nb\n"u8.ToArray(), "x\r\ny\r\n"));
        ToolRun converted = await _bench.RunAsync("write", Write("legacy.txt", legacy, "café\n"));

        Assert.Equal("x\r\ny\n"u8.ToArray(), _bench.Bytes("mixed.txt"));
        Assert.Equal("x\ny\n"u8.ToArray(), _bench.Bytes("unix.txt"));
        Assert.Equal("café\n"u8.ToArray(), _bench.Bytes("legacy.txt"));
        Assert.Contains("now UTF-8 (it was not UTF-8 or UTF-16 text)", converted.Text, StringComparison.Ordinal);
    }

    private static (byte[] Content, string Name) Encode(string name, string text) => name switch
    {
        "utf-16le" => ([0xFF, 0xFE, .. Encoding.Unicode.GetBytes(text)], "utf-16le with BOM"),
        "utf-16be" => ([0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes(text)], "utf-16be with BOM"),
        _ => ([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(text)], "utf-8 with BOM"),
    };

    private static string Hex(byte[] content) => ExpectedDigest.Hex(Sha256Digest.Compute(content));

    private static string Edit(string path, byte[] content, string oldText, string newText) =>
        $"{{\"path\":\"{path}\",\"expectedSha256\":\"{Hex(content)}\",\"edits\":[{{\"oldText\":{Quote(oldText)},\"newText\":{Quote(newText)}}}]}}";

    private static string Write(string path, byte[] content, string newContent) =>
        $"{{\"path\":\"{path}\",\"expectedSha256\":\"{Hex(content)}\",\"content\":{Quote(newContent)}}}";

    private static string Quote(string text) => JsonSerializer.Serialize(text, StringJson.Default.String);
}
