using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Providers;

namespace Ag1.Host.Images;

/// <summary>
/// Two fixed wire formats, one image per request. A local service gets no headers from the owner's OpenAI connection.
/// Provider replies can contain only inline image data for our purposes. No URL, filename, prompt or error detail is followed.
/// </summary>
internal static class StudioWire
{
    internal const string OpenAiOrigin = "https://api.openai.com";
    private const string Json = "application/json";

    public static string Origin(ImageRenderBody request)
    {
        if (string.IsNullOrWhiteSpace(request.Prompt) || request.Prompt.Length > ImageStudio.MaxPrompt || request.Prompt.Contains('\0', StringComparison.Ordinal))
        {
            throw Invalid("Describe the image or change in 1 to 4,000 characters.");
        }

        // sd-server reads this reserved extension inside a compatibility prompt as server options.
        // Neither an owner description nor model-generated prose may change the fixed request.
        if (request.Service is ImageStudio.Local && request.Prompt.Contains("sd_cpp_extra_args", StringComparison.OrdinalIgnoreCase))
        {
            throw Invalid("Remove the image server’s configuration tag from the description and try again.");
        }

        return request.Service switch
        {
            ImageStudio.Local when request.Port is 0 => throw Invalid("The image server isn’t ready. Check Local images in Settings under Local models. Nothing was sent."),
            ImageStudio.Local when request.Model is null && request.SendToOpenAi != true && request.Port is >= 1024 and <= 65535
                && (request.Width, request.Height) is (512, 512) or (768, 512) or (512, 768) or (1024, 1024)
                => string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{request.Port}"),
            ImageStudio.OpenAi when request.SendToOpenAi == true && request.Port is null
                && request.Model is { Length: > 0 and <= 128 } id && char.IsAsciiLetterOrDigit(id[0])
                && id.All(static c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')
                && (request.Width, request.Height) is (1024, 1024) or (1536, 1024) or (1024, 1536)
                => OpenAiOrigin,
            ImageStudio.OpenAi => throw Invalid("Choose the OpenAI image model and size, then confirm this request."),
            _ => throw Invalid("Use a supported WebUI image size and a local port from 1024 to 65535."),
        };
    }

    public static EgressRequest Build(ImageRenderBody request, StudioEdit? edit, bool reference = false)
    {
        string origin = Origin(request);
        bool local = request.Service is ImageStudio.Local;
        bool webUi = local && !(reference && edit is { Mask: null });
        string route = webUi
            ? edit is null ? "/sdapi/v1/txt2img" : "/sdapi/v1/img2img"
            : edit is null ? "/v1/images/generations" : "/v1/images/edits";
        string size = string.Create(CultureInfo.InvariantCulture, $"{request.Width}x{request.Height}");
        (string type, byte[] data) = !webUi && edit is not null
            ? Multipart(request, size, edit)
            : (Json, JsonBody(request, size, edit));
        return new EgressRequest(
            "POST",
            new Uri(origin + route),
            [new("Content-Type", type), new("Accept", Json)],
            local ? [] : [new SecretHeader("Authorization", "openai", "Bearer ")],
            data,
            new EgressScope([origin], local));
    }

    public static byte[] Read(ReadOnlyMemory<byte> body, bool local)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 24, AllowDuplicateProperties = false });
            JsonElement root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(local ? "images" : "data", out JsonElement results)
                && results.ValueKind == JsonValueKind.Array && results.GetArrayLength() == 1)
            {
                JsonElement first = results[0];
                if (local ? first.ValueKind == JsonValueKind.String :
                    first.ValueKind == JsonValueKind.Object && first.TryGetProperty("b64_json", out first) && first.ValueKind == JsonValueKind.String)
                {
                    return Decode(first.GetString()!, local);
                }
            }
        }
        catch (JsonException)
        {
            throw Malformed();
        }

        throw Malformed();
    }

    private static byte[] Decode(string value, bool local)
    {
        ReadOnlySpan<char> data = value.AsSpan();
        if (local && data.IndexOf(',') is > 0 and <= 24 && data[..data.IndexOf(',')] is "data:image/png;base64" or "data:image/jpeg;base64" or "data:image/webp;base64")
        {
            data = data[(data.IndexOf(',') + 1)..];
        }

        if (data.Length is 0 or > ((ImageStudio.MaxFileBytes + 2) / 3 * 4))
        {
            throw Malformed();
        }

        byte[] file = new byte[Math.Min(ImageStudio.MaxFileBytes, data.Length / 4 * 3)];
        return Convert.TryFromBase64Chars(data, file, out int count) && count > 0 ? file[..count] : throw Malformed();
    }

    private static byte[] JsonBody(ImageRenderBody request, string size, StudioEdit? edit)
    {
        using var stream = new MemoryStream();
        using var writer = new Utf8JsonWriter(stream);
        writer.WriteStartObject();
        writer.WriteString("prompt", request.Prompt);
        if (request.Service is ImageStudio.Local)
        {
            writer.WriteNumber("width", request.Width);
            writer.WriteNumber("height", request.Height);
            writer.WriteNumber("batch_size", 1);
            writer.WriteNumber("n_iter", 1);
            writer.WriteBoolean("save_images", false);
            writer.WriteBoolean("send_images", true);
            writer.WriteBoolean("do_not_save_grid", true);
            writer.WriteBoolean("do_not_save_samples", true);
            if (edit is not null)
            {
                writer.WriteStartArray("init_images");
                writer.WriteBase64StringValue(edit.Input);
                writer.WriteEndArray();
                writer.WriteBoolean("include_init_images", false);
                writer.WriteNumber("denoising_strength", edit.Mask is null ? 0.55 : 0.78);
                if (edit.Mask is not null)
                {
                    writer.WriteBase64String("mask", edit.Mask);
                    writer.WriteNumber("inpainting_mask_invert", 0);
                }
            }
        }
        else
        {
            writer.WriteString("model", request.Model);
            writer.WriteString("size", size);
            writer.WriteNumber("n", 1);
            writer.WriteString("output_format", "png");
        }

        writer.WriteEndObject();
        writer.Flush();
        return stream.ToArray();
    }

    private static (string Type, byte[] Data) Multipart(ImageRenderBody request, string size, StudioEdit edit)
    {
        string boundary = "ag1-" + RandomNumberGenerator.GetHexString(48, lowercase: true);
        using var stream = new MemoryStream();
        void Text(string value) => stream.Write(Encoding.UTF8.GetBytes(value));
        void Field(string name, string value) => Text($"--{boundary}\r\nContent-Disposition: form-data; name=\"{name}\"\r\n\r\n{value}\r\n");
        void File(string name, string file, byte[] data)
        {
            Text($"--{boundary}\r\nContent-Disposition: form-data; name=\"{name}\"; filename=\"{file}\"\r\nContent-Type: image/png\r\n\r\n");
            stream.Write(data);
            Text("\r\n");
        }

        if (request.Service is ImageStudio.OpenAi)
        {
            Field("model", request.Model!);
        }

        Field("prompt", request.Service is ImageStudio.Local ? LocalImageFeatures.EditPrompt(request.Prompt) : request.Prompt);
        Field("size", size);
        Field("n", "1");
        Field("output_format", "png");
        File("image[]", "canvas.png", edit.Input);
        if (edit.Mask is not null)
        {
            File("mask", "selection.png", edit.Mask);
        }

        Text($"--{boundary}--\r\n");
        return ("multipart/form-data; boundary=" + boundary, stream.ToArray());
    }

    private static Ag1Exception Invalid(string words) => new(ErrorCodes.ProviderProfileInvalid, words);

    private static Ag1Exception Malformed() =>
        new(ErrorCodes.ProviderResponseMalformed, "The provider did not return one inline image. Check the selected model and image format.");
}
