namespace Ag1.Analyzers.Tests.Analyzers;

public sealed class AG1002Tests
{
    private static readonly SingleUseStoredAnalyzer Analyzer = new();

    [Fact]
    public Task Fields_and_properties_are_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public sealed class Holder
        {
            private static Token? s_shared;
            private Token? _field;
            private Token _initialized = Token.Issue(); // expect:AG1002
            public Token? Property { get; set; }
            public Token Initialized { get; } = Token.Issue(); // expect:AG1002

            public void Store(Token token)
            {
                _field = token; // expect:AG1002
                s_shared = token; // expect:AG1002
                Property = token; // expect:AG1002
                _field ??= Token.Issue(); // expect:AG1002
            }
        }
        """);

    [Fact]
    public Task Arrays_collections_and_tuples_are_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public static class Stores
        {
            public static void Run(Token token, Token[] array, List<Token> list, Dictionary<string, Token> map, Queue<object> queue)
            {
                array[0] = token; // expect:AG1002
                list[0] = token; // expect:AG1002
                map["k"] = token; // expect:AG1002
                list.Add(token); // expect:AG1002
                queue.Enqueue(token); // expect:AG1002
                var fresh = new[] { Token.Issue() }; // expect:AG1002
                List<Token> expression = [token]; // expect:AG1002
                var pair = (token, 1); // expect:AG1002
                var initialized = new List<Token> { token }; // expect:AG1002
            }
        }
        """);

    [Fact]
    public Task Captures_are_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public static class Captures
        {
            public static Action Lambda(Token token) => () => Sink.Look(token); // expect:AG1002

            public static void LocalFunction()
            {
                Token token = Token.Issue();
                void Inner() => Sink.Look(token); // expect:AG1002
                Inner();
            }

            public static void Nested(Token token)
            {
                Action outer = () =>
                {
                    Token inside = Token.Issue();
                    Action inner = () => Sink.Look(inside); // expect:AG1002
                    Sink.Look(token); // expect:AG1002
                };
            }
        }
        """);

    [Fact]
    public Task Object_initializers_and_primary_constructors_are_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public sealed class Bag
        {
            public Token? Slot { get; set; }
        }

        public sealed class Primary(Token token) // expect:AG1002
        {
            public int Peek() => token.Peek();
        }

        public static class Build
        {
            public static Bag Make(Token token) => new() { Slot = token }; // expect:AG1002
            public static object Anonymous(Token token) => new { Slot = token }; // expect:AG1002
        }
        """);

    [Fact]
    public Task A_custodian_may_hold_and_capture() => AnalyzerHarness.VerifyAsync(Analyzer, """
        [TicketCustodian]
        public sealed class Custodian(Token primary)
        {
            private static Token? s_shared;
            private readonly List<Token> _list = new();
            private Token _field = Token.Issue();
            public Token? Property { get; set; }

            public void Store(Token token)
            {
                _field = token;
                s_shared = token;
                Property = token;
                _list.Add(token);
                Action capture = () => Sink.Look(token);
                var pair = (token, primary);
            }
        }

        public static class Outside
        {
            public static void Fill(Custodian custodian, Token token) => custodian.Property = token;
        }
        """);

    [Fact]
    public Task Straight_line_flow_is_clean() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public static class Flow
        {
            public static void Run()
            {
                Token token = Token.Issue();
                Sink.Look(token);
                token.Use();
            }

            public static Token Pass() => Token.Issue();

            public static void Lambdas()
            {
                Action<Token> own = static token => token.Use();
                Func<Token> make = static () => Token.Issue();
                Action local = static () =>
                {
                    Token inside = Token.Issue();
                    inside.Use();
                };
            }
        }
        """);

    [Fact]
    public Task Ordinary_values_are_clean() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public sealed class Ordinary
        {
            private readonly List<string> _names = new();
            private string _name = "x";

            public void Store(string name)
            {
                _name = name;
                _names.Add(name);
                var pair = (name, 1);
                Action capture = () => Console.WriteLine(name + _name);
            }
        }
        """);
}
