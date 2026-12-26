#version 450
layout(binding=0) uniform Scene { mat4 camera; mat4 light; vec4 options; };
layout(location=0) out vec2 worldXZ;
void main() {
    const vec2 corners[6] = vec2[6](vec2(-1,-1),vec2(1,-1),vec2(1,1),
                                    vec2(-1,-1),vec2(1,1),vec2(-1,1));
    // Keep triangles local. Very large quads lose depth precision after clipping at the near plane.
    float extent = clamp(max(options.y*3.,options.z*100.),128.,2048.);
    vec2 tile = vec2(gl_InstanceIndex%16,gl_InstanceIndex/16);
    vec2 local = (tile*2.-15.+corners[gl_VertexIndex])/16.;
    worldXZ = options.xw + local*extent;
    gl_Position = camera*vec4(worldXZ.x,0,worldXZ.y,1);
}
