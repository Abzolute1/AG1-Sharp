using Ag1.Host.LocalModels.Gguf;
using Ag1.Host.Tests.LocalModels.Support;

namespace Ag1.Host.Tests.LocalModels;

/// <summary>
/// Step 1 of the local-model brief (2026-12-03): a GGUF header is read without its weights. What a model page shows (architecture,
/// parameters, quantisation, trained context, chat template, experts, projector) comes from the header; a tokenizer's large arrays are
/// skipped and only counted; a file that is not a model, or whose header lies about its size, is refused with a reason in words.
/// </summary>
public sealed class GgufReaderTests
{
    [Fact]
    public void A_header_gives_what_a_model_page_shows_and_each_tensor_its_size_from_the_offsets()
    {
        byte[] file = GgufBuilder.Model("qwen3moe", "Tiny Qwen", layers: 2, context: 40_960)
            .Text("general.size_label", "30B-A3B")
            .Text("tokenizer.chat_template", "{{ messages }}")
            .U32("qwen3moe.expert_count", 128)
            .U32("qwen3moe.expert_used_count", 8)
            .F32("general.sampling.temp", 0.6f)
            .Strings("tokenizer.ggml.tokens", 10_000)
            .Tensor("token_embd.weight", [64, 10_000], 640)
            .Tensor("output.weight", [64, 10_000], 320)
            .Layers(2, bytes: 96, experts: 960)
            .Build();

        GgufHeader header = GgufReader.Read(new MemoryStream(file), file.Length);
        GgufFacts facts = GgufFacts.From("Tiny-Qwen-Q4_K_M.gguf", [header]);

        Assert.Equal(("Tiny Qwen", "qwen3moe", "30B-A3B", "Q4_K_M", 40_960L), (facts.Name, facts.Architecture, facts.SizeLabel, facts.Quantisation, facts.TrainedContext));
        Assert.True(facts.ChatTemplate);
        Assert.Equal((128L, 8L), facts.Experts);
        Assert.False(facts.IsProjector);
        Assert.Equal(0.6, facts.Sampling.Temperature!.Value, precision: 5);
        Assert.Equal(10_000L, header.ArrayLengths["tokenizer.ggml.tokens"]);
        Assert.False(header.Values.ContainsKey("tokenizer.ggml.tokens"));
        Assert.Equal((64L * 10_000 * 2) + (2 * ((64L * 64) + (64 * 32 * 4))), facts.Parameters);
        Assert.Equal([640L, 320, 96, 960, 96, 960], header.Tensors.Select(static tensor => tensor.Bytes));
        Assert.Equal([null, null, 0, 0, 1, 1], header.Tensors.Select(static tensor => tensor.Layer));
    }

    [Fact]
    public void The_shape_divides_the_weights_over_the_layers_and_sizes_the_cache_per_token()
    {
        byte[] file = GgufBuilder.Model("llama", "Dense", layers: 3)
            .Strings("tokenizer.ggml.tokens", 500)
            .Tensor("token_embd.weight", [64, 500], 320)
            .Tensor("output_norm.weight", [64], 32)
            .Layers(3, bytes: 128)
            .Build();

        GgufHeader header = GgufReader.Read(new MemoryStream(file), file.Length);
        Ag1.Host.LocalModels.Fit.ModelShape shape = GgufFacts.From("dense.gguf", [header]).Shape!;

        // No output.weight: the embeddings are tied and go to the graphics card with the output norm.
        Assert.Equal([128L, 128, 128], shape.LayerBytes);
        Assert.Equal((32L + 320, 320L), (shape.OutputBytes, shape.InputBytes));
        Assert.False(shape.IsMixture);

        // head_count_kv 2 × (key 8 + value 8), key = 64 / 8 heads.
        Assert.Equal([32L, 32, 32], shape.KvValuesPerToken);
        Assert.Equal((500L, 64L, 8L, 4_096L), (shape.Vocabulary, shape.Embedding, shape.Heads, shape.TrainedContext));
    }

    [Fact]
    public void A_hybrid_model_keeps_a_cache_only_on_its_attention_layers_and_counts_its_recurrent_state()
    {
        // As Qwen3.6 35B-A3B: every fourth layer attends, the others are linear attention with a fixed state.
        byte[] file = GgufBuilder.Model("qwen35moe", "Hybrid", layers: 8)
            .U32("qwen35moe.attention.key_length", 256)
            .U32("qwen35moe.attention.value_length", 256)
            .U32("qwen35moe.full_attention_interval", 4)
            .U32("qwen35moe.ssm.state_size", 128)
            .U32("qwen35moe.ssm.inner_size", 4_096)
            .U32("qwen35moe.ssm.conv_kernel", 4)
            .U32("qwen35moe.ssm.group_count", 16)
            .Tensor("token_embd.weight", [64, 10], 64)
            .Layers(8, bytes: 64)
            .Build();

        Ag1.Host.LocalModels.Fit.ModelShape shape = GgufFacts.From("hybrid.gguf", [GgufReader.Read(new MemoryStream(file), file.Length)]).Shape!;

        Assert.Equal([0L, 0, 0, 1_024, 0, 0, 0, 1_024], shape.KvValuesPerToken);
        Assert.Equal(6L * ((128 * 4_096) + (3 * (4_096 + (2 * 16 * 128)))) * 4, shape.RecurrentBytes);
    }

    [Fact]
    public void Gpt_oss_keeps_every_other_layer_to_its_sliding_window()
    {
        byte[] file = GgufBuilder.Model("gpt-oss", "Sliding", layers: 4)
            .U32("gpt-oss.attention.sliding_window", 128)
            .Tensor("token_embd.weight", [64, 10], 64)
            .Layers(4, bytes: 64)
            .Build();

        Ag1.Host.LocalModels.Fit.ModelShape shape = GgufFacts.From("gpt-oss-20b-mxfp4.gguf", [GgufReader.Read(new MemoryStream(file), file.Length)]).Shape!;

        Assert.Equal([128L, 0, 128, 0], shape.SlidingWindow);
    }

    [Fact]
    public void Without_its_layer_count_a_model_has_no_shape_and_the_reason_is_said()
    {
        byte[] file = new GgufBuilder().Text("general.architecture", "mystery").Tensor("token_embd.weight", [4], 32).Build();

        GgufFacts facts = GgufFacts.From("mystery.gguf", [GgufReader.Read(new MemoryStream(file), file.Length)]);

        Assert.Null(facts.Shape);
        Assert.Equal("the file does not say how many layers the model has", facts.ShapeReason);
    }

    [Fact]
    public void A_projector_is_known_by_its_type_or_its_name()
    {
        byte[] typed = new GgufBuilder().Text("general.architecture", "clip").Text("general.type", "mmproj").Tensor("v.patch_embd.weight", [4], 32).Build();

        Assert.True(GgufFacts.From("vision.gguf", [GgufReader.Read(new MemoryStream(typed), typed.Length)]).IsProjector);
        Assert.True(GgufFacts.From("mmproj-F16.gguf", [GgufReader.Read(new MemoryStream(typed), typed.Length)]).IsProjector);
    }

    [Theory]
    [InlineData("Qwen3.6-35B-A3B-UD-Q4_K_XL.gguf", 15L, "UD-Q4_K_XL")]
    [InlineData("qwen2.5-coder-7b-instruct-q4_k_m-00001-of-00002.gguf", 15L, "Q4_K_M")]
    [InlineData("devstralQ4_K_M.gguf", 15L, "Q4_K_M")]
    [InlineData("phi-4-Q4_K.gguf", 15L, "Q4_K")]
    [InlineData("gpt-oss-20b-MXFP4.gguf", 38L, "MXFP4")]
    [InlineData("model.gguf", 7L, "Q8_0")]
    [InlineData("model.gguf", null, null)]
    public void The_quantisation_is_the_files_label_or_else_its_file_type(string fileName, long? fileType, string? expected) =>
        Assert.Equal(expected, QuantNames.Of(fileName, fileType));

    [Fact]
    public void A_file_that_is_not_gguf_or_of_an_old_version_is_refused_in_words()
    {
        byte[] text = "this is not a model at all, just words"u8.ToArray();
        byte[] old = GgufBuilder.Model("llama", "Old", 1).Version(1).Build();

        Assert.Equal("it is not a GGUF file", Assert.Throws<GgufException>(() => GgufReader.Read(new MemoryStream(text), text.Length)).Message);
        Assert.Equal("it is GGUF version 1; versions 2 and 3 are read", Assert.Throws<GgufException>(() => GgufReader.Read(new MemoryStream(old), old.Length)).Message);
    }

    [Fact]
    public void A_header_that_claims_more_than_its_file_holds_is_refused_without_reading_past_the_end()
    {
        byte[] file = GgufBuilder.Model("llama", "Liar", 1).Tensor("token_embd.weight", [4], 32).Build();

        // The first key's length (at offset 24) now claims more bytes than the file has.
        byte[] lying = (byte[])file.Clone();
        GgufBuilder.Patch(lying, 24, 1_000_000);
        byte[] cut = file[..(file.Length / 2)];

        Assert.Throws<GgufException>(() => GgufReader.Read(new MemoryStream(lying), lying.Length));
        Assert.Throws<GgufException>(() => GgufReader.Read(new MemoryStream(cut), cut.Length));
    }
}
