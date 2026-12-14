namespace Ag1.Analyzers.Tests.Analyzers;

/// <summary>
/// AG1006 (design spec §10.3, revision 11; AC-1.08): a blocking wait on a task is reported anywhere but in a
/// method named <c>Main</c>.
/// </summary>
public sealed class AG1006Tests
{
    private static readonly BlockingWaitAnalyzer Analyzer = new();

    [Fact]
    public Task Every_kind_of_blocking_wait_outside_Main_is_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public static class Blocking
        {
            public static int Result(System.Threading.Tasks.Task<int> task) => task.Result; // expect:AG1006

            public static void Waits(System.Threading.Tasks.Task task, System.Threading.CancellationToken token)
            {
                task.Wait(); // expect:AG1006
                task.Wait(5); // expect:AG1006
                task.Wait(System.TimeSpan.FromSeconds(1), token); // expect:AG1006
            }

            public static int Awaiters(System.Threading.Tasks.Task<int> task, System.Threading.Tasks.ValueTask<int> value)
            {
                task.GetAwaiter().GetResult(); // expect:AG1006
                task.ConfigureAwait(false).GetAwaiter().GetResult(); // expect:AG1006
                return value.GetAwaiter().GetResult(); // expect:AG1006
            }
        }
        """);

    [Fact]
    public Task A_lambda_inside_Main_is_a_method_of_its_own_and_is_flagged() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public static class Program
        {
            public static System.Func<int> Main(System.Threading.Tasks.Task<int> task) =>
                () => task.Result; // expect:AG1006
        }
        """);

    [Fact]
    public Task Main_may_block() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public static class Program
        {
            public static int Main(string[] args) => Run(args).GetAwaiter().GetResult();

            private static System.Threading.Tasks.Task<int> Run(string[] args) => System.Threading.Tasks.Task.FromResult(args.Length);
        }
        """);

    [Fact]
    public Task Awaiting_and_other_members_of_a_task_are_clean() => AnalyzerHarness.VerifyAsync(Analyzer, """
        public static class Awaiting
        {
            public static async System.Threading.Tasks.Task<int> Await(System.Threading.Tasks.Task<int> task) => await task;

            public static bool Done(System.Threading.Tasks.Task task) => task.IsCompleted;

            public static System.Threading.Tasks.Task All(System.Threading.Tasks.Task first, System.Threading.Tasks.Task second) =>
                System.Threading.Tasks.Task.WhenAll(first, second);

            public static int Result(Holder holder) => holder.Result;
        }

        public sealed class Holder
        {
            public int Result { get; } = 1;
        }
        """);
}
