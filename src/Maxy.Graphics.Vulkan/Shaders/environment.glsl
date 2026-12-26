layout(binding=0) uniform Scene {
    mat4 camera; mat4 light; vec4 options; mat4 invCamera;
    vec4 sun; vec4 energy; vec4 mode; vec4 sunTint; vec4 clipInfo; vec4 blendCenter;
    mat4 prevCamera; vec4 screenInfo;
#ifdef OBJECT_MOTION
    ivec4 motionInfo;
    ivec4 spans[192];
    mat4 toPrevious[192];
#endif
};
struct Irradiance { vec4 base, dx, dy, dz; };
vec3 horizon() {
    if(mode.w<.5) return vec3(.16,.18,.22);
    return mode.x<.5 ? vec3(.81,.89,.96) :
           mode.x<1.5 ? vec3(1.,.68,.43) : vec3(.78,.8,.83);
}
vec3 skyLight() {
    return energy.x*(mode.x<.5 ? vec3(.54,.62,.76) :
        mode.x<1.5 ? vec3(.55,.43,.46) : vec3(.62,.66,.71));
}
vec3 displayColor(vec3 c) {
    c=max(vec3(0),c*energy.w);
    vec3 over=max(c-.86,0.);
    return min(c,vec3(.86))+.14*over/(.14+over);
}
