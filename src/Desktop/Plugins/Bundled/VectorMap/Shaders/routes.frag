in vec2 local;
flat in float span;
uniform vec4 transform;
out vec4 result;

// Six logical pixels with flat caps, matching the route overlay pen.
void main() {
    vec2 distanceInside = vec2(min(local.x, span-local.x), 3.0-abs(local.y));
    vec2 coverage = clamp(distanceInside / transform.w + 0.5, 0.0, 1.0);
    float alpha = coverage.x * coverage.y * (110.0 / 255.0);
    result = vec4(vec3(164.0, 130.0, 255.0) / 255.0, 1.0) * alpha;
}
