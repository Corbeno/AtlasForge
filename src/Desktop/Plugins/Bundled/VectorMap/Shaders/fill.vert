layout(location = 0) in vec2 pos;
layout(location = 1) in vec4 tint;
uniform vec4 transform;
uniform vec2 clip;
out vec4 color;

void main() {
    gl_Position = vec4((pos*transform.z+transform.xy)*clip+vec2(-1, 1), 0, 1);
    color = tint;
}
