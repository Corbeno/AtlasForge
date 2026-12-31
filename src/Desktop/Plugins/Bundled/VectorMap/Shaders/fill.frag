in vec4 color;
in vec2 point;
flat in vec2 range;
uniform float opacity;
uniform vec4 baseTint;
uniform vec2 tileSize;
uniform sampler2D tile;
flat in float bandWidth;
flat in int openPath;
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
    float outer = bandWidth + aa;
    float inner = bandWidth - aa;
    float nearest = outer * outer;
    bool areaSide = true;
    vec4 incoming = vec4(0.0);
    bool atEnd = false;
    const int blockSize = 16;
    int first = int(range.x);
    int end = int(range.y);
    bool boxed = end - first > blockSize;
    while (first < end) {
        int stop = end;
        if (boxed) {
            vec4 box = readEdge(first++);
            // FillBuffers emits bounds followed by (subtree length, leaf edges).
            // Skip a distant branch with one jump, without a per-fragment stack.
            ivec2 node = ivec2(readEdge(first++).xy);
            if (any(lessThan(point, box.xy - outer)) || any(greaterThan(point, box.zw + outer))) {
                first += node.x;
                atEnd = false;
                continue;
            }
            stop = first + node.y;
        }
        for (; first < stop; first++) {
            vec4 edge = readEdge(first);
            vec2 segment = edge.zw - edge.xy;
            vec2 delta = point - edge.xy;
            float t = clamp(dot(delta, segment) / max(dot(segment, segment), 1e-15), 0.0, 1.0);
            vec2 offset = t == 1.0 ? point - edge.zw : delta - t * segment;
            float d2 = dot(offset, offset);
            if (openPath != 0) {
                if (all(equal(segment, vec2(0)))) continue;
                // When both projections land on the same vertex, the turn
                // determines whether the whole round join faces the area.
                bool join = atEnd && t == 0.0 && all(equal(incoming.zw, edge.xy));
                atEnd = false;
                if (join) {
                    vec2 arriving = incoming.zw - incoming.xy;
                    areaSide = arriving.x * segment.y < arriving.y * segment.x;
                    continue;
                }
                if (d2 >= nearest) continue;
                atEnd = t == 1.0;
                incoming = edge;
                areaSide = segment.x * delta.y >= segment.y * delta.x;
            } else if (d2 <= inner * inner) return 1.0;
            nearest = min(nearest, d2);
        }
    }
    if (!areaSide) return 0.0;
    return 1.0 - smoothstep(inner, outer, sqrt(nearest));
}

void main() {
    float coverage = range.y > 0.0 ? bandCoverage() : 1.0;
    if (coverage == 0.0) discard;
    vec4 paint = baseTint.a < 0.0 ? color * opacity : baseTint;
    if (tileSize.x > 0.0) {
        vec4 ink = texture(tile, point * transform.z / tileSize);
        paint = ink + paint * (1.0 - ink.a);
    }
    result = paint * coverage;
}
