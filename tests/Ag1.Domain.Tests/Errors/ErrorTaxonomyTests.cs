using System.Reflection;
using Ag1.Domain.Canonical;
using Ag1.Domain.Errors;

namespace Ag1.Domain.Tests.Errors;

public sealed class ErrorTaxonomyTests
{
    // The five standard constructors of each exception type, called directly: no reflection activation (§10.3).
    private static readonly Dictionary<string, Constructors> Makers = new(StringComparer.Ordinal)
    {
        [nameof(Ag1Exception)] = new(() => new Ag1Exception(), m => new Ag1Exception(m), (m, i) => new Ag1Exception(m, i), (c, m) => new Ag1Exception(c, m), (c, m, i) => new Ag1Exception(c, m, i)),
        [nameof(MalformedValueException)] = new(() => new MalformedValueException(), m => new MalformedValueException(m), (m, i) => new MalformedValueException(m, i), (c, m) => new MalformedValueException(c, m), (c, m, i) => new MalformedValueException(c, m, i)),
        [nameof(AuthorityException)] = new(() => new AuthorityException(), m => new AuthorityException(m), (m, i) => new AuthorityException(m, i), (c, m) => new AuthorityException(c, m), (c, m, i) => new AuthorityException(c, m, i)),
        [nameof(JournalException)] = new(() => new JournalException(), m => new JournalException(m), (m, i) => new JournalException(m, i), (c, m) => new JournalException(c, m), (c, m, i) => new JournalException(c, m, i)),
        [nameof(BlobException)] = new(() => new BlobException(), m => new BlobException(m), (m, i) => new BlobException(m, i), (c, m) => new BlobException(c, m), (c, m, i) => new BlobException(c, m, i)),
        [nameof(CanonicalJsonException)] = new(() => new CanonicalJsonException(), m => new CanonicalJsonException(m), (m, i) => new CanonicalJsonException(m, i), (c, m) => new CanonicalJsonException(c, m), (c, m, i) => new CanonicalJsonException(c, m, i)),
        [nameof(ToolException)] = new(() => new ToolException(), m => new ToolException(m), (m, i) => new ToolException(m, i), (c, m) => new ToolException(c, m), (c, m, i) => new ToolException(c, m, i)),
        [nameof(ProviderException)] = new(() => new ProviderException(), m => new ProviderException(m), (m, i) => new ProviderException(m, i), (c, m) => new ProviderException(c, m), (c, m, i) => new ProviderException(c, m, i)),
    };

    public static TheoryData<string> ExceptionTypes => [.. Makers.Keys];

    [Fact]
    public void There_are_eleven_classes_and_the_default_is_bug()
    {
        Assert.Equal(11, Enum.GetValues<ErrorClass>().Length);
        Assert.Equal(ErrorClass.Bug, default(ErrorClass));
    }

    [Fact]
    public void Every_catalogued_code_is_well_formed_and_unique()
    {
        ErrorCode[] codes = [.. typeof(ErrorCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(static field => (ErrorCode)field.GetValue(null)!)];

        Assert.True(codes.Length >= 40);
        Assert.Equal(codes.Length, codes.Select(static c => c.Value).Distinct(StringComparer.Ordinal).Count());
        Assert.All(codes, static code => Assert.Matches("^AG1-[A-Z]{2,4}-[0-9]{3}$", code.Value));
    }

    [Theory]
    [InlineData("AG1-JRN-1")]
    [InlineData("AG1-jrn-001")]
    [InlineData("AG2-JRN-001")]
    [InlineData("AG1-J-001")]
    [InlineData("AG1-JOURNAL-001")]
    [InlineData("AG1-JRN-0001")]
    [InlineData("AG1-JRN-00a")]
    [InlineData("")]
    public void Malformed_codes_cannot_be_created(string value) =>
        Assert.Throws<ArgumentException>(() => new ErrorCode(value, ErrorClass.Bug));

    [Fact]
    public void A_default_code_is_the_unspecified_bug()
    {
        ErrorCode code = default;

        Assert.Equal(ErrorCodes.Unspecified.Value, code.Value);
        Assert.Equal(ErrorClass.Bug, code.Class);
        Assert.Equal("AG1-GEN-001", code.ToString());
    }

    [Fact]
    public void Classes_follow_the_recovery_matrix()
    {
        Assert.Equal(ErrorClass.Fenced, ErrorCodes.JournalFenced.Class);
        Assert.Equal(ErrorClass.Fenced, ErrorCodes.TicketFenced.Class);
        Assert.Equal(ErrorClass.Conflict, ErrorCodes.ConcurrencyConflict.Class);
        Assert.Equal(ErrorClass.Integrity, ErrorCodes.HashChainBroken.Class);
        Assert.Equal(ErrorClass.Integrity, ErrorCodes.BlobDigestMismatch.Class);
        Assert.Equal(ErrorClass.Integrity, ErrorCodes.JournalSchemaTooNew.Class);
        Assert.Equal(ErrorClass.Bug, ErrorCodes.IllegalTransition.Class);
        Assert.Equal(ErrorClass.Policy, ErrorCodes.TicketExpired.Class);
        Assert.Equal(ErrorClass.Validation, ErrorCodes.CanonicalDuplicateMember.Class);
        Assert.Equal(ErrorClass.Capacity, ErrorCodes.BlobTooLarge.Class);
    }

    /// <summary>design spec §7.6, "Host-mediated egress": the twelve codes, their names and their classes.</summary>
    [Theory]
    [InlineData(nameof(ErrorCodes.EgressNotInOperation), "AG1-EGR-001", ErrorClass.Policy)]
    [InlineData(nameof(ErrorCodes.EgressOutsideOperation), "AG1-EGR-002", ErrorClass.Policy)]
    [InlineData(nameof(ErrorCodes.EgressSchemeDenied), "AG1-EGR-003", ErrorClass.Policy)]
    [InlineData(nameof(ErrorCodes.EgressAddressLiteral), "AG1-EGR-004", ErrorClass.Policy)]
    [InlineData(nameof(ErrorCodes.EgressPrivateAddress), "AG1-EGR-005", ErrorClass.Policy)]
    [InlineData(nameof(ErrorCodes.EgressNotAllowed), "AG1-EGR-006", ErrorClass.Policy)]
    [InlineData(nameof(ErrorCodes.EgressLimitExceeded), "AG1-EGR-007", ErrorClass.Policy)]
    [InlineData(nameof(ErrorCodes.EgressNameNotResolved), "AG1-EGR-008", ErrorClass.External)]
    [InlineData(nameof(ErrorCodes.EgressConnectFailed), "AG1-EGR-009", ErrorClass.External)]
    [InlineData(nameof(ErrorCodes.EgressTransferFailed), "AG1-EGR-010", ErrorClass.External)]
    [InlineData(nameof(ErrorCodes.EgressRequestInvalid), "AG1-EGR-011", ErrorClass.Validation)]
    [InlineData(nameof(ErrorCodes.EgressNameNotPublic), "AG1-EGR-012", ErrorClass.Policy)]
    public void The_egress_codes_are_the_twelve_the_plan_names(string name, string value, ErrorClass errorClass)
    {
        var code = (ErrorCode)typeof(ErrorCodes).GetField(name, BindingFlags.Public | BindingFlags.Static)!.GetValue(null)!;

        Assert.Equal(value, code.Value);
        Assert.Equal(errorClass, code.Class);
        Assert.Equal(12, typeof(ErrorCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Count(static field => field.Name.StartsWith("Egress", StringComparison.Ordinal)));
    }

    [Theory]
    [MemberData(nameof(ExceptionTypes))]
    public void Every_exception_type_has_the_standard_constructors(string type)
    {
        var inner = new InvalidOperationException("cause");
        Constructors make = Makers[type];

        Ag1Exception plain = make.Plain();
        Ag1Exception withMessage = make.WithMessage("message");
        Ag1Exception withInner = make.WithInner("message", inner);
        Ag1Exception withCode = make.WithCode(ErrorCodes.JournalFenced, "fenced");
        Ag1Exception withCodeAndInner = make.WithCodeAndInner(ErrorCodes.JournalFenced, "fenced", inner);

        Assert.False(string.IsNullOrEmpty(plain.Message));
        Assert.Equal("message", withMessage.Message);
        Assert.Same(inner, withInner.InnerException);
        Assert.Equal(ErrorCodes.JournalFenced, withCode.Code);
        Assert.Equal(ErrorClass.Fenced, withCode.Class);
        Assert.Same(inner, withCodeAndInner.InnerException);
        Assert.Equal(ErrorCodes.JournalFenced, withCodeAndInner.Code);
    }

    [Fact]
    public void An_error_without_a_code_is_a_bug()
    {
        Assert.Equal(ErrorClass.Bug, new Ag1Exception("x").Class);
        Assert.Equal(ErrorCodes.Unspecified, new JournalException().Code);
    }

    [Fact]
    public void Canonical_rejections_map_to_their_own_codes()
    {
        foreach (CanonicalJsonRejection rejection in Enum.GetValues<CanonicalJsonRejection>())
        {
            if (rejection == CanonicalJsonRejection.None)
            {
                Assert.Throws<ArgumentOutOfRangeException>(() => new CanonicalJsonException(rejection));
                continue;
            }

            var error = new CanonicalJsonException(rejection);

            Assert.Equal(rejection, error.Rejection);
            Assert.Equal(ErrorClass.Validation, error.Class);
            Assert.StartsWith("AG1-CJ-", error.Code.Value, StringComparison.Ordinal);
        }

        Assert.Equal(CanonicalJsonRejection.InvalidJson, new CanonicalJsonException().Rejection);
        Assert.Equal(CanonicalJsonRejection.InvalidJson, new CanonicalJsonException("m").Rejection);
        Assert.Equal(CanonicalJsonRejection.InvalidJson, new CanonicalJsonException(ErrorCodes.JournalFenced, "m").Rejection);
    }

    /// <summary>The five standard constructors of one exception type.</summary>
    private sealed record Constructors(
        Func<Ag1Exception> Plain,
        Func<string, Ag1Exception> WithMessage,
        Func<string, Exception, Ag1Exception> WithInner,
        Func<ErrorCode, string, Ag1Exception> WithCode,
        Func<ErrorCode, string, Exception, Ag1Exception> WithCodeAndInner);
}
