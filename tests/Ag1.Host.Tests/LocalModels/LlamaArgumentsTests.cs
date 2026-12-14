using Ag1.Domain.Errors;
using Ag1.Host.LocalModels.Settings;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>
/// Step 3 of the local-model brief (2026-12-03): the exact <c>llama-server</c> arguments come from one pure function; a value is
/// checked and kept one way; extra arguments may not move the server off this PC or repeat a setting.
/// </summary>
public sealed class LlamaArgumentsTests
{
    [Fact]
    public void Every_setting_becomes_its_flag_in_page_order_after_the_harnesss_own_part()
    {
        var effective = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SettingCatalog.Context] = "90000",
            [SettingCatalog.GpuLayers] = SettingCatalog.All,
            [SettingCatalog.CpuMoe] = "20",
            [SettingCatalog.Threads] = "12",
            [SettingCatalog.Batch] = "256",
            [SettingCatalog.UBatch] = "128",
            [SettingCatalog.Flash] = "on",
            [SettingCatalog.KvCache] = "q8_0",
            [SettingCatalog.Mmap] = "off",
            [SettingCatalog.Mlock] = "on",
            [SettingCatalog.Temperature] = "0.6",
            [SettingCatalog.TopP] = "0.95",
            [SettingCatalog.TopK] = "20",
            [SettingCatalog.MinP] = "0",
            [SettingCatalog.Extra] = "--kv-unified --fit off --prio 2 --system-prompt-file \"C:\\My Prompts\\a.txt\"",
        };

        IReadOnlyList<string> arguments = LlamaArguments.Build(@"C:\models\Qwen 3.gguf", @"C:\models\mmproj-F16.gguf", "Qwen 3", 8080, effective);

        Assert.Equal(
            [
                "--model", @"C:\models\Qwen 3.gguf", "--mmproj", @"C:\models\mmproj-F16.gguf", "--alias", "Qwen 3", "--host", "127.0.0.1", "--port", "8080",
                "--jinja", "--no-webui", "--parallel", "1",
                "--ctx-size", "90000", "--n-gpu-layers", "999", "--n-cpu-moe", "20", "--threads", "12", "--batch-size", "256", "--ubatch-size", "128",
                "--flash-attn", "on", "--cache-type-k", "q8_0", "--cache-type-v", "q8_0", "--load-mode", "mlock",
                "--temp", "0.6", "--top-p", "0.95", "--top-k", "20", "--min-p", "0",
                "--kv-unified", "--fit", "off", "--prio", "2", "--system-prompt-file", @"C:\My Prompts\a.txt",
            ],
            arguments,
            StringComparer.Ordinal);
        Assert.Equal(
            "--model \"C:\\models\\Qwen 3.gguf\" --mmproj C:\\models\\mmproj-F16.gguf --alias \"Qwen 3\"",
            WindowsCommandLine.Join(arguments.Take(6)));
    }

    [Fact]
    public void A_setting_without_a_value_is_left_to_llama_cpp_and_the_defaults_add_no_flag()
    {
        var effective = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [SettingCatalog.CpuMoe] = "0",
            [SettingCatalog.Mmap] = "on",
            [SettingCatalog.Mlock] = "off",
        };

        IReadOnlyList<string> arguments = LlamaArguments.Build(@"C:\m.gguf", null, "m", 8080, effective);

        Assert.Equal(["--model", @"C:\m.gguf", "--alias", "m", "--host", "127.0.0.1", "--port", "8080", "--jinja", "--no-webui", "--parallel", "1"], arguments, StringComparer.Ordinal);
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("with space")]
    [InlineData("say \"hi\"")]
    [InlineData(@"C:\folder with space\")]
    [InlineData(@"back\\slashes\")]
    [InlineData("")]
    public void An_argument_joined_into_a_command_line_is_read_back_the_same(string argument)
    {
        string line = WindowsCommandLine.Join(["first", argument, "last"]);

        Assert.Equal(["first", argument, "last"], WindowsCommandLine.Split(line), StringComparer.Ordinal);
    }

    [Theory]
    [InlineData(SettingCatalog.Context, "32K", "32768")]
    [InlineData(SettingCatalog.Context, " 90000 ", "90000")]
    [InlineData(SettingCatalog.GpuLayers, "ALL", "all")]
    [InlineData(SettingCatalog.Flash, "On", "on")]
    [InlineData(SettingCatalog.Temperature, "0.70", "0.7")]
    [InlineData(SettingCatalog.KvCache, "Q8_0", "q8_0")]
    public void A_value_is_kept_one_way(string key, string raw, string kept) =>
        Assert.Equal(kept, SettingValues.Normalize(SettingCatalog.Find(key)!, raw));

    [Theory]
    [InlineData(SettingCatalog.Context, "lots", "Context length is a whole number from 256 to 2,097,152; 'lots' is not.")]
    [InlineData(SettingCatalog.GpuLayers, "-1", "Layers on the graphics card is a whole number from 0 to 999, or all; '-1' is not.")]
    [InlineData(SettingCatalog.Threads, "12K", "Processor threads is a whole number from 1 to 512; '12K' is not.")]
    [InlineData(SettingCatalog.TopP, "1,5", "Top P is a number from 0 to 1, written with a point, such as 0.7; '1,5' is not.")]
    [InlineData(SettingCatalog.KvCache, "q2", "Conversation memory precision is one of f16, q8_0, q4_0; 'q2' is not.")]
    [InlineData(SettingCatalog.Extra, "--host 0.0.0.0", "'--host' is set by AG1 Sharp itself, so that the server serves this model on this PC only; leave it out.")]
    [InlineData(SettingCatalog.Extra, "--port=9000", "'--port' is set by AG1 Sharp itself, so that the server serves this model on this PC only; leave it out.")]
    [InlineData(SettingCatalog.Extra, "-c 4096", "'-c' is the setting Context length; set it there instead.")]
    [InlineData(SettingCatalog.Extra, "--api-key x", "'--api-key' is set by AG1 Sharp itself, so that the server serves this model on this PC only; leave it out.")]
    public void A_value_a_setting_does_not_take_is_refused_saying_what_it_takes(string key, string raw, string message)
    {
        Ag1Exception refused = Assert.Throws<Ag1Exception>(() => SettingValues.Normalize(SettingCatalog.Find(key)!, raw));

        Assert.Equal((ErrorCodes.LocalSettingInvalid, message), (refused.Code, refused.Message));
    }

    [Fact]
    public void Every_setting_says_what_it_does_in_one_line()
    {
        Assert.All(SettingCatalog.Every, static setting =>
        {
            Assert.False(string.IsNullOrWhiteSpace(setting.Explanation));
            Assert.DoesNotContain('\n', setting.Explanation);
            Assert.EndsWith(".", setting.Explanation, StringComparison.Ordinal);
            Assert.True(char.IsUpper(setting.Label[0]));
        });
        Assert.Equal(SettingCatalog.Every.Count, SettingCatalog.Every.Select(static setting => setting.Key).Distinct(StringComparer.Ordinal).Count());
    }
}
