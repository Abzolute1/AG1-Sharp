namespace Ag1.Analyzers.Tests.Analyzers;

public sealed class AG1003Tests
{
    private static readonly UseAfterConsumeAnalyzer Analyzer = new();

    [Fact]
    public Task A_read_after_a_consuming_method_is_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public static class Reuse
        {
            public static void Run()
            {
                Token token = Token.Issue();
                token.Use();
                token.Use(); // expect:AG1003
                Sink.Look(token); // expect:AG1003
                int peek = token.Peek(); // expect:AG1003
            }
        }
        """);

    [Fact]
    public Task A_read_after_a_consuming_argument_is_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public static class Reuse
        {
            public static void Run(Token token)
            {
                Sink.Take(token);
                Sink.Take(token); // expect:AG1003
            }

            public static void Mixed(Token token)
            {
                Sink.Take((token));
                token.Use(); // expect:AG1003
            }
        }
        """);

    [Fact]
    public Task Source_order_is_conservative_across_branches() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public static class Branches
        {
            public static void Run(Token token, bool flag)
            {
                if (flag)
                {
                    token.Use();
                }
                else
                {
                    token.Use(); // expect:AG1003
                }
            }
        }
        """);

    [Fact]
    public Task Consuming_inside_a_loop_or_function_is_flagged_when_declared_outside() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public static class Repeats
        {
            public static void Loop(Token token)
            {
                for (int i = 0; i < 2; i++)
                {
                    token.Use(); // expect:AG1003
                }
            }

            public static void While()
            {
                Token token = Token.Issue();
                while (true)
                {
                    Sink.Take(token); // expect:AG1003
                }
            }

            public static Action Lambda(Token token) => () => token.Use(); // expect:AG1003

            public static void LocalFunction(Token token)
            {
                void Inner() => Sink.Take(token); // expect:AG1003
                Inner();
            }
        }
        """);

    [Fact]
    public Task One_consuming_use_is_clean() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public static class Once
        {
            public static void Method()
            {
                Token token = Token.Issue();
                Sink.Look(token);
                int peek = token.Peek();
                token.Use();
            }

            public static void Argument(Token token)
            {
                Sink.Look(token);
                Sink.Take(token);
            }

            public static void TwoTokens(Token first, Token second)
            {
                first.Use();
                second.Use();
            }
        }
        """);

    [Fact]
    public Task Consuming_a_variable_declared_inside_the_loop_or_function_is_clean() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public static class Scoped
        {
            public static void Loop()
            {
                for (int i = 0; i < 2; i++)
                {
                    Token token = Token.Issue();
                    token.Use();
                }
            }

            public static void ForEach(IEnumerable<Token> tokens)
            {
                foreach (Token token in tokens)
                {
                    Sink.Take(token);
                }
            }

            public static Action<Token> Lambda() => static token => token.Use();
        }
        """);

    [Fact]
    public Task Writes_and_non_consuming_calls_are_clean() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public static class Other
        {
            public static void Reassign()
            {
                Token token = Token.Issue();
                token.Use();
                token = Token.Issue();
            }

            public static void NeverConsumed(Token token)
            {
                Sink.Look(token);
                Sink.Look(token);
                _ = token.Peek();
            }
        }
        """);
}
