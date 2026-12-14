namespace Ag1.Analyzers.Tests.Analyzers;

public sealed class AG1004Tests
{
    private static readonly SingleUseAliasedAnalyzer Analyzer = new();

    [Fact]
    public Task A_second_variable_is_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public static class Aliases
        {
            public static void Declare(Token token)
            {
                var copy = token; // expect:AG1004
                Token typed = token; // expect:AG1004
                object boxed = token; // expect:AG1004
            }

            public static void Assign(Token token)
            {
                Token other = Token.Issue();
                other = token; // expect:AG1004
            }
        }
        """);

    [Fact]
    public Task One_value_for_two_parameters_is_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public sealed class Pair
        {
            public Pair(object first, object second) { }
        }

        public static class Twice
        {
            public static void Call(Token token)
            {
                Sink.Two(token, token); // expect:AG1004
            }

            public static Pair Create(Token token) => new(token, token); // expect:AG1004
        }
        """);

    [Fact]
    public Task Returning_after_a_consuming_use_is_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public static class Returns
        {
            public static Token AfterMethod(Token token)
            {
                token.Use();
                return token; // expect:AG1004
            }

            public static object AfterArgument()
            {
                Token token = Token.Issue();
                Sink.Take(token);
                return token; // expect:AG1004
            }
        }
        """);

    [Fact]
    public Task Fresh_values_and_single_passes_are_clean() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public static class Fresh
        {
            public static void Run()
            {
                var token = Token.Issue();
                Token other = Token.Issue();
                Sink.Two(token, other);
                Sink.Look(token);
                Sink.Look(token);
            }
        }
        """);

    [Fact]
    public Task Returning_an_unconsumed_value_is_clean() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public static class Returns
        {
            public static Token Forward(Token token)
            {
                Sink.Look(token);
                return token;
            }

            public static Token Make()
            {
                Token token = Token.Issue();
                return token;
            }
        }
        """);

    [Fact]
    public Task Ordinary_values_are_clean() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public static class Ordinary
        {
            public static string Run(string name)
            {
                var copy = name;
                string other = copy;
                other = name;
                Console.WriteLine(string.Concat(name, name));
                return name;
            }
        }
        """);
}
