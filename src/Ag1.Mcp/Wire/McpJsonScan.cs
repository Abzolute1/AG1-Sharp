using System.Text.Json;
using System.Text.Unicode;
using Ag1.Domain.Errors;

namespace Ag1.Mcp.Wire;

/// <summary>
/// The checks of P7.4 contract 1 on one message's JSON, before anything is built from it (plan revision 104,
/// design notes C3). The whole message is read once; the first rule it breaks, in this order, decides the code:
/// UTF-8 JSON, a top-level object rather than a batch, the depth, the number of values, then a repeated member name.
/// </summary>
public static class McpJsonScan
{
    // The reader's own bound, far above the contract's, so that depth is counted here and refused with its own code.
    private const int ReaderDepth = 1_000_000;

    /// <summary>Checks <paramref name="utf8Json"/> and throws the first rule it breaks.</summary>
    /// <exception cref="McpException">The message breaks one of contract 1's rules.</exception>
    public static void Check(ReadOnlySpan<byte> utf8Json)
    {
        if (utf8Json.Length > McpLimits.MaxMessageBytes)
        {
            throw new McpException(ErrorCodes.McpMessageTooLarge, "The MCP message is larger than 1 MiB.");
        }

        if (!Utf8.IsValid(utf8Json))
        {
            throw new McpException(ErrorCodes.McpMalformed, "The MCP message is not UTF-8.");
        }

        Facts facts = Read(utf8Json);
        if (facts.First != JsonTokenType.StartObject)
        {
            throw facts.First == JsonTokenType.StartArray
                ? new McpException(ErrorCodes.McpBatchRejected, "The MCP message is a batch; batches are refused.")
                : new McpException(ErrorCodes.McpMalformed, "The MCP message is not a JSON object.");
        }

        if (facts.Depth > McpLimits.MaxDepth)
        {
            throw new McpException(ErrorCodes.McpTooDeep, "The MCP message nests deeper than 32 levels.");
        }

        if (facts.Nodes > McpLimits.MaxNodes)
        {
            throw new McpException(ErrorCodes.McpTooManyNodes, "The MCP message holds more than 20,000 values.");
        }

        if (facts.DuplicateKey)
        {
            throw new McpException(ErrorCodes.McpDuplicateKey, "The MCP message repeats a member name within one object.");
        }
    }

    private static Facts Read(ReadOnlySpan<byte> utf8Json)
    {
        var reader = new Utf8JsonReader(utf8Json, new JsonReaderOptions { MaxDepth = ReaderDepth });
        var names = new Stack<HashSet<string>?>();
        JsonTokenType first = JsonTokenType.None;
        int depth = 0;
        long nodes = 0;
        bool duplicate = false;
        try
        {
            while (reader.Read())
            {
                if (first == JsonTokenType.None)
                {
                    first = reader.TokenType;
                }

                switch (reader.TokenType)
                {
                    case JsonTokenType.StartObject:
                        nodes++;
                        depth = Math.Max(depth, reader.CurrentDepth + 1);
                        names.Push(new HashSet<string>(StringComparer.Ordinal));
                        break;
                    case JsonTokenType.StartArray:
                        nodes++;
                        depth = Math.Max(depth, reader.CurrentDepth + 1);
                        names.Push(null);
                        break;
                    case JsonTokenType.EndObject:
                    case JsonTokenType.EndArray:
                        _ = names.Pop();
                        break;
                    case JsonTokenType.PropertyName:
                        duplicate |= names.Peek() is { } open && !open.Add(reader.GetString()!);
                        break;
                    default:
                        nodes++;
                        break;
                }
            }
        }
        catch (JsonException failed)
        {
            // An empty message, or whitespace alone, fails here too: the reader finds no token.
            throw new McpException(ErrorCodes.McpMalformed, "The MCP message is not valid JSON.", failed);
        }

        return new Facts(first, depth, nodes, duplicate);
    }

    private readonly record struct Facts(JsonTokenType First, int Depth, long Nodes, bool DuplicateKey);
}
