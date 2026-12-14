using System.Text;
using Ag1.Kernel.Context.Compiler;

namespace Ag1.Kernel.Tests.Context;

/// <summary>
/// A kept command output is shaped as it streams past, never held whole (2026-12-11), and its words are those the whole text is given.
/// Measured over seeded texts of every shape a log takes: no line, one huge line, many lines, long lines, characters of two to four
/// bytes, carriage returns, failure words anywhere, and reads that split characters and words at any byte.
/// </summary>
public sealed class ShapedStreamTests
{
    private static readonly string[] Pieces = ["ok", "line", "äöü", "€", "😀", "Error", "FAIL", "traceback", "warning", " ", "\r", "x", "not found", "assert", "\u001b[31m", "\0", "\r\r"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<int> Seeds => [.. Enumerable.Range(1, 60)];

    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task The_streamed_form_is_word_for_word_the_form_of_the_whole_text(int seed)
    {
        var random = new Testing.SeededRandomSource((ulong)seed);
        string text = Text(random);
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        foreach (string tool in (string[])["shell", "check", "job"])
        {
            var source = new StubSource("art_0123", tool, Text: null, bytes.Length, "00");

            string whole = ShapedText.For(source with { Text = Encoding.UTF8.GetString(bytes) });
            string streamed;
            using (var trickling = new TricklingStream(bytes, random))
            {
                streamed = await ShapedStream.ForAsync(source, trickling, Ct);
            }

            Assert.Equal(whole, streamed);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("\n")]
    [InlineData("one")]
    [InlineData("one\n")]
    [InlineData("one\ntwo")]
    [InlineData("one\ntwo\n")]
    [InlineData("one\ntwo\nthree")]
    [InlineData("\n\n\n\n")]
    public async Task Short_texts_are_counted_as_a_read_by_lines_counts_them(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        var source = new StubSource("art_0123", "shell", Text: null, bytes.Length, "00");

        Assert.Equal(ShapedText.For(source with { Text = text }), await ShapedStream.ForAsync(source, new MemoryStream(bytes), Ct));
    }

    private static string Text(Testing.SeededRandomSource random)
    {
        var text = new StringBuilder();
        int shape = random.NextInt(4);
        if (shape == 0)
        {
            // One or two lines, up to some 600,000 characters.
            int units = random.NextInt(0, 300_000);
            while (text.Length < units)
            {
                text.Append(Pieces[random.NextInt(Pieces.Length)]);
            }

            return text.Append(random.NextInt(3) switch { 0 => "\n", 1 => "\nsecond line " + new string('y', random.NextInt(5_000)), _ => string.Empty }).ToString();
        }

        int lines = shape == 1 ? random.NextInt(3, 80) : random.NextInt(80, 4_000);
        for (int line = 0; line < lines; line++)
        {
            int pieces = random.NextInt(20) == 0 ? random.NextInt(500, 3_000) : random.NextInt(0, 30);
            for (int piece = 0; piece < pieces; piece++)
            {
                text.Append(Pieces[random.NextInt(Pieces.Length)]);
            }

            if (line < lines - 1 || random.NextInt(2) == 0)
            {
                text.Append('\n');
            }
        }

        return text.ToString();
    }

    /// <summary>A stream that gives its bytes in reads of one to a few thousand bytes, splitting characters and words anywhere.</summary>
    private sealed class TricklingStream(byte[] bytes, Testing.SeededRandomSource random) : Stream
    {
        private int _at;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => bytes.Length;

        public override long Position { get => _at; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            int size = Math.Min(Math.Min(count, bytes.Length - _at), random.NextInt(2) == 0 ? random.NextInt(1, 8) : random.NextInt(1, 5_000));
            Array.Copy(bytes, _at, buffer, offset, size);
            _at += size;
            return size;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
