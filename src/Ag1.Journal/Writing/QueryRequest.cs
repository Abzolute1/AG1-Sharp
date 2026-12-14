using Ag1.Journal.Reading;
using Ag1.Journal.Storage;

namespace Ag1.Journal.Writing;

/// <summary>One query of a <see cref="JournalReader"/>; the answer is the query's result, or the failure it raised.</summary>
internal sealed class QueryRequest<T>(Func<JournalTables, T> query, CancellationToken cancellationToken) : ReadRequest
{
    public TaskCompletionSource<T> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <inheritdoc />
    public override void Run(JournalTables tables)
    {
        // A caller that has given up is not answered with work done for nobody.
        if (cancellationToken.IsCancellationRequested)
        {
            Completion.TrySetCanceled(cancellationToken);
            return;
        }

        T answer;
        try
        {
            answer = ReadPath.Execute(tables, query);
        }
        catch (Exception error) when (Answer(error))
        {
            // The failure belongs to this query's caller; the journal task goes on.
            return;
        }

        Completion.TrySetResult(answer);
    }

    /// <inheritdoc />
    public override void Fail(Exception error) => Completion.TrySetException(error);

    private bool Answer(Exception error)
    {
        Completion.TrySetException(error);
        return true;
    }
}
