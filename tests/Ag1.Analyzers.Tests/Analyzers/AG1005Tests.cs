namespace Ag1.Analyzers.Tests.Analyzers;

public sealed class AG1005Tests
{
    private const string LoggerMessageAttribute = """
        namespace Microsoft.Extensions.Logging
        {
            [AttributeUsage(AttributeTargets.Method)]
            public sealed class LoggerMessageAttribute : Attribute
            {
                public string Message { get; set; } = "";
            }
        }

        """;

    private static readonly SecretEscapesAnalyzer Analyzer = new();

    [Fact]
    public Task A_json_serializable_attribute_naming_a_secret_is_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, """
        [System.Text.Json.Serialization.JsonSerializable(typeof(ApiKey))] // expect:AG1005
        [System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, ApiKey>))] // expect:AG1005
        internal sealed class Context
        {
        }
        """);

    [Fact]
    public Task A_logger_message_parameter_is_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, LoggerMessageAttribute + """
        internal static partial class Log
        {
            [Microsoft.Extensions.Logging.LoggerMessage(Message = "key {key}")]
            public static void Key(
                string name,
                ApiKey key) // expect:AG1005
            {
            }

            [Microsoft.Extensions.Logging.LoggerMessage(Message = "keys {keys}")]
            public static void Keys(
                ApiKey[] keys) // expect:AG1005
            {
            }
        }
        """);

    [Fact]
    public Task An_interpolation_hole_is_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public static class Format
        {
            public static string Describe(ApiKey key, string name) =>
                $"{name}: {key}"; // expect:AG1005

            public static string Aligned(ApiKey key) =>
                $"{key,10}"; // expect:AG1005
        }
        """);

    [Fact]
    public Task A_to_string_that_reveals_state_is_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, """
        [Secret]
        public sealed class Leaky
        {
            private readonly string _value = "v";

            public override string ToString() => _value; // expect:AG1005
        }

        [Secret]
        public sealed class Conditional
        {
            private readonly string _value = "v";

            public override string ToString()
            {
                if (_value.Length > 3)
                {
                    return "[secret]";
                }

                return _value[..1]; // expect:AG1005
            }
        }
        """);

    [Fact]
    public Task A_secret_record_with_the_generated_to_string_is_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, """
        [Secret]
        public sealed record Credentials(string User, string Password); // expect:AG1005
        """);

    [Fact]
    public Task A_constant_to_string_is_clean() => AnalyzerHarness.VerifyAsync(Analyzer, """
        [Secret]
        public sealed class Sealed
        {
            private const string Mask = "[secret]";

            public override string ToString() => Mask;
        }

        [Secret]
        public sealed record Credentials(string User, string Password)
        {
            public override string ToString() => "[credentials]";
        }
        """);

    [Fact]
    public Task Passing_a_secret_without_formatting_it_is_clean() => AnalyzerHarness.VerifyAsync(Analyzer, LoggerMessageAttribute + """
        public static class Use
        {
            public static int Length(ApiKey key, string name) => $"{name}".Length + (key is null ? 0 : 1);

            public static void Forward(ApiKey key) => Consume(key);

            private static void Consume(ApiKey key) { }
        }

        internal static partial class Log
        {
            [Microsoft.Extensions.Logging.LoggerMessage(Message = "name {name}")]
            public static void Name(string name) { }

            public static void NotALoggerMessage(ApiKey key) { }
        }
        """);

    [Fact]
    public Task Ordinary_types_are_clean() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public sealed record Person(string Name)
        {
            public override string ToString() => Name;
        }

        [System.Text.Json.Serialization.JsonSerializable(typeof(Person))]
        internal sealed class Context
        {
            public static string Describe(Person person) => $"{person}";
        }
        """);
}
