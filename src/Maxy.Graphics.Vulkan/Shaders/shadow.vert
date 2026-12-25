#version 450
layout(location=0) in vec3 pos;
layout(binding=0) uniform Scene { mat4 camera; mat4 light; vec4 options; };
void main() { gl_Position=light*vec4(pos,1.0); }
