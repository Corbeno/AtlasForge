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
    // FillPass packs 2048 (2^11) entries per row. The low 11 bits give the
    // column (i % 2048) and the remaining bits give the row (i / 2048).
    // Shorter textures fit in one row, so every valid index still gives (i, 0).
    return texelFetch(edges, ivec2(i & 2047, i >> 11), 0);
}

struct Boundary {
    float nearest;
    bool areaSide;
    vec4 incoming;
    bool atEnd;
};

void visit(vec4 edge, inout Boundary hit) {
    vec2 segment = edge.zw - edge.xy;
    vec2 delta = point - edge.xy;
    float t = clamp(dot(delta, segment) / max(dot(segment, segment), 1e-15), 0.0, 1.0);
    vec2 offset = t == 1.0 ? point - edge.zw : delta - t * segment;
    float d2 = dot(offset, offset);
    if (openPath != 0) {
        if (all(equal(segment, vec2(0)))) return;
        // When both projections land on the same vertex, the turn
        // determines whether the whole round join faces the area.
        bool join = hit.atEnd && t == 0.0 && all(equal(hit.incoming.zw, edge.xy));
        hit.atEnd = false;
        if (join) {
            vec2 arriving = hit.incoming.zw - hit.incoming.xy;
            hit.areaSide = arriving.x * segment.y < arriving.y * segment.x;
            return;
        }
        if (d2 >= hit.nearest) return;
        hit.atEnd = t == 1.0;
        hit.incoming = edge;
        hit.areaSide = segment.x * delta.y >= segment.y * delta.x;
    }
    hit.nearest = min(hit.nearest, d2);
}

float bandCoverage() {
    // Measure a physical pixel in the same cell coordinates as the edges.
    float aa = edgeFeather / transform.z;
    float outer = bandWidth + aa;
    float inner = bandWidth - aa;
    Boundary hit = Boundary(outer * outer, true, vec4(0.0), false);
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
                hit.atEnd = false;
                continue;
            }
            stop = first + node.y;
        }
        // Ask for four edges up front so the GPU can fetch them in parallel.
        // Visit them in order: an open path needs the previous edge to draw each corner.
        for (; first + 3 < stop; first += 4) {
            vec4 a = readEdge(first);
            vec4 b = readEdge(first + 1);
            vec4 c = readEdge(first + 2);
            vec4 d = readEdge(first + 3);
            visit(a, hit);
            visit(b, hit);
            visit(c, hit);
            visit(d, hit);
            // A closed ring can stop at full coverage. On an open path, a closer
            // edge may still put this pixel on the wrong side of the boundary.
            if (openPath == 0 && hit.nearest <= inner * inner) return 1.0;
        }
        // Handle up to three leftover edges without reading past this block.
        for (; first < stop; first++) {
            visit(readEdge(first), hit);
            if (openPath == 0 && hit.nearest <= inner * inner) return 1.0;
        }
    }
    if (!hit.areaSide) return 0.0;
    return 1.0 - smoothstep(inner, outer, sqrt(hit.nearest));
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
