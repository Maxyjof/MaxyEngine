#version 450
layout(location=0) in vec3 pos;
layout(location=1) in vec3 tint;
layout(location=2) in vec2 surface;
layout(location=3) in vec3 normal;
layout(location=3) out vec2 material;
layout(location=4) out vec3 smoothNormal;
layout(location=0) out vec3 color;
layout(location=1) out vec3 world;
layout(location=2) out vec3 lightPos;
layout(binding=0) uniform Scene { mat4 camera; mat4 light; vec4 options; };
void main() {
    gl_Position=camera*vec4(pos,1.0);
    color=tint;
    material=surface;
    smoothNormal=normal;
    world=pos;
    lightPos=(light*vec4(pos,1.0)).xyz;
}
