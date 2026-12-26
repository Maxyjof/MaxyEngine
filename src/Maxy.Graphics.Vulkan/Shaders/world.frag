#version 450
#include "environment.glsl"
layout(location=0) in vec3 color;
layout(location=1) in vec3 world;
layout(location=2) in vec3 lightPos;
layout(location=0) out vec4 result;
layout(binding=1) uniform sampler2D shadow;
layout(std430,binding=2) readonly buffer Geometry { uint cells[]; };
layout(std430,binding=3) readonly buffer Volume { Irradiance field[]; };

bool visibleProbe(vec3 biasedPoint,ivec3 probe){
    // Adjacent probes are four voxels apart. Four samples along the segment
    // advance at most one cell per axis and include the probe itself.
    // Start from the normal-biased receiver, outside its own surface voxel.
    vec3 from=biasedPoint*4.;
    vec3 to=vec3(probe)*4.+2.;
    for(int k=1;k<=4;k++){
        vec3 v=mix(from,to,float(k)*.25);
        if(any(lessThan(v,vec3(0))) || any(greaterThanEqual(v,vec3(128,64,128)))) return false;
        ivec3 c=ivec3(v);
        if(cells[c.x+128*(c.y+64*c.z)]!=0u) return false;
    }
    return true;
}

vec4 indirect(vec3 n) {
    vec3 p=world+vec3(16,4,16)+n*.38;
    vec3 edge=min(p,vec3(32,16,32)-p);
    float fade=smoothstep(.5,2.,min(edge.x,min(edge.y,edge.z)));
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
        if(contribution<=0. || !visibleProbe(p,c)) continue;
        Irradiance a=field[c.x+32*(c.y+16*c.z)];
        weight+=contribution;
        value+=(a.base+2.*(a.dx*n.x+a.dy*n.y+a.dz*n.z))*contribution;
    }
    return clamp(value/max(.01,weight),vec4(0),vec4(3,3,3,1))*fade;
}
void main() {
    vec3 normal=normalize(cross(dFdy(world),dFdx(world)));
    float diffuse=max(dot(normal,sun.xyz),0.);
    float visibility=1.;
    vec2 uv=lightPos.xy*vec2(.5,-.5)+.5;
    ivec2 center=ivec2(uv*textureSize(shadow,0));
    if(mode.y>.5 && all(greaterThan(uv,vec2(.002))) && all(lessThan(uv,vec2(.998))) && lightPos.z<1) {
        float sum=0;
        for(int i=-1;i<=1;i++) for(int j=-1;j<=1;j++)
            sum+=float(texelFetch(shadow,center+ivec2(i,j),0).r+.0015<lightPos.z);
        visibility-=sum*.104;
    }
    vec4 gi=vec4(0);
    if(mode.z>.5) gi=indirect(normal);
    vec3 ambient=skyLight()*(.76+.24*normal.y)*(1.-gi.a*.89);
    vec3 lit=color*(ambient+sunTint.rgb*.68*sun.w*diffuse*visibility+gi.rgb*energy.y);
    if(color.r>1.01) lit=color*.86;
    float fog=clamp(max((1./gl_FragCoord.w-options.y-6)/28,(-world.y-2.4)/6)*energy.z,0,1);
    result=vec4(displayColor(mix(lit,horizon(),fog*.96)),1.);
}
