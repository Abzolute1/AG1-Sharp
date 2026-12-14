namespace Ag1.Analyzers.Tests.Analyzers;

public sealed class AG1001Tests
{
    private static readonly SingleUseTypeShapeAnalyzer Analyzer = new();

    [Fact]
    public Task A_struct_is_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, """
        [SingleUse]
        public struct Bad // expect:AG1001
        {
        }
        """);

    [Fact]
    public Task A_record_is_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, """
        [SingleUse]
        public sealed record Bad // expect:AG1001
        {
            private Bad() { }
        }
        """);

    [Fact]
    public Task An_unsealed_class_is_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, """
        [SingleUse]
        public class Bad // expect:AG1001
        {
            private Bad() { }
        }
        """);

    [Fact]
    public Task A_public_or_implicit_constructor_is_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, """
        [SingleUse]
        public sealed class Explicit // expect:AG1001
        {
            public Explicit() { }
        }

        [SingleUse]
        public sealed class Implicit // expect:AG1001
        {
        }

        [SingleUse]
        public sealed class Internal // expect:AG1001
        {
            internal Internal(int value) { }
        }
        """);

    [Fact]
    public Task Cloneable_and_serializable_types_are_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, """
        [SingleUse]
        public sealed class Cloneable : ICloneable // expect:AG1001
        {
            private Cloneable() { }
            public object Clone() => this;
        }

        [SingleUse]
        [Serializable]
        public sealed class Serializable // expect:AG1001
        {
            private Serializable() { }
        }
        """);

    [Fact]
    public Task Every_shape_problem_of_one_type_is_reported() => AnalyzerHarness.VerifyAsync(Analyzer, """
        [SingleUse]
        public record Worst(int Value); // expect:AG1001,AG1001,AG1001
        """);

    [Fact]
    public Task A_json_serializable_attribute_naming_the_type_is_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, """
        [System.Text.Json.Serialization.JsonSerializable(typeof(Token))] // expect:AG1001
        [System.Text.Json.Serialization.JsonSerializable(typeof(List<Token>))] // expect:AG1001
        [System.Text.Json.Serialization.JsonSerializable(typeof(Token[]))] // expect:AG1001
        internal sealed class Context
        {
        }
        """);

    [Fact]
    public Task A_sealed_class_with_private_constructors_is_clean() => AnalyzerHarness.VerifyAsync(Analyzer, """
        [SingleUse]
        public sealed class Good
        {
            private Good() { }
            private Good(int value) { }
            public static Good Issue() => new();
        }
        """);

    [Fact]
    public Task Unmarked_types_of_any_shape_are_clean() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public struct PlainStruct { }
        public record PlainRecord(int Value);
        public class PlainClass : ICloneable { public object Clone() => this; }

        [System.Text.Json.Serialization.JsonSerializable(typeof(PlainRecord))]
        [System.Text.Json.Serialization.JsonSerializable(typeof(List<int>))]
        internal sealed class Context
        {
        }
        """);
}
