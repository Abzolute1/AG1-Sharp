using System.Buffers;
using System.Text.Json;

namespace Ag1.Domain.Canonical;

/// <summary>
/// Walks one JSON value token by token and emits its canonical form. Numbers are never parsed: the token's bytes
/// are copied (rule 6). Recursion depth is bounded by <see cref="CanonicalJson.MaxDepth"/>.
/// </summary>
internal static class CanonicalValueWriter
{
    /// <summary>Emits the value the reader is positioned on. On return the reader is on the value's last token.</summary>
    public static CanonicalJsonRejection Write(ref Utf8JsonReader reader, CanonicalBuffer output, int depth)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.StartObject:
                return depth == CanonicalJson.MaxDepth
                    ? CanonicalJsonRejection.TooDeep
                    : WriteObject(ref reader, output, depth + 1);
            case JsonTokenType.StartArray:
                return depth == CanonicalJson.MaxDepth
                    ? CanonicalJsonRejection.TooDeep
                    : WriteArray(ref reader, output, depth + 1);
            case JsonTokenType.String:
                return CanonicalString.Write(reader.ValueSpan, reader.ValueIsEscaped, output, out _);
            case JsonTokenType.Number:
                output.Append(reader.ValueSpan);
                return CanonicalJsonRejection.None;
            case JsonTokenType.True:
                output.Append("true"u8);
                return CanonicalJsonRejection.None;
            case JsonTokenType.False:
                output.Append("false"u8);
                return CanonicalJsonRejection.None;
            case JsonTokenType.Null:
                output.Append("null"u8);
                return CanonicalJsonRejection.None;
            default:
                return CanonicalJsonRejection.InvalidJson;
        }
    }

    private static CanonicalJsonRejection WriteArray(ref Utf8JsonReader reader, CanonicalBuffer output, int depth)
    {
        output.Append((byte)'[');
        bool first = true;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (!first)
            {
                output.Append((byte)',');
            }

            first = false;
            CanonicalJsonRejection rejection = Write(ref reader, output, depth);
            if (rejection != CanonicalJsonRejection.None)
            {
                return rejection;
            }
        }

        output.Append((byte)']');
        return CanonicalJsonRejection.None;
    }

    private static CanonicalJsonRejection WriteObject(ref Utf8JsonReader reader, CanonicalBuffer output, int depth)
    {
        output.Append((byte)'{');
        int membersStart = output.Length;
        var members = new List<Member>();

        // Each member is emitted as "name":value followed by a comma, so that a member is one movable segment.
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            int offset = output.Length;
            CanonicalJsonRejection rejection =
                CanonicalString.Write(reader.ValueSpan, reader.ValueIsEscaped, output, out string name);
            if (rejection != CanonicalJsonRejection.None)
            {
                return rejection;
            }

            output.Append((byte)':');
            if (!reader.Read())
            {
                return CanonicalJsonRejection.InvalidJson;
            }

            rejection = Write(ref reader, output, depth);
            if (rejection != CanonicalJsonRejection.None)
            {
                return rejection;
            }

            output.Append((byte)',');
            members.Add(new Member(name, offset, output.Length - offset));
        }

        if (members.Count == 0)
        {
            output.Append((byte)'}');
            return CanonicalJsonRejection.None;
        }

        if (!SortMembers(members, output, membersStart))
        {
            return CanonicalJsonRejection.DuplicateMember;
        }

        // The final member's trailing comma becomes the closing brace.
        output.Region(output.Length - 1, 1)[0] = (byte)'}';
        return CanonicalJsonRejection.None;
    }

    /// <summary>Orders the emitted members by name (UTF-16 code units, rule 3). Returns false on a duplicate name.</summary>
    private static bool SortMembers(List<Member> members, CanonicalBuffer output, int membersStart)
    {
        bool sorted = true;
        for (int i = 1; i < members.Count; i++)
        {
            int order = string.CompareOrdinal(members[i - 1].Name, members[i].Name);
            if (order == 0)
            {
                return false;
            }

            sorted &= order < 0;
        }

        if (sorted)
        {
            return true;
        }

        members.Sort(static (left, right) => string.CompareOrdinal(left.Name, right.Name));
        for (int i = 1; i < members.Count; i++)
        {
            if (string.Equals(members[i - 1].Name, members[i].Name, StringComparison.Ordinal))
            {
                return false;
            }
        }

        int length = output.Length - membersStart;
        byte[] scratch = ArrayPool<byte>.Shared.Rent(length);
        try
        {
            output.Region(membersStart, length).CopyTo(scratch);
            Span<byte> target = output.Region(membersStart, length);
            int written = 0;
            foreach (Member member in members)
            {
                scratch.AsSpan(member.Offset - membersStart, member.Length).CopyTo(target[written..]);
                written += member.Length;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(scratch);
        }

        return true;
    }

    private readonly record struct Member(string Name, int Offset, int Length);
}
