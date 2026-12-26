#version 450
layout(location=0) in vec2 worldXZ;
layout(location=0) out vec4 result;
layout(binding=0) uniform Scene { mat4 camera; mat4 light; vec4 options; };

// Begin fading as a cell shrinks below eight pixels, to prevent moire near the horizon.
float coverage(vec2 p) {
    vec2 footprint=max(fwidth(p),vec2(1e-6));
    vec2 d=abs(fract(p-.5)-.5)/footprint;
    vec2 lines=(1.-smoothstep(vec2(.05),vec2(1.),d))*(1.-smoothstep(vec2(.125),vec2(.33),footprint));
    return max(lines.x,lines.y);
}
void main() {
    vec2 cell=worldXZ/options.z;
    float minor=coverage(cell);
    float major=coverage(cell*.1);
    float fade=1.-smoothstep(20.,95.,1./gl_FragCoord.w/max(1.,options.z));
    result=vec4(.9,.95,1.,max(.32*minor,.52*major)*fade);
}
