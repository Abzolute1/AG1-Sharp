namespace Ag1.Desktop.Views.Transcript;

/// <summary>A picture's file, as it is copied or saved (images of 2026-12-04).</summary>
/// <param name="Bytes">The file.</param>
/// <param name="Extension">Its extension, with its dot.</param>
/// <param name="Kind">Its kind in words, as the save dialog lists it.</param>
internal sealed record PictureFile(byte[] Bytes, string Extension, string Kind);
