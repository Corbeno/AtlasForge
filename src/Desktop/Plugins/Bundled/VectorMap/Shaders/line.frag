in vec4 color;
in vec2 local;
flat in vec2 bounds;
flat in vec2 pattern;
out vec4 result;
uniform float edgeFeather;

// Positive values encode dash lengths in pixels. Negative values distinguish
// ordinary vertices (-1) and tagged points (-2) drawn as zero-length strokes.
float dashDistance(float lengthPx, float phase) {
    float period = 2.0 * lengthPx;
    if (lengthPx == 10.0) period = 18.0;
    if (lengthPx == 2.0) period = 10.0;

    float t = mod(local.x + phase, period);
    float endGap = max(-local.x, local.x - bounds.x);
    return max(endGap, abs(t - lengthPx * 0.5) - lengthPx * 0.5);
}

vec4 pointColor(float distanceToEdge, float radius) {
    vec4 ink = vec4(0.07, 0.09, 0.12, 1.0);
    vec4 paint = mix(color, ink, smoothstep(-1.85, -0.75, distanceToEdge));
    if (pattern.x < -1.5) paint = mix(ink, paint, smoothstep(0.6, 1.5, radius));
    // Adaptive batches encode fading as a negative point phase.
    float fade = clamp(-pattern.y, 0.0, 1.0);
    paint = mix(paint, color, min(1.0, fade * 1.5));
    return paint * (1.0 - fade);
}

void main() {
    // Distance to a round-capped line segment in its own coordinate frame.
    vec2 offset = vec2(local.x - clamp(local.x, 0.0, bounds.x), local.y);
    float radius = length(offset);
    float d = radius - bounds.y;
    vec4 paint = color;
    if (pattern.x > 0.0) d = max(d, dashDistance(pattern.x, pattern.y));
    if (pattern.x < 0.0) paint = pointColor(d, radius);
    result = paint * (1.0 - smoothstep(-edgeFeather, edgeFeather, d));
}
