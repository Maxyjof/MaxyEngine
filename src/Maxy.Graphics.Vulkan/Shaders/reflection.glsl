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
    return rayQueryGetIntersectionPrimitiveIndexEXT(q,true);
}
#else
#include "bvh.glsl"
#endif

bool reflectedColor(vec3 origin,vec3 direction,out vec3 radiance){
    float t;
    int index=traceScene(origin,direction,t);
    if(index<0) return false;
    int first=index*3;
    vec3 a=vertexPosition(first);
    vec3 b=vertexPosition(first+1)-a,c=vertexPosition(first+2)-a;
    vec3 n=cross(b,c);
    vec3 p=origin+t*direction-a;
    vec2 uv=vec2(dot(cross(p,c),n),dot(cross(b,p),n))/max(dot(n,n),1.e-25);
    vec3 tint=vertexValue(first*11+3)*(1.-uv.x-uv.y)
             +vertexValue(first*11+14)*uv.x+vertexValue(first*11+25)*uv.y;
    n=normalize(n);
    if(dot(n,direction)>0.) n=-n;
    radiance=tint.r>1.01 ? tint*.86 :
        tint*(skyLight()*(.76+.24*n.y)+sunTint.rgb*.68*sun.w*max(dot(n,sun.xyz),0.));
    return true;
}
