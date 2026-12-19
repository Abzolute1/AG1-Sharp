using Ag1.Contracts.Model;
using Ag1.Domain.Primitives;

namespace Ag1.Kernel.Turns;

/// <summary>The renderer is for this request alone. Only the verified input digest belongs in history.</summary>
internal readonly record struct TurnPictures(ImageTool? Tool, Sha256Digest? Uploaded);
