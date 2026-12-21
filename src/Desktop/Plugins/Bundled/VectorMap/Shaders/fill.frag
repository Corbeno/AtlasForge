in vec4 color;
in vec2 point;
flat in vec2 range;
uniform float opacity;
uniform float inset;
#ifdef GL_ES
precision highp int;
uniform highp sampler2D edges;
#else
uniform sampler2D edges;
#endif
out vec4 result;

vec4 readEdge(int i) {
    int width = textureSize(edges, 0).x;
    return texelFetch(edges, ivec2(i % width, i / width), 0);
}

bool inBand() {
    const int blockSize = 16;
    int first = int(range.x);
    int end = int(range.y);
    bool boxed = end - first > blockSize;
    while (first < end) {
        if (boxed) {
            vec4 box = readEdge(first++);
            if (any(lessThan(point, box.xy - inset)) || any(greaterThan(point, box.zw + inset))) {
                first += blockSize;
                continue;
            }
        }
        int stop = min(end, first + blockSize);
        for (; first < stop; first++) {
            vec4 edge = readEdge(first);
            vec2 segment = edge.zw - edge.xy;
            vec2 delta = point - edge.xy;
            float t = clamp(dot(delta, segment) / max(dot(segment, segment), 1e-15), 0.0, 1.0);
            vec2 offset = delta - t * segment;
            if (dot(offset, offset) <= inset * inset) return true;
        }
    }
    return false;
}

void main() {
    if (range.y > 0.0 && !inBand()) discard;
    result = color * opacity;
}
