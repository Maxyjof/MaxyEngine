#version 450
#include "environment.glsl"
layout(location=0) in vec2 ndc;
layout(location=0) out vec4 result;
void main(){
    if(mode.w<.5){result=vec4(displayColor(horizon()),1.);return;}
    vec4 a=invCamera*vec4(ndc,0,1), b=invCamera*vec4(ndc,.9,1);
    vec3 ray=normalize(b.xyz*a.w-a.xyz*b.w);
    vec3 top=mode.x<.5 ? vec3(.16,.42,.79) : mode.x<1.5 ? vec3(.22,.21,.47) : vec3(.43,.51,.61);
    vec3 sky=mix(horizon(),top,pow(max(ray.y,0.),.55));
    sky=mix(sky,skyLight()*.82,smoothstep(.02,.8,-ray.y));
    float alignment=max(0.,dot(ray,sun.xyz));
    float glow=.22*pow(alignment,16.)+.32*pow(alignment,380.);
    float disk=1.-smoothstep(.008,.011,length(ray-sun.xyz));
    sky+=sunTint.rgb*sun.w*(glow+disk*2.)*(mode.x>1.5?.12:1.);
    result=vec4(displayColor(sky),1.);
}
