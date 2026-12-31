layout(location = 0) in vec4 segment;
uniform vec4 transform;
uniform vec2 clip;
out vec2 local;
flat out float span;

void main() {
    vec2 d = (segment.zw - segment.xy) * transform.z;
    span = length(d);
    vec2 axis = d / max(span, 1e-8);
    vec2 corner = vec2(float(gl_VertexID & 1), float(gl_VertexID >> 1));
    float pad = transform.w;
    local = mix(vec2(-pad, -3.0-pad), vec2(span+pad, 3.0+pad), corner);
    vec2 p = segment.xy * transform.z + transform.xy + axis * local.x + vec2(-axis.y, axis.x) * local.y;
    gl_Position = vec4(p * clip + vec2(-1, 1), 0, 1);
}
