using Silk.NET.OpenGLES;

namespace AtlasForge;

// Shared by all batches using the same immutable tile in this GL context.
internal sealed class PatternTextures
{
    readonly Dictionary<FillPattern, uint> textures = [];
    readonly HashSet<FillPattern> used = [];
    FillPattern? current;
    bool first;
    bool imagery;
    int previousTexture;
    int tileSize;
    int baseTint;

    public void Begin(GL gl, uint program, bool background)
    {
        tileSize = gl.GetUniformLocation(program, "tileSize");
        baseTint = gl.GetUniformLocation(program, "baseTint");
        imagery = background;
        first = true;
        used.Clear();
    }

    public void Bind(GL gl, FillPattern? pattern)
    {
        if (!first && pattern == current)
            return;
        first = false;
        current = pattern;
        if (imagery && pattern?.ImageryFill is { } tint)
        {
            var alpha = tint.A / 255f;
            gl.Uniform4(baseTint, tint.R / 255f * alpha, tint.G / 255f * alpha, tint.B / 255f * alpha, alpha);
        }
        else
            gl.Uniform4(baseTint, 0f, 0f, 0f, -1f);
        gl.Uniform2(tileSize, (float)(pattern?.Width ?? 0), (float)(pattern?.Height ?? 0));
        if (pattern == null)
            return;
        gl.ActiveTexture(TextureUnit.Texture1);
        if (used.Count == 0)
            gl.GetInteger(GetPName.TextureBinding2D, out previousTexture);
        used.Add(pattern);
        if (!textures.TryGetValue(pattern, out var texture))
            textures[pattern] = Upload(gl, pattern);
        else
            gl.BindTexture(TextureTarget.Texture2D, texture);
        gl.ActiveTexture(TextureUnit.Texture0);
    }

    static unsafe uint Upload(GL gl, FillPattern pattern)
    {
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
        fixed (byte* pixels = pattern.Pixels)
            gl.TexImage2D(
                TextureTarget.Texture2D,
                0,
                InternalFormat.Rgba,
                (uint)pattern.Width * 2,
                (uint)pattern.Height * 2,
                0,
                PixelFormat.Rgba,
                PixelType.UnsignedByte,
                pixels
            );
        return texture;
    }

    public void End(GL gl)
    {
        if (used.Count > 0)
        {
            gl.ActiveTexture(TextureUnit.Texture1);
            gl.BindTexture(TextureTarget.Texture2D, (uint)previousTexture);
            gl.ActiveTexture(TextureUnit.Texture0);
        }
        foreach (var (pattern, texture) in textures)
            if (!used.Contains(pattern))
            {
                gl.DeleteTexture(texture);
                textures.Remove(pattern);
            }
        current = null;
    }

    public void Release(GL gl)
    {
        foreach (var texture in textures.Values)
            gl.DeleteTexture(texture);
    }
}
