using System.Buffers;
using System.Globalization;
using System.Text.Json;
using Ag1.Domain.Canonical;
using Ag1.Domain.Primitives;

namespace Ag1.Domain.Tools;

/// <summary>
/// The process a tool call starts, exactly (design spec P3.4 contract 8; plan revision 29, rows B-P3-01 and
/// S-P3-13): the interpreter by path and identity, the whole command line it is started with, the working directory
/// as given, and the time limit. The approver is shown it, the action digest binds its digest, and the tool host
/// starts nothing whose binding has another digest.
/// </summary>
/// <param name="Interpreter">The interpreter, as pinned at the turn's admission.</param>
/// <param name="CommandLine">The whole command line, the fixed leading arguments and the bootstrap included.</param>
/// <param name="WorkingDirectory">The working directory relative to the workspace root as the call gave it; null for the root.</param>
/// <param name="TimeoutMs">The time limit.</param>
public sealed record CommandBinding(InterpreterIdentity Interpreter, string CommandLine, string? WorkingDirectory, int TimeoutMs)
{
    /// <summary>SHA-256 of the AG1-CJ1 form of the binding: <c>commandDigest</c>.</summary>
    public Sha256Digest Digest
    {
        get
        {
            var buffer = new ArrayBufferWriter<byte>(1024);
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteString("commandLine", CommandLine);
                if (WorkingDirectory is { } cwd)
                {
                    writer.WriteString("cwd", cwd);
                }

                writer.WriteStartObject("interpreter");
                writer.WriteString("fileId", Interpreter.FileId);
                writer.WriteString("path", Interpreter.Path);
                writer.WriteString("sha256", Interpreter.Sha256.ToString());
                writer.WriteString("shell", Interpreter.Shell);
                writer.WriteNumber("size", Interpreter.Size);
                writer.WriteString("volumeSerial", Interpreter.VolumeSerial.ToString("x16", CultureInfo.InvariantCulture));
                writer.WriteEndObject();
                writer.WriteNumber("timeoutMs", TimeoutMs);
                writer.WriteEndObject();
            }

            // The writer's escaping is not the canonical one, so the bytes are always passed through AG1-CJ1.
            return Sha256Digest.Compute(CanonicalJson.Canonicalize(buffer.WrittenSpan));
        }
    }
}
