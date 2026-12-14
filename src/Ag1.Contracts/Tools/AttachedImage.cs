using Ag1.Contracts.Model;
using Ag1.Domain.Primitives;

namespace Ag1.Contracts.Tools;

/// <summary>One image line of a prompt (<see cref="AttachedImageBlocks"/>).</summary>
/// <param name="Image">The image as the model is sent it.</param>
/// <param name="Original">The blob of the file as the user gave it, kept as the session's artifact.</param>
public sealed record AttachedImage(ImagePart Image, Sha256Digest Original);
