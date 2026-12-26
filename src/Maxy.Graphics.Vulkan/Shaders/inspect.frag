#version 450
layout(location=0) noperspective in vec3 barycentric;
layout(location=1) in vec3 world;
layout(location=2) in vec3 normal;
layout(location=3) flat in uvec3 drawInfo;
layout(location=0) out vec4 result;

// Integer scrambling keeps moving triangles stable across pixels and devices.
vec3 palette(uint id) {
    uint n = id * 747796405u + 2891336453u;
    uint x = ((n >> ((n >> 28u) + 4u)) ^ n) * 277803737u;
    x = (x >> 22u) ^ x;
    float hue = float(x & 65535u) / 65536.;
    float saturation = .58 + .28 * float((x >> 16) & 255u) / 255.;
    float value = .78 + .22 * float(x >> 24) / 255.;
    vec3 c = abs(fract(hue + vec3(0.,2./3.,1./3.))*6.-3.);
    return value * mix(vec3(1.), clamp(c-1., 0., 1.), saturation);
}
void main() {
    uint mode = drawInfo.x;
    vec3 face = normalize(cross(dFdy(world),dFdx(world)));
    vec3 gradient = sqrt(dFdx(barycentric)*dFdx(barycentric) + dFdy(barycentric)*dFdy(barycentric));
    vec3 pixels = barycentric / max(gradient, vec3(1.e-7));
    float line = 1. - smoothstep(.05, 1., min(pixels.x, min(pixels.y,pixels.z)));
    float light = .68 + .32 * abs(dot(face, normalize(vec3(.4,.8,.53))));
    const vec3 levels[5] = vec3[](vec3(68,125,250),vec3(32,217,180),vec3(255,190,56),vec3(255,92,89),vec3(135,143,156));
    vec3 color;
    if (mode == 1u)
        color = palette(drawInfo.y) * light * (1. - .37 * line);
    else if (mode == 2u)
        color = drawInfo.z == 4u ? levels[4] / 255. : palette(drawInfo.y >> 7) * light;
    else if (mode == 3u)
        color = levels[drawInfo.z] / 255.;
    else if (mode == 4u)
        color = mix(vec3(.13,.17,.22) * light, vec3(.53,.90,1.), line);
    else
        color = .5 + .5 * (dot(normal,normal) > 1.e-6 ? normalize(normal) : face);
    result = vec4(color, 1.);
}
