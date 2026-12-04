using Brutal.StbApi;

namespace AmoyFeels.Assets;

/// <summary>
/// Loads images (PNG, JPEG, BMP, TGA and the other stb_image formats) into tightly packed
/// RGBA8 pixels. Any source format is expanded to four channels by stb_image itself, so the
/// output layout is always exactly Width * Height * 4 bytes regardless of the file.
/// </summary>
public static class TextureLoader
{
    /// <summary>
    /// Loads the image at <paramref name="path"/> as RGBA8.
    /// </summary>
    /// <exception cref="InvalidOperationException">The file is missing, corrupt or not an image stb_image can decode.</exception>
    public static RawTexture Load(string path)
    {
        // desiredChannels 4 makes stb_image expand any source channel count to RGBA.
        using var image = Stb.Load(path, 4);
        if (image.Width <= 0 || image.Height <= 0)
        {
            Stb.TryGetFailureReason(out var reason);
            throw new InvalidOperationException($"Failed to load texture '{path}': {reason ?? "unknown error"}");
        }

        return new RawTexture { Width = image.Width, Height = image.Height, Rgba = image.AsSpan().ToArray() };
    }
}
