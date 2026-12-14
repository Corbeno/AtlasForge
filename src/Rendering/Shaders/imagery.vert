uniform vec2 clip;
uniform vec4 screenRect;
uniform vec4 sourceRect;
out vec2 uv;

void main() {
    vec2 corner = vec2(gl_VertexID & 1, gl_VertexID >> 1);
    uv = sourceRect.xy + corner * sourceRect.zw;
    vec2 pos = screenRect.xy + corner * screenRect.zw;
    gl_Position = vec4(pos * clip + vec2(-1, 1), 0, 1);
}
