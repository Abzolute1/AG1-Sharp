using System.Globalization;
using System.Text;
using Ag1.Contracts.Events;
using Ag1.Domain.Ids;
using Ag1.Domain.Ports;
using Ag1.Domain.Primitives;
using Ag1.Domain.Tools;
using Ag1.Kernel.Context.Compiler;
using Ag1.Kernel.Execution;
using Ag1.Kernel.Sessions;
using Ag1.Kernel.Tests.Support;
using Ag1.Testing.Models;
using static Ag1.Kernel.Tests.Executor.KeptOutputTests;
using static Ag1.Kernel.Tests.Support.CheckBench;

namespace Ag1.Kernel.Tests.Executor;

/// <summary>
/// The outputs a line-based head and tail gets wrong (2026-12-11): one line of a mebibyte, a progress bar that only writes carriage
/// returns, thousands of empty lines, control characters, escape sequences, bytes that are not UTF-8, UTF-16, an output at the limit,
/// and a disk that is full when the output is stored. What the model is shown is bounded by bytes and by lines in each.
/// </summary>
public sealed class KeptOutputEdgeTests
{
    private const char Mark = OutputText.Mark;

    // A result's text in its envelope: at most a result's budget in bytes, and the lines a shaped form has.
    private const int MostLines = 110;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>What the model was shown: within the bytes of a result's budget and a shaped form's lines, and no control character.</summary>
    private static string Bounded(string content)
    {
        Assert.InRange(Encoding.UTF8.GetByteCount(content), 1, ToolResult.DefaultBudgetBytes);
        Assert.InRange(content.Count(static one => one == '\n'), 1, MostLines);
        Assert.DoesNotContain(content, static one => (one < ' ' && one is not ('\n' or '\t' or '\r')) || one == '\u007F');
        Assert.DoesNotContain('\r', content.Replace("\r\n", "\n", StringComparison.Ordinal));
        return content;
    }

    /// <summary>The result the model was shown for a command that wrote <paramref name="output"/>.</summary>
    private static async Task<(string Told, KernelBench Bench, SessionId Session)> RunAsync(byte[] output, string? end = null)
    {
        var model = new ReactiveModel(_ => Call("shell", Shell), _ => ModelScript.Say("Done."));
        KernelBench bench = await BenchAsync(model, output);
        Writes(bench, output, end: end);
        SessionActor session = await bench.StartSessionAsync();
        await session.PromptAsync("Run it.", Ct);
        return (model.Requests[1].ToolResults()[^1].Content, bench, session.SessionId);
    }

    [Fact]
    public async Task One_line_of_a_mebibyte_with_no_line_break_is_shown_by_its_start_and_its_end()
    {
        var json = new StringBuilder("[");
        for (int item = 0; json.Length < 1024 * 1024; item++)
        {
            json.Append(CultureInfo.InvariantCulture, $"{{\"id\":{item},\"name\":\"item {item}\"}},");
        }

        string text = json.Append("{\"id\":-1,\"name\":\"the last\"}]").ToString();
        (string told, KernelBench bench, _) = await RunAsync(Encoding.UTF8.GetBytes(text));
        await using (bench)
        {
            Bounded(told);
            Assert.Contains($"size: {text.Length} bytes in 1 lines\nstart:\n[{{\"id\":0,\"name\":\"item 0\"}}", told, StringComparison.Ordinal);
            Assert.Contains("{\"id\":-1,\"name\":\"the last\"}]\nTo read any part", told, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_progress_bar_that_only_writes_carriage_returns_shows_its_last_state()
    {
        string bar = string.Concat(Enumerable.Range(0, 3_001).Select(static part => string.Create(CultureInfo.InvariantCulture, $"\rdownloading part {part:D4} of 3000")));
        (string told, KernelBench bench, _) = await RunAsync(Encoding.UTF8.GetBytes(bar));
        await using (bench)
        {
            Bounded(told);
            Assert.Contains("\nend:\ndownloading part 3000 of 3000\n", told, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_line_a_progress_bar_wrote_over_among_many_shows_what_a_terminal_shows_last()
    {
        string log = string.Concat(Enumerable.Range(1, 3_000).Select(static line => string.Create(CultureInfo.InvariantCulture, $"step {line:D4} done\n")))
            + string.Concat(Enumerable.Range(0, 101).Select(static percent => string.Create(CultureInfo.InvariantCulture, $"fetch {percent}%\r"))) + "fetch complete\n";
        (string told, KernelBench bench, _) = await RunAsync(Encoding.UTF8.GetBytes(log));
        await using (bench)
        {
            Bounded(told);
            Assert.Contains("\n3001| fetch complete\n", told, StringComparison.Ordinal);
            Assert.DoesNotContain("fetch 0%", told, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(7_000)]
    [InlineData(30_000)]
    public async Task Thousands_of_empty_lines_are_shown_in_the_lines_of_a_shaped_form(int lines)
    {
        (string told, KernelBench bench, SessionId session) = await RunAsync(Encoding.UTF8.GetBytes(new string('\n', lines)));
        await using (bench)
        {
            // 7,000 bytes fit a result, but not its lines (ArrivalRule.MostLines); 30,000 are kept whole.
            Bounded(told);
            Assert.Contains(ShapedText.Header, told, StringComparison.Ordinal);
            Assert.Equal(lines > 24_064, (await bench.EventsAsync(session)).OfType<ArtifactRecorded>().Any(static one => one.Kind == ArtifactKind.Output));
        }
    }

    [Fact]
    public async Task Escape_sequences_NUL_bytes_and_bytes_that_are_not_UTF8_are_shown_cleaned_and_kept_as_written()
    {
        // Each line: a progress state written over, a coloured word, NUL bytes, and two bytes that are not UTF-8.
        var bytes = new List<byte>();
        for (int line = 1; line <= 6_000; line++)
        {
            bytes.AddRange(Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture, $"working 10%\r\u001b[32mok\u001b[0m test_{line:D5}\0\0 done")));
            bytes.AddRange([0xFF, 0xFE, (byte)'\r', (byte)'\n']);
        }

        byte[] output = [.. bytes];
        (string told, KernelBench bench, SessionId session) = await RunAsync(output);
        await using (bench)
        {
            Bounded(told);
            Assert.Contains($"\n1| ok test_00001{Mark} done{Mark}{Mark}\n", told, StringComparison.Ordinal);
            Assert.Contains($"\n6000| ok test_06000{Mark} done{Mark}{Mark}\n", told, StringComparison.Ordinal);

            // The artifact holds every byte as the command wrote it.
            ArtifactRecorded kept = (await bench.EventsAsync(session)).OfType<ArtifactRecorded>().Single(static one => one.Kind == ArtifactKind.Output);
            Assert.Equal(output, await ReceiptStore.ReadAsync(bench.Writer.Blobs, kept.Sha256, Ct));
        }
    }

    [Fact]
    public async Task A_short_output_with_escape_sequences_and_NUL_bytes_is_shown_cleaned_whole()
    {
        byte[] output = Encoding.UTF8.GetBytes("\u001b]0;title\u0007\u001b[1;32mPASSED\u001b[0m\0\0\0 all 3\r\n");
        (string told, KernelBench bench, _) = await RunAsync(output);
        await using (bench)
        {
            Bounded(told);
            Assert.EndsWith($"\nPASSED{Mark} all 3\r\n", Inner(told), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task An_output_a_program_wrote_in_UTF16_is_shown_read_and_searched_as_its_text()
    {
        // As wsl --list and cmd /u write: UTF-16 little endian, with no byte order mark.
        string text = string.Concat(Enumerable.Range(1, 4_000).Select(static line => string.Create(CultureInfo.InvariantCulture, $"distribution {line:D4}{(line == 3333 ? " needle-3333" : string.Empty)}\n")));
        byte[] output = Encoding.Unicode.GetBytes(text);
        string? id = null;
        var model = new ReactiveModel(
            _ => Call("shell", Shell),
            requests =>
            {
                id = Kept(requests[^1].ToolResults()[^1].Content);
                return Call("artifact", "{\"op\":\"search\",\"id\":\"" + id + "\",\"query\":\"needle-3333\"}");
            },
            _ => Call("artifact", "{\"op\":\"read\",\"id\":\"" + id + "\",\"lines\":\"2000-2001\"}"),
            _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model, output);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("List them.", Ct);

        string told = Bounded(model.Requests[1].ToolResults()[^1].Content);
        Assert.Contains($"size: {output.Length} bytes in 4000 lines\n", told, StringComparison.Ordinal);
        Assert.Contains("\n1| distribution 0001\n", told, StringComparison.Ordinal);
        Assert.Contains("\n4000| distribution 4000\n", told, StringComparison.Ordinal);
        Assert.Contains("distribution 3333 needle-3333", model.Requests[2].ToolResults()[^1].Content, StringComparison.Ordinal);
        Assert.Contains("2000| distribution 2000", model.Requests[3].ToolResults()[^1].Content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(24_063, false)]
    [InlineData(24_064, false)]
    [InlineData(24_065, true)]
    public async Task An_output_at_the_limit_is_shown_in_its_result_and_one_byte_over_it_is_kept(int size, bool kept)
    {
        var text = new StringBuilder();
        for (int line = 1; text.Length < size - 200; line++)
        {
            text.Append(CultureInfo.InvariantCulture, $"line {line:D5} of the output\n");
        }

        int padding = size - text.Length - "the last line \n".Length;
        text.Append("the last line ").Append('x', padding).Append('\n');
        Assert.Equal(size, text.Length);
        (string told, KernelBench bench, SessionId session) = await RunAsync(Encoding.UTF8.GetBytes(text.ToString()));
        await using (bench)
        {
            Bounded(told);
            Assert.Equal(kept, told.Contains(KeptOutputWords.Ending, StringComparison.Ordinal));
            Assert.Equal(kept, (await bench.EventsAsync(session)).OfType<ArtifactRecorded>().Any(static one => one.Kind == ArtifactKind.Output));
            Assert.Contains("| the last line xxx", told, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_disk_too_full_for_the_output_keeps_the_exit_code_and_the_end_and_says_the_whole_could_not_be_kept()
    {
        byte[] log = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Range(1, 7_000).Select(static line => string.Create(CultureInfo.InvariantCulture, $"line {line:D5} of the test log, nothing to see here at all\n"))) + "Total tests: 9; passed: 8; failed: 1\n");
        var model = new ReactiveModel(_ => Call("shell", Shell), _ => ModelScript.Say("Done."));
        await using KernelBench bench = await BenchAsync(model, log);
        bench.WrapBlobs = static blobs => new FullDisk(blobs, room: 128 * 1024);
        SessionActor session = await bench.StartSessionAsync();

        await session.PromptAsync("Run the tests.", Ct);

        // The command settled with its exit code; its end is shown, with the one sentence that the whole could not be kept.
        string told = Bounded(model.Requests[1].ToolResults()[^1].Content);
        Assert.True(model.Requests[1].ToolResults()[^1].IsError);
        Assert.Contains("exit code: 3\n", told, StringComparison.Ordinal);
        Assert.Contains($"; {KeptOutputWords.Lost}\n", told, StringComparison.Ordinal);
        Assert.Contains("Total tests: 9; passed: 8; failed: 1", told, StringComparison.Ordinal);
        IReadOnlyList<EventPayload> events = await bench.EventsAsync(session.SessionId);
        Assert.Single(events.OfType<OpSucceeded>());
        Assert.DoesNotContain(events, static one => one is ArtifactRecorded { Kind: ArtifactKind.Output } or OpInterrupted);
        Assert.True(bench.Journal.Verify().IsValid);

        // The same words after a restart.
        await bench.CrashAndRestartAsync();
        var after = new ReactiveModel(_ => ModelScript.Say("I saw it."));
        bench.ModelOverride = after;
        SessionActor reopened = await bench.OpenSessionAsync(session.SessionId);
        await reopened.ResumeAsync(Ct);
        await reopened.PromptAsync("What happened?", Ct);
        Assert.Equal(model.Requests[1].ToolResults()[^1].Content, after.Requests[0].ToolResults().Single().Content);
    }

    [Fact]
    public async Task A_key_is_removed_before_inline_display_and_before_any_copy_of_the_command_output_is_stored()
    {
        const string Key = "sk-ant-api03-ABCDEFGHIJKLMNOPQRSTUV";
        string line = $"token in use: {Key}\n";
        (string small, KernelBench first, _) = await RunAsync(Encoding.UTF8.GetBytes(line));
        await using (first)
        {
            Assert.EndsWith("\ntoken in use: [redacted]\n", Inner(small), StringComparison.Ordinal);
            Assert.False(await first.Writer.Blobs.ExistsAsync(Sha256Digest.Compute(Encoding.UTF8.GetBytes(line)), Ct));
        }

        byte[] log = Encoding.UTF8.GetBytes(line + string.Concat(Enumerable.Range(1, 3_000).Select(static one => string.Create(CultureInfo.InvariantCulture, $"line {one:D5} of the log\n"))));
        (string told, KernelBench bench, SessionId session) = await RunAsync(log);
        await using (bench)
        {
            Assert.Contains("\n1| token in use: [redacted]\n", told, StringComparison.Ordinal);
            Assert.DoesNotContain(Key, told, StringComparison.Ordinal);
            ArtifactRecorded kept = (await bench.EventsAsync(session)).OfType<ArtifactRecorded>().Single(static one => one.Kind == ArtifactKind.Output);
            Assert.False(await bench.Writer.Blobs.ExistsAsync(Sha256Digest.Compute(log), Ct));
            Assert.Equal(Encoding.UTF8.GetString(log).Replace(Key, "[redacted]", StringComparison.Ordinal),
                Encoding.UTF8.GetString(await ReceiptStore.ReadAsync(bench.Writer.Blobs, kept.Sha256, Ct)));
            Assert.True(bench.Journal.Verify().IsValid);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_key_split_across_output_chunks_is_masked_in_the_receipt_and_the_stored_log(bool wide)
    {
        const string Key = "github_pat_0123456789abcdefghij";
        Encoding encoding = wide ? Encoding.Unicode : Encoding.UTF8;
        string prefix = new('a', (ToolOutputChunk.MaxBytes / (wide ? 2 : 1)) - 8);
        byte[] log = encoding.GetBytes(prefix + " " + Key + "\nfailed: 7\n" + new string('x', 30_000));
        (string told, KernelBench bench, SessionId session) = await RunAsync(log);
        await using (bench)
        {
            Assert.DoesNotContain(Key, told, StringComparison.Ordinal);
            Assert.False(await bench.Writer.Blobs.ExistsAsync(Sha256Digest.Compute(log), Ct));
            IReadOnlyList<EventPayload> events = await bench.EventsAsync(session);
            var receipt = await ReceiptStore.LoadAsync(bench.Writer.Blobs, events.OfType<OpSucceeded>().Single().ResultDigest, Ct);
            Assert.DoesNotContain("0123456789abcdefghij", receipt.Data.GetRawText(), StringComparison.Ordinal);
            ArtifactRecorded kept = events.OfType<ArtifactRecorded>().Single(static item => item.Kind == ArtifactKind.Output);
            Assert.Equal(kept.Sha256, receipt.FindStream("output")!.Sha256);
            Assert.Contains(" [redacted]\nfailed: 7", Encoding.UTF8.GetString(await ReceiptStore.ReadAsync(bench.Writer.Blobs, kept.Sha256, Ct)), StringComparison.Ordinal);
        }
    }

    /// <summary>A blob store on a disk with <paramref name="room"/> bytes left: a longer blob fails as a full disk fails, the rest are stored.</summary>
    private sealed class FullDisk(IBlobStore inner, long room) : IBlobStore
    {
        public async ValueTask<BlobReference> PutAsync(Stream content, CancellationToken cancellationToken)
        {
            using var copy = new MemoryStream();
            byte[] buffer = new byte[16 * 1024];
            int read;
            while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await copy.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                if (copy.Length > room)
                {
                    throw new IOException("There is not enough space on the disk.");
                }
            }

            copy.Position = 0;
            return await inner.PutAsync(copy, cancellationToken);
        }

        public ValueTask<Stream> OpenReadAsync(Sha256Digest digest, CancellationToken cancellationToken) => inner.OpenReadAsync(digest, cancellationToken);

        public ValueTask<bool> ExistsAsync(Sha256Digest digest, CancellationToken cancellationToken) => inner.ExistsAsync(digest, cancellationToken);
    }
}
