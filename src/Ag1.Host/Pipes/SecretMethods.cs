using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Ag1.Contracts.Ipc;
using Ag1.Domain.Errors;
using Ag1.Domain.Ports;
using Ag1.Domain.Secrets;
using Ag1.Host.Control;
using Ag1.Host.Events;
using Ag1.Journal;

namespace Ag1.Host.Pipes;

/// <summary>
/// <c>secret.set</c>, <c>secret.status</c> and <c>secret.delete</c> (design spec §7.5, P6.4 contract 5; plan revision 90,
/// C35). A value arrives only in <c>secret.set</c>: its bytes and characters are cleared once the vault has it or the
/// owner refused it, and no answer carries it. The role is checked by the router before any of these runs; a set and a
/// delete are then asked of the owner (<see cref="SecretRequests"/>).
/// </summary>
internal sealed class SecretMethods(ISecretStore store, SecretRequests requests, JournalReader reader, EventHub hub)
{
    private static readonly UTF8Encoding Strict = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Stores the value and answers its status.</summary>
    public async Task<SecretStatusBody> SetAsync(ClientConnection from, SecretSetBody body, CancellationToken cancellationToken)
    {
        Memory<byte> bytes = MemoryMarshal.AsMemory(body.ValueBase64);
        char[] chars = [];
        try
        {
            chars = Decode(bytes.Span);
            using var value = new SecretValue(chars);
            SecretStatus status = await requests.SetAsync(from, body.Kind, body.Name, value, cancellationToken, body.CheckGitHub == true, body.ForMcpRegistration == true).ConfigureAwait(false);
            await AdvanceAsync(cancellationToken).ConfigureAwait(false);
            return Body(body.Kind, body.Name, status);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes.Span);
            Array.Clear(chars);
        }
    }

    /// <summary>Whether a value is stored, and its fingerprint.</summary>
    public async Task<SecretStatusBody> StatusAsync(SecretRefBody body, CancellationToken cancellationToken) =>
        Body(body.Kind, body.Name, await store.StatusAsync(body.Kind, body.Name, cancellationToken).ConfigureAwait(false));

    /// <summary>Removes the value; the answer says no value is stored.</summary>
    public async Task<SecretStatusBody> DeleteAsync(ClientConnection from, SecretRefBody body, CancellationToken cancellationToken)
    {
        if (await requests.DeleteAsync(from, body.Kind, body.Name, cancellationToken).ConfigureAwait(false))
        {
            await AdvanceAsync(cancellationToken).ConfigureAwait(false);
        }

        return Body(body.Kind, body.Name, SecretStatus.Absent);
    }

    private static SecretStatusBody Body(string kind, string name, SecretStatus status) => new(kind, name, status.Present, status.Fingerprint);

    private static char[] Decode(ReadOnlySpan<byte> bytes)
    {
        try
        {
            char[] chars = new char[Strict.GetCharCount(bytes)];
            Strict.GetChars(bytes, chars);
            return chars;
        }
        catch (DecoderFallbackException error)
        {
            throw new Ag1Exception(ErrorCodes.SecretInvalid, "A secret's value is UTF-8 text; nothing was stored.", error);
        }
    }

    /// <summary>The journal recorded the change on its own stream; subscribers are told it grew, as after any append.</summary>
    private async Task AdvanceAsync(CancellationToken cancellationToken) =>
        hub.Advance((await reader.GetHeadAsync(cancellationToken).ConfigureAwait(false)).Seq.Value);
}
