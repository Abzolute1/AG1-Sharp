using Ag1.Desktop.Presentation.Pages;

namespace Ag1.Desktop.Tests.Pages;

internal sealed class DelayedSettingsCalls : ISettingsCalls
{
    private string? _method;
    private TaskCompletionSource<object>? _reply;

    public bool IsOwner => true;

    public SampleSettingsCalls Calls { get; } = new();

    public TaskCompletionSource<object> Delay(string method)
    {
        _method = method;
        return _reply = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public async Task<TResponse> CallAsync<TRequest, TResponse>(string method, TRequest body, CancellationToken cancellationToken)
        where TRequest : class
        where TResponse : class
    {
        if (string.Equals(method, _method, StringComparison.Ordinal))
        {
            _method = null;
            return (TResponse)await _reply!.Task.WaitAsync(cancellationToken);
        }

        return await Calls.CallAsync<TRequest, TResponse>(method, body, cancellationToken);
    }
}
