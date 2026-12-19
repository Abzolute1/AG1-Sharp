using Ag1.Contracts.Ipc;
using Ag1.Desktop.Presentation.Pages;

namespace Ag1.Desktop.Tests.Pages;

public sealed class McpTransportTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Switching_transport_cannot_reinterpret_a_secret_as_another_kind_of_credential(bool program)
    {
        var form = new McpAddForm { IsOpen = true, IsProgram = program, Name = "notes", Program = @"C:\tools\notes.exe", Address = "https://example.org/mcp" };
        McpSecretField first = form.AddSecret();
        first.Name = "Authorization";
        Assert.Null(form.Check(["synthetic-value"]));
        form.IsProgram = program;
        Assert.Same(first, Assert.Single(form.Secrets));

        form.Problem = "A message for the previous server.";
        form.IsProgram = !program;
        Assert.Empty(form.Secrets);
        Assert.Empty(form.Problem);
        Assert.Null(form.TestBlock);
        Assert.Null(form.Check([]));
        Assert.NotNull(form.Check(["previous-value"]));
        McpRegisterBody next = form.Body();
        if (program)
        {
            Assert.Null(Assert.IsType<McpHttpBody>(next.Http).Headers);
        }
        else
        {
            Assert.Null(Assert.IsType<McpStdioBody>(next.Stdio).Variables);
        }

        McpSecretField replacement = form.AddSecret();
        Assert.True(replacement.Number > first.Number);
        Assert.Empty(replacement.Name);
        replacement.Name = "Authorization";
        Assert.NotNull(form.Check([string.Empty]));
        form.IsProgram = program;
        Assert.Empty(form.Secrets);
        Assert.Equal("notes", form.Name);
        Assert.Equal(@"C:\tools\notes.exe", form.Program);
        Assert.Equal("https://example.org/mcp", form.Address);
    }
}
