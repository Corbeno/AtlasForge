layout(location = 0) in vec4 segment;
layout(location = 1) in float width;
layout(location = 2) in vec4 tint;
layout(location = 3) in vec2 dash;
uniform vec4 transform;
uniform vec2 clip;
uniform float edgeFeather;
out vec4 color;
out vec2 local;
flat out vec2 bounds;
flat out vec2 pattern;

void main() {
    vec2 a = segment.xy*transform.z+transform.xy;
    vec2 d = (segment.zw-segment.xy)*transform.z;
    float len = length(d);
    vec2 axis = len>0.0001 ? d/len : vec2(1, 0);
    float radius = width*0.5*transform.w;
    float pad = radius+edgeFeather;
    vec2 corner = vec2(float(gl_VertexID & 1), float(gl_VertexID >> 1));
    local = mix(vec2(-pad), vec2(len+pad, pad), corner);
    vec2 p = a+axis*local.x+vec2(-axis.y, axis.x)*local.y;
    gl_Position = vec4(p*clip+vec2(-1, 1), 0, 1);
    bounds = vec2(len, radius);
    pattern = vec2(dash.x, dash.y*transform.z);
    color = tint;
}
