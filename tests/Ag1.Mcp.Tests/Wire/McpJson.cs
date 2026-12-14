using System.Text;

namespace Ag1.Mcp.Tests.Wire;

/// <summary>Builds the messages the wire tests need: nested to a depth, holding a number of values, or of an exact size.</summary>
internal static class McpJson
{
    /// <summary>An object nesting <paramref name="depth"/> objects in all, the outermost included.</summary>
    public static byte[] Nested(int depth) =>
        Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("{\"a\":", depth - 1)) + "{}" + new string('}', depth - 1));

    /// <summary>An object holding <paramref name="values"/> values in all: itself, one array and the numbers in it.</summary>
    public static byte[] Values(int values) =>
        Encoding.UTF8.GetBytes("{\"a\":[" + string.Join(',', Enumerable.Repeat("1", values - 2)) + "]}");

    /// <summary>An object of exactly <paramref name="bytes"/> bytes, one string member padded to fit.</summary>
    public static byte[] OfSize(int bytes) =>
        Encoding.UTF8.GetBytes("{\"a\":\"" + new string('x', bytes - "{\"a\":\"\"}".Length) + "\"}");

    /// <summary>The UTF-8 of <paramref name="json"/>.</summary>
    public static byte[] Bytes(string json) => Encoding.UTF8.GetBytes(json);
}
