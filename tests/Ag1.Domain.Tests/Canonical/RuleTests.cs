using System.Text;
using Ag1.Domain.Canonical;
using Ag1.Domain.Errors;

namespace Ag1.Domain.Tests.Canonical;

public sealed class RuleTests
{
    [Fact]
    public void Exactly_one_mebibyte_is_accepted_and_one_byte_more_is_rejected()
    {
        byte[] atLimit = StringOfTotalLength(CanonicalJson.MaxInputBytes);
        byte[] overLimit = StringOfTotalLength(CanonicalJson.MaxInputBytes + 1);

        Assert.Equal(atLimit, CanonicalJson.Canonicalize(atLimit));
        Assert.False(CanonicalJson.TryCanonicalize(overLimit, out _, out CanonicalJsonRejection rejection));
        Assert.Equal(CanonicalJsonRejection.TooLarge, rejection);
    }

    [Fact]
    public void Size_is_checked_before_anything_else()
    {
        byte[] oversizedGarbage = new byte[CanonicalJson.MaxInputBytes + 1];
        oversizedGarbage.AsSpan().Fill(0xFF);
        oversizedGarbage[0] = 0xEF;
        oversizedGarbage[1] = 0xBB;
        oversizedGarbage[2] = 0xBF;

        Assert.False(CanonicalJson.TryCanonicalize(oversizedGarbage, out _, out CanonicalJsonRejection rejection));
        Assert.Equal(CanonicalJsonRejection.TooLarge, rejection);
    }

    [Fact]
    public void A_byte_order_mark_is_reported_before_invalid_utf8()
    {
        byte[] input = [0xEF, 0xBB, 0xBF, 0xFF];

        Assert.False(CanonicalJson.TryCanonicalize(input, out _, out CanonicalJsonRejection rejection));
        Assert.Equal(CanonicalJsonRejection.ByteOrderMark, rejection);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(63)]
    [InlineData(64)]
    public void Nesting_up_to_sixty_four_is_accepted(int depth)
    {
        byte[] arrays = Encoding.ASCII.GetBytes(new string('[', depth) + new string(']', depth));

        Assert.Equal(arrays, CanonicalJson.Canonicalize(arrays));
    }

    [Theory]
    [InlineData(65)]
    [InlineData(66)]
    [InlineData(200)]
    [InlineData(5000)]
    public void Nesting_beyond_sixty_four_is_too_deep(int depth)
    {
        byte[] arrays = Encoding.ASCII.GetBytes(new string('[', depth) + new string(']', depth));
        byte[] objects = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("{\"a\":", depth)) + "0" + new string('}', depth));

        Assert.Equal(CanonicalJsonRejection.TooDeep, Reject(arrays));
        Assert.Equal(CanonicalJsonRejection.TooDeep, Reject(objects));
    }

    [Fact]
    public void Unclosed_nesting_at_the_limit_is_invalid_json_not_too_deep()
    {
        byte[] unclosed = Encoding.ASCII.GetBytes(new string('[', 64));

        Assert.Equal(CanonicalJsonRejection.InvalidJson, Reject(unclosed));
    }

    [Fact]
    public void The_exception_names_the_reason_and_is_a_validation_error()
    {
        CanonicalJsonException error = Assert.Throws<CanonicalJsonException>(() => CanonicalJson.Canonicalize("{\"a\":1,\"a\":1}"u8));

        Assert.Equal(CanonicalJsonRejection.DuplicateMember, error.Rejection);
        Assert.Equal(ErrorCodes.CanonicalDuplicateMember, error.Code);
        Assert.Equal(ErrorClass.Validation, error.Class);
    }

    [Fact]
    public void Numbers_that_are_equal_as_values_stay_different_as_bytes()
    {
        byte[] integer = CanonicalJson.Canonicalize("1"u8);
        byte[] fraction = CanonicalJson.Canonicalize("1.0"u8);
        byte[] exponent = CanonicalJson.Canonicalize("1e0"u8);

        Assert.NotEqual(integer, fraction);
        Assert.NotEqual(fraction, exponent);
        Assert.NotEqual(integer, exponent);
    }

    /// <summary>
    /// The canonical form denotes the same values as what was written: a number keeps the very token it was
    /// written with, however large, however small, with or without an exponent, and a negative zero stays one.
    /// What a tool is bound to and what it is given are the canonical bytes, so nothing between the model and
    /// the tool can turn one number into another.
    /// </summary>
    [Theory]
    [InlineData("12345678901234567890123456789012345678901234567890")]
    [InlineData("-9223372036854775809")]
    [InlineData("18446744073709551616")]
    [InlineData("9007199254740993")]
    [InlineData("0.1")]
    [InlineData("1.0")]
    [InlineData("0.30000000000000004")]
    [InlineData("3.14159265358979323846264338327950288419716939937510")]
    [InlineData("1e400")]
    [InlineData("1E-400")]
    [InlineData("-1.5e+10")]
    [InlineData("6.02214076E23")]
    [InlineData("0e0")]
    [InlineData("-0")]
    [InlineData("-0.0")]
    [InlineData("-0e-0")]
    public void A_number_keeps_the_token_it_was_written_with(string number)
    {
        string written = $"{{ \"b\" : [ {number} , {{ \"n\":{number} }} ],\n \"a\":{number} }}";

        string canonical = Encoding.UTF8.GetString(CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(written)));

        Assert.Equal($"{{\"a\":{number},\"b\":[{number},{{\"n\":{number}}}]}}", canonical);
        Assert.Equal(canonical, Encoding.UTF8.GetString(CanonicalJson.Canonicalize(Encoding.UTF8.GetBytes(canonical))));
    }

    [Fact]
    public void Two_spellings_of_the_same_values_have_one_canonical_form_and_a_different_number_token_has_another()
    {
        byte[] one = CanonicalJson.Canonicalize("""{ "path" : "a.txt" , "limit" : 100 }"""u8);
        byte[] other = CanonicalJson.Canonicalize("{\"limit\":100,\n\"path\":\"a\\u002etxt\"}"u8);
        byte[] spelledOtherwise = CanonicalJson.Canonicalize("""{"limit":1e2,"path":"a.txt"}"""u8);

        Assert.Equal(one, other);
        Assert.NotEqual(one, spelledOtherwise);
    }

    [Fact]
    public void A_large_object_with_many_members_is_sorted()
    {
        string[] names = [.. Enumerable.Range(0, 2_000).Select(static i => $"k{(i * 7919) % 2_000:D4}")];
        byte[] input = Encoding.ASCII.GetBytes("{" + string.Join(",", names.Select(static n => $"\"{n}\":0")) + "}");
        string expected = "{" + string.Join(",", names.Order(StringComparer.Ordinal).Select(static n => $"\"{n}\":0")) + "}";

        Assert.Equal(expected, Encoding.ASCII.GetString(CanonicalJson.Canonicalize(input)));
    }

    private static CanonicalJsonRejection Reject(byte[] input)
    {
        Assert.False(CanonicalJson.TryCanonicalize(input, out _, out CanonicalJsonRejection rejection));
        return rejection;
    }

    private static byte[] StringOfTotalLength(int length)
    {
        byte[] bytes = new byte[length];
        bytes.AsSpan().Fill((byte)'a');
        bytes[0] = (byte)'"';
        bytes[^1] = (byte)'"';
        return bytes;
    }
}
