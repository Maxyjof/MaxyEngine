#version 450
layout(location=0) in vec3 position;
layout(location=1) in vec3 vertexNormal;
layout(location=2) in uint tag;
layout(binding=0) uniform Scene {
    mat4 camera;
    layout(offset=384) ivec4 header;
};
layout(location=0) noperspective out vec3 barycentric;
layout(location=1) out vec3 world;
layout(location=2) out vec3 normal;
layout(location=3) flat out uvec3 drawInfo;

void main() {
    uint vertex = uint(gl_VertexIndex);
    barycentric = vec3(0);
    barycentric[vertex % 3u] = 1.;
    world = position;
    normal = vertexNormal;
    gl_Position = camera * vec4(world, 1.);
    uint triangle = vertex / 3u;
    uint level = 4u; // no virtual cut
    if (header.w != 0) {
        uint cluster = tag >> 9;
        // Recover the local triangle index independent of physical page placement.
        triangle = (cluster << 7) | ((triangle + tag) & 127u);
        level = (tag >> 7) & 3u;
    }
    drawInfo = uvec3(uint(header.z), triangle, level);
}
