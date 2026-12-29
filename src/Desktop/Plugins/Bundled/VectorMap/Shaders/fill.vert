layout(location = 0) in vec2 pos;
layout(location = 1) in vec4 tint;
layout(location = 2) in vec4 ring;
uniform vec4 transform;
uniform vec2 clip;
uniform float inset;
out vec4 color;
out vec2 point;
flat out vec2 range;
flat out float bandWidth;
flat out int openPath;

void main() {
    gl_Position = vec4((pos*transform.z+transform.xy)*clip+vec2(-1, 1), 0, 1);
    color = tint;
    point = pos;
    // Narrow areas are entirely inside the band at this zoom.
    bandWidth = inset;
    openPath = int(ring.w);
    range = ring.z <= 2.0 * bandWidth ? vec2(0) : ring.xy;
}
