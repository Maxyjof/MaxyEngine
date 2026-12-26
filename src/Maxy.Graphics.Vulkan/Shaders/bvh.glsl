// Same 32-byte preorder nodes as ReflectionBvh.cs.
struct ReflectionNode {
    vec3 lo; int axis;
    vec3 hi; int right;
};
layout(std430, binding=5) readonly buffer ReflectionTree { ReflectionNode tree[]; };

void traceTriangle(int id, vec3 origin, vec3 direction, inout float closest, inout int hit) {
    vec3 a = vertexPosition(id * 3);
    vec3 e1 = vertexPosition(id * 3 + 1) - a;
    vec3 e2 = vertexPosition(id * 3 + 2) - a;
    vec3 p = cross(direction, e2);
    float det = dot(e1, p);
    if (abs(det) < 1e-10) return;
    vec3 s = origin - a;
    float u = dot(s, p) / det;
    if (u < 0. || u > 1.) return;
    vec3 q = cross(s, e1);
    float v = dot(direction, q) / det;
    if (v < 0. || u + v > 1.) return;
    float t = dot(e2, q) / det;
    if (t > .001 && t < closest) { closest = t; hit = id; }
}

int traceScene(vec3 origin, vec3 direction, out float closest) {
    closest = 100.;
    int hit = -1;
    // The CPU halves the leaf count at every level. 32 slots cover any int-sized mesh.
    int pending[32];
    int count = 0;
    int index = 0;
    vec3 inv = mix(vec3(1.), vec3(-1.), lessThan(direction, vec3(0.))) / max(abs(direction), vec3(1e-20));
    while (true) {
        ReflectionNode node = tree[index];
        // Include rays parallel to a slab exactly on its boundary.
        vec3 a = (node.lo - origin - 1e-6) * inv;
        vec3 b = (node.hi - origin + 1e-6) * inv;
        vec3 n = min(a, b), f = max(a, b);
        float enter = max(.001, max(n.x, max(n.y, n.z)));
        float leave = min(closest, min(f.x, min(f.y, f.z)));
        if (enter <= leave + 1e-5) {
            if (node.axis < 0) {
                traceTriangle(~node.axis, origin, direction, closest, hit);
                if (node.right >= 0) traceTriangle(node.right, origin, direction, closest, hit);
            } else if (node.axis < 3) {
                bool reverse = direction[node.axis] < 0.;
                pending[count++] = reverse ? index + 1 : node.right;
                index = reverse ? node.right : index + 1;
                continue;
            }
        }
        if (count == 0) break;
        index = pending[--count];
    }
    return hit;
}
