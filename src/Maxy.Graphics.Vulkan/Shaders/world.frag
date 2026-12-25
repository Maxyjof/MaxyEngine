#version 450
layout(location=0) in vec3 color;
layout(location=1) in vec3 world;
layout(location=2) in vec3 lightPos;
layout(location=0) out vec4 result;
layout(binding=0) uniform Scene { mat4 camera; mat4 light; vec4 options; };
layout(binding=1) uniform sampler2D shadow;
void main() {
    vec3 normal=normalize(cross(dFdy(world),dFdx(world)));
    if(normal.y<-.01) normal=-normal;
    float diffuse=clamp(dot(normal, normalize(vec3(-.6,1,-.38))),0,1);
    float ao=1;
    vec2 uv=lightPos.xy*vec2(.5,-.5)+.5;
    ivec2 center=ivec2(uv*textureSize(shadow,0));
    if(all(greaterThan(uv,vec2(.002))) && all(lessThan(uv,vec2(.998))) && lightPos.z<1) {
        float sum=0;
        for(int i=-1;i<=1;i++) for(int j=-1;j<=1;j++)
            sum+=float(texelFetch(shadow,center+ivec2(i,j),0).r+.0015<lightPos.z);
        ao-=sum*.095;
    }
    vec3 lit=color*(vec3(.56,.64,.78)+vec3(.61,.49,.32)*diffuse*ao);
    if(color.r>1.01) lit=color*.86;
    vec2 grid=abs(fract(world.xz-.5)-.5)/max(fwidth(world.xz),vec2(.0001));
    if(options.z>0 && abs(world.y)<.001 && normal.y>.99) {
        lit=mix(lit,vec3(.96,1,.95),.39*(1.-clamp(min(grid.x,grid.y),0,1)));
    }
    float fog=clamp(max((1./gl_FragCoord.w-options.y-6)/28,(-world.y-2.4)/6),0,1);
    result=vec4(mix(lit,vec3(.7,.82,.91),fog*.96),1.);
}
