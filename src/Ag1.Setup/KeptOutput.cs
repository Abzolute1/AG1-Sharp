using System.Text;
using Ag1.Cli.Setup;

namespace Ag1.Setup;

/// <summary>What <see cref="SetupRun"/> wrote, kept for the window: its errors are the failure page's reason, word for word.</summary>
internal sealed class KeptOutput : ISetupOutput
{
    private readonly Lock _gate = new();
    private readonly StringBuilder _output = new();
    private readonly StringBuilder _errors = new();

    /// <summary>Everything written to standard output.</summary>
    public string Output
    {
        get
        {
            lock (_gate)
            {
                return _output.ToString();
            }
        }
    }

    /// <summary>Everything written to standard error.</summary>
    public string Errors
    {
        get
        {
            lock (_gate)
            {
                return _errors.ToString();
            }
        }
    }

    public void Write(string text)
    {
        lock (_gate)
        {
            _output.Append(text);
        }
    }

    public void WriteError(string text)
    {
        lock (_gate)
        {
            _errors.Append(text);
        }
    }
}
