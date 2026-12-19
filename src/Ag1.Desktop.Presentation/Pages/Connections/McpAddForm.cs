using System.Collections.ObjectModel;
using System.Text;
using System.Text.RegularExpressions;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Mcp;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Ag1.Desktop.Presentation.Pages;

/// <summary>
/// "Add a server" of Connections → MCP servers, opened in place: a program on this PC (its file, its arguments, whether it may change
/// the folder it works in, its environment) or an address (with its headers). Every check here is said in plain words before anything is
/// sent; the Host checks again and asks the owner. A secret's value never enters this form: the view hands it over once, at Add.
/// </summary>
public sealed partial class McpAddForm : ObservableObject
{
    /// <summary>The fewest characters a secret's value has; the Host could not hide a shorter one in its logs.</summary>
    public const int MinSecretLength = 8;

    private int _numbers;

    public McpAddForm() => Secrets.CollectionChanged += (_, _) => InvalidateTest();

    internal int Revision { get; private set; }

    private void InvalidateTest()
    {
        Revision++;
        LastTest = null;
    }

    /// <summary>Whether the form is open.</summary>
    [ObservableProperty]
    public partial bool IsOpen { get; set; }

    /// <summary>Whether it adds a program on this PC; an address otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SecretLabel), nameof(AddSecretWords))]
    public partial bool IsProgram { get; set; } = true;

    /// <summary>The server's name.</summary>
    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    /// <summary>The program's full path.</summary>
    [ObservableProperty]
    public partial string Program { get; set; } = string.Empty;

    /// <summary>The program's arguments, as typed on a command line.</summary>
    [ObservableProperty]
    public partial string Arguments { get; set; } = string.Empty;

    /// <summary>Whether the program may change files in the folder it works in.</summary>
    [ObservableProperty]
    public partial bool MayChangeFiles { get; set; }

    /// <summary>The address.</summary>
    [ObservableProperty]
    public partial string Address { get; set; } = string.Empty;

    /// <summary>Why it cannot be added as it is, or the Host's refusal, in plain words; empty otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    public partial string Problem { get; set; } = string.Empty;

    /// <summary>Whether it is on its way to the Host.</summary>
    [ObservableProperty]
    public partial bool IsBusy { get; set; }

    /// <summary>Whether a problem shows.</summary>
    public bool HasProblem => Problem.Length > 0;

    /// <summary>Whether a test of the server as the form describes it runs now, before it is added.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TestWords))]
    public partial bool IsTesting { get; set; }

    /// <summary>The last test of the form's server before it was added; null before any, and once the form changes.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TestWords))]
    public partial McpTestResultBody? LastTest { get; set; }

    /// <summary>The last test in words, before the server is added: "Worked. …", or what went wrong; empty before any.</summary>
    public string TestWords => IsTesting ? "Testing…" : LastTest is { } test ? McpServerRow.Said(test) : string.Empty;

    /// <summary>The folder explicitly chosen for a program test.</summary>
    [ObservableProperty]
    public partial Ag1.Domain.Ids.WorkspaceId? TestFolder { get; set; }

    partial void OnTestFolderChanged(Ag1.Domain.Ids.WorkspaceId? value) => InvalidateTest();

    partial void OnNameChanged(string value) => InvalidateTest();

    partial void OnProgramChanged(string value) => InvalidateTest();

    partial void OnArgumentsChanged(string value) => InvalidateTest();

    partial void OnAddressChanged(string value) => InvalidateTest();

    partial void OnIsProgramChanged(bool value)
    {
        // Variables and HTTP headers can share a name. A value entered for one
        // destination must never be reused when the connection type changes.
        Problem = string.Empty;
        if (Secrets.Count > 0)
        {
            Secrets.Clear();
        }
        else
        {
            InvalidateTest();
        }
    }

    partial void OnMayChangeFilesChanged(bool value) => InvalidateTest();

    /// <summary>Why the form's server cannot be tested before it is added, in plain words; null when it can.</summary>
    public string? TestBlock => Named().Count > 0
        ? "A server with a key is tested once it is added: adding it asks you where the key may go."
        : null;

    /// <summary>The environment variables or headers whose values are secrets.</summary>
    public ObservableCollection<McpSecretField> Secrets { get; } = [];

    /// <summary>What a secret's name is called here.</summary>
    public string SecretLabel => IsProgram ? "Environment variable" : "Header";

    /// <summary>The button that adds one more.</summary>
    public string AddSecretWords => IsProgram ? "Add a variable" : "Add a header";

    /// <summary>Adds an empty secret.</summary>
    public McpSecretField AddSecret()
    {
        var field = new McpSecretField(++_numbers);
        field.PropertyChanged += (_, _) => InvalidateTest();
        Secrets.Add(field);
        return field;
    }

    /// <summary>Empties the form and closes it.</summary>
    public void Reset()
    {
        (Name, Program, Arguments, Address, Problem, MayChangeFiles, IsProgram, IsOpen) = (string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, false, true, false);
        (IsTesting, LastTest, TestFolder) = (false, null, null);
        Secrets.Clear();
    }

    /// <summary>Why the form cannot be sent with <paramref name="values"/> (one per secret, in order), in plain words; null when it can.</summary>
    public string? Check(IReadOnlyList<string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        string name = Name.Trim();
        if (!McpNames.IsServerName(name))
        {
            return "Give it a short name of lower-case letters, digits, - or _, starting with a letter, such as notes.";
        }

        if (IsProgram && !Path.IsPathFullyQualified(Program.Trim().Trim('"')))
        {
            return "Choose the program with Browse, or type its full path, such as C:\\tools\\notes-server.exe.";
        }

        if (!IsProgram && !(Uri.TryCreate(Address.Trim(), UriKind.Absolute, out Uri? address) && string.Equals(address.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal) && address.UserInfo.Length == 0 && address.Fragment.Length == 0))
        {
            return "The address starts with https://, such as https://mcp.example.com/mcp.";
        }

        if (IsProgram && !TrySplit(Arguments, out _))
        {
            return "Close the double quote in the program arguments.";
        }

        if (values.Count != Secrets.Count)
        {
            return "The secret fields changed. Check their names and enter the values again.";
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < Secrets.Count; index++)
        {
            string secretName = Secrets[index].Name.Trim();
            string value = values[index].Trim();
            if (secretName.Length == 0 && value.Length == 0)
            {
                continue;
            }

            if (IsProgram ? !VariableName().IsMatch(secretName) || secretName.StartsWith("AG1S_", StringComparison.OrdinalIgnoreCase) : !HeaderName().IsMatch(secretName))
            {
                return IsProgram
                    ? "A variable's name is letters, digits and _, starting with a letter or _, such as API_TOKEN."
                    : "A header's name is one word of letters, digits and -, such as Authorization.";
            }

            if (!names.Add(Reference(Secrets[index])))
            {
                return $"Use {secretName} only once. Names that differ only by case share a key.";
            }

            if (value.Length < MinSecretLength)
            {
                return $"The value of {secretName} is at least {MinSecretLength} characters. Paste it again.";
            }
        }

        return null;
    }

    /// <summary>The vault's name for the secret <paramref name="field"/> of the server named in the form.</summary>
    public string Reference(McpSecretField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        var name = new StringBuilder("mcp.").Append(Name.Trim()).Append('.');
        foreach (char c in field.Name.Trim().ToLowerInvariant())
        {
            name.Append(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-' or '_' ? c : '-');
        }

        return name.ToString();
    }

    /// <summary>The secrets to keep: each one named, with its value's place in what the view hands over.</summary>
    public IReadOnlyList<(McpSecretField Field, int Index)> Named() =>
        [.. Secrets.Select(static (field, index) => (field, index)).Where(static pair => pair.field.Name.Trim().Length > 0)];

    /// <summary>The registration the form describes, its secrets named by their vault references.</summary>
    public McpRegisterBody Body(IReadOnlyDictionary<McpSecretField, string>? references = null)
    {
        string Ref(McpSecretField field) => references is null ? Reference(field) : references[field];
        string name = Name.Trim();
        IReadOnlyList<(McpSecretField Field, int Index)> named = Named();
        if (IsProgram)
        {
            var variables = named.ToDictionary(pair => pair.Field.Name.Trim(), pair => Ref(pair.Field), StringComparer.Ordinal);
            return new McpRegisterBody(Stdio: new McpStdioBody(name, Program.Trim().Trim('"'), Split(Arguments), variables.Count == 0 ? null : variables, MayChangeFiles ? "T2" : "T1"));
        }

        McpHeaderBody[] headers = [.. named.Select(pair => new McpHeaderBody(pair.Field.Name.Trim(), Ref(pair.Field)))];
        return new McpRegisterBody(Http: new McpHttpBody(name, Address.Trim(), headers.Length == 0 ? null : headers));
    }

    /// <summary>Splits arguments as a command line does: at spaces, except within double quotes, which are taken off.</summary>
    public static IReadOnlyList<string> Split(string arguments) =>
        TrySplit(arguments, out List<string> parts) ? parts : throw new ArgumentException("Unclosed quote.", nameof(arguments));

    private static bool TrySplit(string line, out List<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(line);
        arguments = new List<string>();
        var current = new StringBuilder();
        bool quoted = false;
        bool any = false;
        for (int index = 0; index < line.Length; index++)
        {
            char character = line[index];
            if (character == '\\')
            {
                int run = 1;
                while (index + run < line.Length && line[index + run] == '\\')
                {
                    run++;
                }

                bool beforeQuote = index + run < line.Length && line[index + run] == '"';
                current.Append('\\', beforeQuote ? run / 2 : run);
                index += run - 1;
                if (beforeQuote && run % 2 == 1)
                {
                    current.Append('"');
                    index++;
                }

                any = true;
            }
            else if (character == '"')
            {
                if (quoted && index + 1 < line.Length && line[index + 1] == '"')
                {
                    current.Append('"');
                    index++;
                }
                else
                {
                    quoted = !quoted;
                }

                any = true;
            }
            else if (!quoted && char.IsWhiteSpace(character))
            {
                if (any)
                {
                    arguments.Add(current.ToString());
                    current.Clear();
                    any = false;
                }
            }
            else
            {
                current.Append(character);
                any = true;
            }
        }

        if (any)
        {
            arguments.Add(current.ToString());
        }

        return !quoted;
    }

    [GeneratedRegex(@"\A[A-Za-z_][A-Za-z0-9_]{0,63}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex VariableName();

    [GeneratedRegex(@"\A[!#$%&'*+.^_`|~0-9A-Za-z-]{1,64}\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex HeaderName();
}
