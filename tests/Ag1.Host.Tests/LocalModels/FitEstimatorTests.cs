using Ag1.Contracts.Ipc;
using Ag1.Host.LocalModels.Fit;
using Ag1.Security.Windows.Machine;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>
/// Step 2 of the local-model brief (2026-12-03): the fit of a model on a PC, against a table of known cases worked by hand from the
/// formula <see cref="FitMemory"/> states. The owner's own PC (an RTX 4080 with 16 GB, 64 GB of memory, 12 cores) and his Qwen3.6
/// 35B-A3B, whose numbers are its real header's, are among them.
/// </summary>
public sealed class FitEstimatorTests
{
    private const long GiB = 1L << 30;

    private static readonly MachineFacts OwnersPc = new(64 * GiB, 40 * GiB, "AMD Ryzen 9 5900X 12-Core Processor", 12, 24, [new GpuFacts("NVIDIA GeForce RTX 4080", GpuFacts.Nvidia, 16 * GiB, 32 * GiB, "32.0.16.1692")]);
    private static readonly MachineFacts Laptop = new(16 * GiB, 8 * GiB, "Laptop CPU", 8, 16, [new GpuFacts("Laptop GPU", GpuFacts.Nvidia, 8 * GiB, 8 * GiB, null), new GpuFacts("Intel UHD", GpuFacts.Intel, 128L << 20, 8 * GiB, null)]);
    private static readonly MachineFacts NoGpu = new(16 * GiB, 10 * GiB, "Desktop CPU", 6, 12, [new GpuFacts("Intel UHD", GpuFacts.Intel, 128L << 20, 8 * GiB, null)]);

    [Fact]
    public void What_a_pc_can_give_holds_back_memory_for_everything_else()
    {
        FitBudget owner = FitBudget.Of(OwnersPc);
        FitBudget none = FitBudget.Of(NoGpu);

        // 16 GiB × 0.95 − 600 MiB; 64 GiB − 20 %.
        Assert.Equal(((long)(16 * GiB * 0.95)) - (600L << 20), owner.GpuUsable);
        Assert.Equal(64 * GiB - (long)(64 * GiB * 0.2), owner.RamUsable);
        Assert.Equal(("NVIDIA GeForce RTX 4080", 12), (owner.GpuName, owner.PhysicalCores));

        // An integrated adapter is not used; at least 4 GiB of memory is held back.
        Assert.False(none.HasGpu);
        Assert.Equal(12 * GiB, none.RamUsable);
        Assert.Equal("616.92", OwnersPc.Gpus[0].NvidiaDriver);
    }

    [Fact]
    public void A_dense_8b_model_fits_fully_on_the_owners_card_at_32k_with_the_numbers_behind_it()
    {
        // Qwen3-8B Q4_K_M: 36 layers, 8 KV heads of 128 + 128, vocabulary 151,936, width 4,096, trained for 40,960 tokens.
        ModelShape shape = Dense(layers: 36, layerBytes: 125_000_000, kvPerToken: 8 * 256, vocabulary: 151_936, embedding: 4_096, heads: 32, trained: 40_960, output: 320_000_000, input: 210_000_000);

        FitPlan plan = FitEstimator.Suggest(shape, null, FitBudget.Of(OwnersPc));

        long kv = 36L * 2_048 * 32_768 * 2;
        long compute = (512L * 151_936 * 4) + (512L * 4_096 * 32);
        Assert.Equal(FitVerdicts.Gpu, plan.Verdict);
        Assert.Equal(new FitChoice(32_768, 36, 0, 2_048, 512, 12, "f16", FlashAttention: true), plan.Choice);
        Assert.Equal((36 * 125_000_000L) + 320_000_000 + kv + compute, plan.Need!.Gpu);
        Assert.Equal(210_000_000L, plan.Need.Cpu);
        Assert.Equal("Fits fully on the NVIDIA GeForce RTX 4080: about 9.3 GB of its 16 GB at 32K tokens of context.", plan.Words);
    }

    [Fact]
    public void The_owners_qwen_35b_a3b_keeps_the_experts_of_its_first_15_layers_in_system_memory()
    {
        // From the real header of Qwen3.6-35B-A3B-UD-Q4_K_XL.gguf: 40 layers of 528,311,040 bytes, 486,539,264 of them experts;
        // a KV cache on every fourth layer (2 heads × (256 + 256)); 30 linear-attention layers with a fixed state.
        long[] kv = [.. Enumerable.Range(0, 40).Select(static layer => (layer + 1) % 4 == 0 ? 1_024L : 0)];
        var shape = new ModelShape(Repeat(40, 528_311_040), Repeat(40, 486_539_264), 540_352_512, 540_344_320, kv, new long[40], 65_863_680, 248_320, 2_048, 16, 262_144);

        FitPlan plan = FitEstimator.Suggest(shape, null, FitBudget.Of(OwnersPc));

        // Everything on the card needs 22,951,860,224 bytes at 32K; the card gives 15,691,730,124; 15 layers' experts make the difference.
        long full = (40 * 528_311_040L) + (10L * 1_024 * 32_768 * 2) + 65_863_680 + 540_352_512 + ((512L * 248_320 * 4) + (512L * 2_048 * 32));
        Assert.Equal(22_951_860_224, full);
        Assert.Equal(FitVerdicts.Partial, plan.Verdict);
        Assert.Equal((40, 15, 32_768, "f16"), (plan.Choice!.GpuLayers, plan.Choice.CpuMoeLayers, plan.Choice.Context, plan.Choice.KvCache));
        Assert.Equal(full - (15 * 486_539_264L), plan.Need!.Gpu);
        Assert.Equal(540_344_320 + (15 * 486_539_264L), plan.Need.Cpu);
        Assert.StartsWith("Fits with part on the processor, slower: 15 of 40 layers keep their experts in system memory.", plan.Words, StringComparison.Ordinal);

        // The owner's own tuning, 20 layers at 90,000 tokens with a q8_0 cache and a 128 micro-batch, fits too.
        FitPlan owners = FitEstimator.Evaluate(shape, FitBudget.Of(OwnersPc), new FitChoice(90_000, 40, 20, 256, 128, 12, "q8_0", FlashAttention: true));
        Assert.Equal(FitVerdicts.Partial, owners.Verdict);
    }

    [Fact]
    public void A_small_model_gets_the_longest_context_that_still_fits_fully()
    {
        ModelShape shape = Dense(layers: 28, layerBytes: 50_000_000, kvPerToken: 4 * 256, vocabulary: 151_936, embedding: 2_048, heads: 16, trained: 262_144, output: 200_000_000, input: 200_000_000);

        Assert.Equal(131_072, FitEstimator.Suggest(shape, null, FitBudget.Of(OwnersPc)).Choice!.Context);
        Assert.Equal(65_536, FitEstimator.Suggest(shape, null, FitBudget.Of(Laptop)).Choice!.Context);
    }

    [Fact]
    public void A_model_whose_f16_cache_does_not_fit_gets_a_q8_cache_before_any_layer_leaves_the_card()
    {
        ModelShape shape = Dense(layers: 40, layerBytes: 270_000_000, kvPerToken: 8 * 256, vocabulary: 131_072, embedding: 5_120, heads: 32, trained: 131_072, output: 200_000_000, input: 200_000_000);

        FitPlan plan = FitEstimator.Suggest(shape, null, FitBudget.Of(OwnersPc));

        Assert.Equal((FitVerdicts.Gpu, "q8_0", 40, 32_768), (plan.Verdict, plan.Choice!.KvCache, plan.Choice.GpuLayers, plan.Choice.Context));
    }

    [Fact]
    public void A_dense_model_too_big_for_the_card_moves_as_few_layers_as_it_must()
    {
        ModelShape shape = Dense(layers: 64, layerBytes: 300_000_000, kvPerToken: 8 * 256, vocabulary: 151_936, embedding: 5_120, heads: 64, trained: 40_960, output: 400_000_000, input: 400_000_000);
        FitBudget budget = FitBudget.Of(OwnersPc);

        FitPlan plan = FitEstimator.Suggest(shape, null, budget);

        Assert.Equal(FitVerdicts.Partial, plan.Verdict);
        int onGpu = plan.Choice!.GpuLayers;
        Assert.True(FitMemory.Of(shape, plan.Choice).Gpu <= budget.GpuUsable);
        Assert.True(FitMemory.Of(shape, plan.Choice with { GpuLayers = onGpu + 1 }).Gpu > budget.GpuUsable);
        Assert.Contains($"{onGpu} of 64 layers run on the graphics card", plan.Words, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_a_graphics_card_a_model_that_fits_in_memory_runs_on_the_processor()
    {
        ModelShape shape = Dense(layers: 36, layerBytes: 125_000_000, kvPerToken: 8 * 256, vocabulary: 151_936, embedding: 4_096, heads: 32, trained: 40_960, output: 320_000_000, input: 210_000_000);

        FitPlan plan = FitEstimator.Suggest(shape, null, FitBudget.Of(NoGpu));

        Assert.Equal((FitVerdicts.Cpu, 0, 6, true), (plan.Verdict, plan.Choice!.GpuLayers, plan.Choice.Threads, plan.Choice.FlashAttention));
        Assert.StartsWith("Runs on the processor only, which is slow, as no graphics card with enough memory was found", plan.Words, StringComparison.Ordinal);
    }

    [Fact]
    public void A_70b_model_is_too_large_for_a_laptop_and_says_what_it_needs_and_what_there_is()
    {
        ModelShape shape = Dense(layers: 80, layerBytes: 500_000_000, kvPerToken: 8 * 256, vocabulary: 128_256, embedding: 8_192, heads: 64, trained: 131_072, output: 1_000_000_000, input: 1_000_000_000);

        FitPlan plan = FitEstimator.Suggest(shape, null, FitBudget.Of(Laptop));

        Assert.Equal(FitVerdicts.TooLarge, plan.Verdict);
        Assert.StartsWith("Too large for this PC: at 32K tokens of context it needs about ", plan.Words, StringComparison.Ordinal);
        Assert.EndsWith("and this PC can give it 7 GB of graphics memory and 12 GB of system memory.", plan.Words, StringComparison.Ordinal);
    }

    [Fact]
    public void When_the_file_does_not_say_enough_it_cannot_estimate_and_suggests_nothing()
    {
        FitPlan plan = FitEstimator.Suggest(null, "the file does not say how many layers the model has", FitBudget.Of(OwnersPc));

        Assert.Equal((FitVerdicts.Unknown, (FitChoice?)null, (FitNeed?)null), (plan.Verdict, plan.Choice, plan.Need));
        Assert.Equal("Cannot estimate: the file does not say how many layers the model has.", plan.Words);
    }

    [Theory]
    [InlineData(1_024L, "f16", 2_048L)]
    [InlineData(1_024L, "q8_0", 1_088L)]
    [InlineData(1_024L, "q4_0", 576L)]
    public void The_cache_of_one_token_takes_ggmls_block_sizes(long values, string type, long bytes) =>
        Assert.Equal(bytes, (long)(values * FitChoice.BytesPerValue(type)));

    [Fact]
    public void The_micro_batch_grows_to_the_batch_only_where_the_fit_has_the_room_counted_in_the_estimate()
    {
        FitBudget owner = FitBudget.Of(OwnersPc);

        // Room: the 8B model fully on the card has gigabytes to spare, and the larger micro-batch is counted in what it needs.
        ModelShape small = Dense(layers: 36, layerBytes: 125_000_000, kvPerToken: 8 * 256, vocabulary: 151_936, embedding: 4_096, heads: 32, trained: 40_960, output: 320_000_000, input: 210_000_000);
        FitPlan before = FitEstimator.Suggest(small, null, owner);
        FitPlan grown = FitEstimator.WholeBatch(small, before, owner);
        Assert.Equal(before.Choice! with { UBatch = 2_048 }, grown.Choice);
        Assert.Equal(before.Need!.Gpu + (1_536L * 151_936 * 4) + (1_536L * 4_096 * 32), grown.Need!.Gpu);
        Assert.Equal(FitVerdicts.Gpu, grown.Verdict);

        // No room: the 35B-A3B already keeps as few experts back as fit at 512; 2048 beside them would overflow, so 512 stays.
        long[] kv = [.. Enumerable.Range(0, 40).Select(static layer => (layer + 1) % 4 == 0 ? 1_024L : 0)];
        var large = new ModelShape(Repeat(40, 528_311_040), Repeat(40, 486_539_264), 540_352_512, 540_344_320, kv, new long[40], 65_863_680, 248_320, 2_048, 16, 262_144);
        FitPlan tight = FitEstimator.Suggest(large, null, owner);
        Assert.Same(tight, FitEstimator.WholeBatch(large, tight, owner));
        Assert.Equal(512, tight.Choice!.UBatch);

        // On the processor only, too large, or nothing estimated: unchanged.
        FitPlan processor = FitEstimator.Suggest(small, null, FitBudget.Of(NoGpu));
        Assert.Same(processor, FitEstimator.WholeBatch(small, processor, FitBudget.Of(NoGpu)));
        FitPlan unknown = FitEstimator.Suggest(null, "no shape", owner);
        Assert.Same(unknown, FitEstimator.WholeBatch(small, unknown, owner));
    }

    [Fact]
    public void Without_flash_attention_the_attention_scores_of_one_layer_are_counted()
    {
        ModelShape shape = Dense(layers: 1, layerBytes: 1, kvPerToken: 0, vocabulary: 1_000, embedding: 100, heads: 8, trained: 4_096, output: 0, input: 0);
        var with = new FitChoice(4_096, 1, 0, 2_048, 512, 4, "f16", FlashAttention: true);

        Assert.Equal(512L * 4_096 * 8 * 4, FitMemory.Compute(shape, with with { FlashAttention = false }) - FitMemory.Compute(shape, with));
    }

    private static ModelShape Dense(int layers, long layerBytes, long kvPerToken, long vocabulary, long embedding, long heads, long trained, long output, long input) =>
        new(Repeat(layers, layerBytes), new long[layers], output, input, Repeat(layers, kvPerToken), new long[layers], 0, vocabulary, embedding, heads, trained);

    private static long[] Repeat(int count, long value) => [.. Enumerable.Repeat(value, count)];
}
