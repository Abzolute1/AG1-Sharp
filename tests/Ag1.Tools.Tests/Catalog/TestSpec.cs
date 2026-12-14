using Ag1.Contracts.Tools;
using Ag1.Tools.Catalog;

namespace Ag1.Tools.Tests.Catalog;

/// <summary>A tool that exists only to be registered: whatever entry a test gives it.</summary>
internal sealed class TestSpec(ToolCatalogEntry entry) : ToolSpec(entry)
{
    public override string Render(ToolReceipt receipt) => "rendered";
}
