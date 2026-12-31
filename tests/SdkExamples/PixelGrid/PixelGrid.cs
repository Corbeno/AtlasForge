using AtlasForge;
using AtlasForge.Rendering;
using Silk.NET.OpenGLES;

[assembly: RequiresApi(">=2.0.0 <3.0.0")]
[assembly: AtlasPlugin("example.grid", "64 pixel reference grid", "1.0.0")]

public sealed class PixelGrid : IAtlasPlugin
{
    public void Configure(PluginBuilder plugin)
    {
        plugin.Shader(
            "example.grid",
            "void main(){ gl_Position = vec4(gl_VertexID == 1 ? 3.0 : -1.0, gl_VertexID == 2 ? 3.0 : -1.0, 0.0, 1.0); }",
            """
            out vec4 color;
            void main(){
                vec2 cell = mod(gl_FragCoord.xy, 64.0);
                if (min(cell.x, cell.y) >= 1.0) discard;
                color = vec4(0.0, 1.0, 1.0, 1.0);
            }
            """
        );
        plugin.RenderPass("example.grid", 400, () => new GridPass(), "example.grid");
    }

    sealed class GridPass : IRenderPass
    {
        public void Draw(RenderFrame frame)
        {
            frame.Gl.UseProgram(frame.Programs["example.grid"]);
            frame.Gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        }
    }
}
