// Packed Maxy Vertex. Float array avoids std430 vec3 padding.
layout(std430,binding=4) readonly buffer Vertices { float vertices[]; };
vec3 vertexValue(int i){
    return vec3(vertices[i],vertices[i+1],vertices[i+2]);
}
vec3 vertexPosition(int i){ return vertexValue(i*11); }

#ifdef HARDWARE
layout(binding=6) uniform accelerationStructureEXT scene;
int traceScene(vec3 origin,vec3 direction,out float distance){
    rayQueryEXT q;
    rayQueryInitializeEXT(q,scene,gl_RayFlagsOpaqueEXT,255,origin,.001,direction,100.);
    while(rayQueryProceedEXT(q)) {}
    if(rayQueryGetIntersectionTypeEXT(q,true)==gl_RayQueryCommittedIntersectionNoneEXT) return -1;
    distance=rayQueryGetIntersectionTEXT(q,true);
    // Material data follows the current world-space stream, even for a shared BLAS.
    return rayQueryGetIntersectionInstanceCustomIndexEXT(q,true)
         + rayQueryGetIntersectionPrimitiveIndexEXT(q,true);
}
#else
#include "bvh.glsl"
#endif

// Trace at most two specular segments. Only glossy hits continue.
bool reflectedColor(vec3 origin,vec3 direction,out vec3 radiance){
    radiance=vec3(0);
    vec3 throughput=vec3(1);
    for(int bounce=0;bounce<2;bounce++){
        float t;
        int index=traceScene(origin,direction,t);
        if(index<0){
            if(bounce==0) return false;
            radiance+=throughput*mix(skyLight()*.6,horizon()*energy.x,smoothstep(-.5,.5,direction.y));
            break;
        }
        int first=index*3;
        vec3 a=vertexPosition(first);
        vec3 b=vertexPosition(first+1)-a,c=vertexPosition(first+2)-a;
        vec3 n=cross(b,c);
        vec3 hit=origin+t*direction;
        vec3 p=hit-a;
        vec2 uv=vec2(dot(cross(p,c),n),dot(cross(b,p),n))/max(dot(n,n),1.e-25);
        float w=1.-uv.x-uv.y;
        int base=first*11;
        vec3 tint=vertexValue(base+3)*w+vertexValue(base+14)*uv.x+vertexValue(base+25)*uv.y;
        if(tint.r>1.01){
            radiance+=throughput*tint*.86;
            break;
        }
        vec3 smoothN=vertexValue(base+8)*w+vertexValue(base+19)*uv.x+vertexValue(base+30)*uv.y;
        n=normalize(dot(smoothN,smoothN)>.0001?smoothN:n);
        if(dot(n,direction)>0.) n=-n;
        origin=hit+n*.002;
        float nl=max(dot(n,sun.xyz),0.);
        float blocker;
        if(mode.y>.5 && nl>0. && traceScene(origin,sun.xyz,blocker)>=0) nl=0.;
        float metal=clamp(vertices[base+6]*w+vertices[base+17]*uv.x+vertices[base+28]*uv.y,0.,1.);
        float rough=clamp(vertices[base+7]*w+vertices[base+18]*uv.x+vertices[base+29]*uv.y,.045,1.);
        vec3 f0=mix(vec3(.04),clamp(tint,0.,1.),metal);
        vec3 f=f0+(max(vec3(1.-rough),f0)-f0)*pow(clamp(1.+dot(n,direction),0.,1.),5.);
        vec3 direct=sunTint.rgb*.68*sun.w*nl;
        radiance+=throughput*(1.-f)*(1.-metal)*tint*(skyLight()*(.76+.24*n.y)+direct);
        direction=reflect(direction,n);
        throughput*=f*(1.-.65*rough*rough);
        float gloss=bounce==0 ? 1.-smoothstep(.05,.65,rough) : 0.;
        vec3 env=mix(skyLight()*.6,horizon()*energy.x,smoothstep(-.5,.5,direction.y));
        radiance+=throughput*(1.-gloss)*env;
        if(gloss<=0.) break;
        throughput*=gloss;
    }
    return true;
}
