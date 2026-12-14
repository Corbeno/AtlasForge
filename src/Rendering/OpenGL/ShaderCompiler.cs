using Silk.NET.OpenGLES;

namespace AtlasForge.Rendering;

// GLSL stages share one profile preamble per OpenGL context.
internal sealed class ShaderCompiler(GL gl, bool gles, Func<string, string>? read = null)
{
    internal static string ReadEmbedded(string asset)
    {
        string resource = "AtlasForge.Rendering.Shaders." + asset;
        using var stream = typeof(ShaderCompiler).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidDataException($"Missing shader resource {resource}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    internal static string Profile(bool gles) => gles ? "es.glsl" : "desktop.glsl";

    internal static string Source(string file, bool gles, Func<string, string>? read = null)
    {
        read ??= ReadEmbedded;
        return read(Profile(gles)).TrimEnd() + "\n#line 1\n" + read(file);
    }

    uint Compile(ShaderType stage, string file)
    {
        var source = Source(file, gles, read);
        uint shader = gl.CreateShader(stage);
        try
        {
            gl.ShaderSource(shader, source);
            gl.CompileShader(shader);
            gl.GetShader(shader, ShaderParameterName.CompileStatus, out int ok);
            if (ok == 0)
                throw new InvalidOperationException(
                    $"{file} ({Profile(gles)}): {gl.GetShaderInfoLog(shader)}"
                );
            return shader;
        }
        catch
        {
            gl.DeleteShader(shader);
            throw;
        }
    }

    public uint Link(string name)
    {
        uint program = gl.CreateProgram();
        uint vertex = 0;
        uint fragment = 0;
        try
        {
            vertex = Compile(ShaderType.VertexShader, name + ".vert");
            fragment = Compile(ShaderType.FragmentShader, name + ".frag");
            gl.AttachShader(program, vertex);
            gl.AttachShader(program, fragment);
            gl.LinkProgram(program);
            gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out int ok);
            if (ok == 0)
                throw new InvalidOperationException($"{name}: {gl.GetProgramInfoLog(program)}");
            return program;
        }
        catch
        {
            gl.DeleteProgram(program);
            throw;
        }
        finally
        {
            if (vertex != 0)
                gl.DeleteShader(vertex);
            if (fragment != 0)
                gl.DeleteShader(fragment);
        }
    }
}
