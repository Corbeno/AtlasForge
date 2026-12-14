using Avalonia;
using Avalonia.Media.Imaging;
using Silk.NET.OpenGLES;

namespace AtlasForge.Rendering;

public sealed partial class MapRenderer
{
    public ImageryLayer? Imagery { get; set; }
    uint imageryProgram;
    readonly Dictionary<Raster, (Bitmap Source, uint Texture)> textures = new();

    unsafe uint UploadImage(Bitmap bitmap)
    {
        const int size = MapDefaults.TilePixels;
        const int stride = size * 4;
        var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(stride * size);
        try
        {
            fixed (byte* data = buffer)
            {
                bitmap.CopyPixels(new PixelRect(0, 0, size, size), (IntPtr)data, buffer.Length, stride);
                var texture = gl.GenTexture();
                gl.BindTexture(TextureTarget.Texture2D, texture);
                gl.TexParameter(
                    TextureTarget.Texture2D,
                    TextureParameterName.TextureMinFilter,
                    (int)TextureMinFilter.Linear
                );
                gl.TexParameter(
                    TextureTarget.Texture2D,
                    TextureParameterName.TextureMagFilter,
                    (int)TextureMagFilter.Linear
                );
                gl.TexParameter(
                    TextureTarget.Texture2D,
                    TextureParameterName.TextureWrapS,
                    (int)TextureWrapMode.ClampToEdge
                );
                gl.TexParameter(
                    TextureTarget.Texture2D,
                    TextureParameterName.TextureWrapT,
                    (int)TextureWrapMode.ClampToEdge
                );
                gl.TexImage2D(
                    TextureTarget.Texture2D,
                    0,
                    InternalFormat.Rgba,
                    size,
                    size,
                    0,
                    PixelFormat.Rgba,
                    PixelType.UnsignedByte,
                    data
                );
                return texture;
            }
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    void DrawImagery(ImageryLayer layer)
    {
        foreach (var (key, entry) in textures)
            if (layer.Images.GetValueOrDefault(key) != entry.Source)
            {
                gl.DeleteTexture(entry.Texture);
                textures.Remove(key);
            }
        for (uint i = 0; i < 4; i++)
            gl.DisableVertexAttribArray(i);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.UseProgram(imageryProgram);
        gl.Uniform1(gl.GetUniformLocation(imageryProgram, "imagery"), 0);
        gl.Uniform2(
            gl.GetUniformLocation(imageryProgram, "clip"),
            2f / (float)Camera.Size.Width,
            -2f / (float)Camera.Size.Height
        );
        var screen = gl.GetUniformLocation(imageryProgram, "screenRect");
        var source = gl.GetUniformLocation(imageryProgram, "sourceRect");
        var swizzle = gl.GetUniformLocation(imageryProgram, "bgra");
        foreach (var tile in layer.Visible)
        {
            var parent = tile;
            while (parent.Z > 0 && !layer.Images.ContainsKey(parent))
                parent = parent.Parent;
            if (!layer.Images.TryGetValue(parent, out var image))
                continue;
            if (!textures.TryGetValue(parent, out var entry))
                textures[parent] = entry = (image, UploadImage(image));
            gl.BindTexture(TextureTarget.Texture2D, entry.Texture);
            var top = Camera.Screen(tile.Bounds.TopLeft + layer.Shift);
            float span = (float)(tile.Span * Camera.Scale);
            var uv = (tile.Bounds.TopLeft - parent.Bounds.TopLeft) / parent.Span;
            float ratio = (float)tile.Span / parent.Span;
            gl.Uniform1(swizzle, image.Format == Avalonia.Platform.PixelFormat.Bgra8888 ? 1 : 0);
            gl.Uniform4(screen, (float)top.X, (float)top.Y, span, span);
            gl.Uniform4(source, (float)uv.X, (float)uv.Y, ratio, ratio);
            gl.DrawArrays(PrimitiveType.TriangleStrip, 0, 4);
            Draws++;
        }
        gl.BindTexture(TextureTarget.Texture2D, 0);
    }
}
