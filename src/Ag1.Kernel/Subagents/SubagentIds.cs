using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Ag1.Domain.Ids;

namespace Ag1.Kernel.Subagents;

/// <summary>A child's id (schema 6, D8): <c>sub_</c> and the first 32 hex digits of SHA-256 of its operation's id, as the journal requires.</summary>
internal static class SubagentIds
{
    public static SubagentId Of(OperationId operation)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(TypedId.Format(operation)));
        return SubagentId.FromValue(UInt128.Parse(Convert.ToHexStringLower(hash)[..32], NumberStyles.HexNumber, CultureInfo.InvariantCulture));
    }
}
