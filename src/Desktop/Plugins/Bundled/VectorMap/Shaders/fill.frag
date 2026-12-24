in vec4 color;
in vec2 point;
flat in vec2 range;
uniform float opacity;
uniform float inset;
uniform float edgeFeather;
uniform vec4 transform;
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

float bandCoverage() {
    // Measure a physical pixel in the same cell coordinates as the edges.
    float aa = edgeFeather / transform.z;
    float outer = inset + aa;
    float inner = inset - aa;
    float nearest = outer * outer;
    const int blockSize = 16;
    int first = int(range.x);
    int end = int(range.y);
    bool boxed = end - first > blockSize;
    while (first < end) {
        if (boxed) {
            vec4 box = readEdge(first++);
            if (any(lessThan(point, box.xy - outer)) || any(greaterThan(point, box.zw + outer))) {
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
            nearest = min(nearest, dot(offset, offset));
            if (nearest <= inner * inner) return 1.0;
        }
    }
    return 1.0 - smoothstep(inner, outer, sqrt(nearest));
}

void main() {
    float coverage = range.y > 0.0 ? bandCoverage() : 1.0;
    if (coverage == 0.0) discard;
    result = color * (opacity * coverage);
}
