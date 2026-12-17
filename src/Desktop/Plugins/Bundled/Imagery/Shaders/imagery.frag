in vec2 uv;
uniform sampler2D imagery;
uniform bool bgra;
out vec4 result;

void main() {
    vec4 pixel = texture(imagery, uv);
    result = vec4((bgra ? pixel.bgr : pixel.rgb) * 0.82, 1.0);
}
