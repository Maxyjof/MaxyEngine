#version 450
#ifdef HARDWARE
#extension GL_EXT_ray_query : require
#endif
#include "environment.glsl"
layout(location=5) flat in int objectSlot;
layout(location=3) in vec2 material;
layout(location=4) in vec3 smoothNormal;
layout(location=0) in vec3 color;
layout(location=1) in vec3 world;
layout(location=2) in vec3 lightPos;
layout(location=0) out vec4 result;
layout(binding=1) uniform sampler2D shadow;
layout(std430,binding=2) readonly buffer Geometry { uint cells[]; };
layout(std430,binding=3) readonly buffer Volume { Irradiance field[]; };

// One cascade contains voxels, the active count, probe indices and block distances.
const int probeCount=32*16*32;
const int cellStride=128*64*128+1+2*probeCount;

// Filter occupancy in voxel-centre coordinates. A binary cell test made an entire
// probe switch on/off at once as the receiver crossed a voxel boundary.
float occupancy(vec3 v,int level) {
    vec3 t=fract(v-.5);
    ivec3 base=ivec3(floor(v-.5));
    float blocked=0.;
    for(int i=0;i<8;i++){
        ivec3 off=ivec3(i&1,(i>>1)&1,i>>2);
        ivec3 c=clamp(base+off,ivec3(0),ivec3(127,63,127));
        vec3 w=mix(1.-t,t,vec3(off));
        blocked+=w.x*w.y*w.z*float(cells[level*cellStride+c.x+128*(c.y+64*c.z)]!=0u);
    }
    return blocked;
}

float probeVisibility(vec3 p,ivec3 probe,int level){
    ivec3 target=probe*4+2;
    if(cells[level*cellStride+target.x+128*(target.y+64*target.z)]!=0u) return 0.;
    float blocked=0.;
    for(int k=1;k<=3;k++)
        blocked=max(blocked,occupancy(mix(p*4.,vec3(target),float(k)*.25),level));
    return 1.-smoothstep(.02,.85,blocked);
}

vec4 sampleCascade(vec3 n,int level,float spacing,out float fade) {
    // Work in probe units so visibility and normal bias scale with the voxel size.
    vec3 origin=clipInfo.xyz-vec3(16,8,16)*spacing;
    vec3 p=(world-origin)/spacing+n*.38;
    // Blend in continuous focus space. Keep the two-metre snap margin
    // and a half-probe interpolation footprint inside the valid volume.
    vec3 edge=vec3(16,8,16)-abs((world-blendCenter.xyz)/spacing+n*.38);
    float margin=.5+2./spacing;
    fade=smoothstep(margin,margin+1.5,min(edge.x,min(edge.y,edge.z)));
    if(fade==0.) return vec4(0);
    vec3 f=fract(p-.5);
    ivec3 cell=ivec3(floor(p-.5));
    vec4 value=vec4(0);
    float weight=0.;
    for(int i=0;i<8;i++){
        ivec3 off=ivec3(i&1,(i>>1)&1,i>>2);
        ivec3 c=clamp(cell+off,ivec3(0),ivec3(31,15,31));
        vec3 w=mix(1.-f,f,vec3(off));
        // Bias interpolation toward probes on the visible side of a surface.
        float front=smoothstep(-.21,.18,dot(vec3(c)+.5-p,n)+.38);
        float contribution=front*w.x*w.y*w.z;
        if(contribution<=0.) continue;
        contribution*=probeVisibility(p,c,level);
        Irradiance a=field[level*probeCount+c.x+32*(c.y+16*c.z)];
        weight+=contribution;
        value+=(a.base+2.*(a.dx*n.x+a.dy*n.y+a.dz*n.z))*contribution;
    }
    // Fade low-confidence interpolation into the ambient term without amplifying a lone probe.
    return clamp(value/max(.001,weight),vec4(0),vec4(3,3,3,1))*smoothstep(0.,.24,weight);
}
vec4 indirect(vec3 n) {
    float nearWeight, farWeight;
    vec4 localGI=sampleCascade(n,0,1.,nearWeight);
    if(nearWeight>=1.) return localGI;
    vec4 distantGI=sampleCascade(n,1,4.,farWeight);
    return mix(distantGI*farWeight,localGI,nearWeight);
}
#include "pbr.glsl"
void main() {
    vec3 normal=normalize(cross(dFdy(world),dFdx(world)));
    vec3 view=normalize(world*invCamera[2].w-invCamera[2].xyz);
    if(dot(smoothNormal,smoothNormal)>.0001) normal=normalize(smoothNormal);
    if(dot(normal,view)<0.) normal=-normal;
    float visibility=1.;
    if(mode.y>.5 && dot(normal,sun.xyz)>0.) {
#ifdef HARDWARE
        if(sunTint.w>.5) {
            // Sample a finite sun disc. The penumbra grows with blocker distance.
            vec3 tangent=normalize(cross(sun.xyz,vec3(0,1,0)));
            vec3 bitangent=cross(sun.xyz,tangent);
            vec3 origin=world+normal*.002;
            float blocked=0.;
            for(int i=0;i<12;i++){
                float phi=float(i)*2.399963;
                // Spread the first four samples across the disc before refining mixed coverage.
                float radius=sqrt((float((i*5+2)%12)+.5)/12.);
                vec3 ray=normalize(sun.xyz+.022*radius*(cos(phi)*tangent+sin(phi)*bitangent));
                rayQueryEXT q;
                rayQueryInitializeEXT(q,scene,gl_RayFlagsOpaqueEXT|gl_RayFlagsTerminateOnFirstHitEXT,255,origin,.001,ray,100.);
                while(rayQueryProceedEXT(q)) {}
                blocked+=float(rayQueryGetIntersectionTypeEXT(q,true)!=gl_RayQueryCommittedIntersectionNoneEXT);
                if(i==3 && (blocked==0. || blocked==4.)) { blocked*=3.; break; }
            }
            visibility=1.-blocked/12.;
        } else
#endif
        {
            vec2 uv=lightPos.xy*vec2(.5,-.5)+.5;
            if(all(greaterThan(uv,vec2(.002))) && all(lessThan(uv,vec2(.998))) && lightPos.z<1.) {
                vec2 texel=uv*textureSize(shadow,0)-.5;
                ivec2 center=ivec2(floor(texel));
                float sum=0.;
                float bias=clamp(.00032/max(dot(normal,sun.xyz),.1),.00052,.0032);
                for(int i=-1;i<=2;i++) for(int j=-1;j<=2;j++){
                    vec2 w=max(vec2(0.),2.-abs(vec2(i,j)-fract(texel)));
                    sum+=w.x*w.y*float(texelFetch(shadow,center+ivec2(i,j),0).r+bias<lightPos.z);
                }
                visibility=1.-sum/16.;
            }
        }
    }
    vec4 gi=vec4(0);
    if(mode.z>.5) gi=indirect(normal);
    vec3 ambient=skyLight()*(.76+.24*normal.y)*(1.-gi.a*.89);
    vec3 lit=shade(normal,view,ambient+gi.rgb*energy.y,visibility);
    if(color.r>1.01) lit=color*.86;
    float fog=clamp(max((1./gl_FragCoord.w-options.y-6)/28,(-world.y-2.4)/6)*energy.z,0,1);
    result=vec4(displayColor(mix(lit,horizon(),fog*.96)),float(objectSlot)/255.);
}
