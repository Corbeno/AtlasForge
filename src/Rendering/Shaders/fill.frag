in vec4 color;
uniform float opacity;
out vec4 result;

void main() {
    result = color * opacity;
}
