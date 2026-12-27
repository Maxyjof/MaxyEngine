#if defined(HARDWARE) || defined(SOFTWARE)
#include "reflection.glsl"
#endif

vec3 fresnel(vec3 f0,float cosine){
    return f0+(1.-f0)*pow(1.-clamp(cosine,0.,1.),5.);
}

// GGX normal distribution and height-correlated Smith visibility.
// Sun intensity is calibrated as irradiance divided by pi.
vec3 shade(vec3 n,vec3 v,vec3 diffuseLight,float shadowFactor){
    float metal=clamp(material.x,0.,1.);
    float rough=clamp(material.y,.045,1.);
    vec3 albedo=clamp(color,0.,1.);
    vec3 f0=mix(vec3(.04),albedo,metal);
    float nv=max(dot(n,v),.001);
    float nl=max(dot(n,sun.xyz),0.);
    vec3 h=normalize(v+sun.xyz);
    float nh=max(dot(n,h),0.);
    float a=rough*rough, a2=a*a;
    float d=nh*nh*(a2-1.)+1.;
    float distribution=a2/(d*d);
    float g1=nl*sqrt(nv*nv*(1.-a2)+a2);
    float g2=nv*sqrt(nl*nl*(1.-a2)+a2);
    vec3 f=fresnel(f0,dot(h,v));
    vec3 spec=f*distribution*.5/max(.0001,g1+g2);
    vec3 diffuse=albedo*(1.-metal);
    vec3 direct=((1.-f)*diffuse+spec)*sunTint.rgb*.68*sun.w*nl*shadowFactor;

    vec3 r=reflect(-v,n);
    vec3 env=mix(skyLight()*.6,horizon()*energy.x,smoothstep(-.5,.5,r.y));
    env=mix(env,skyLight(),a);
#if defined(HARDWARE) || defined(SOFTWARE)
    float gloss=1.-smoothstep(.05,.65,rough);
#ifdef HARDWARE
    // Integrate a rotated four-point pixel footprint on curved mirrors. A single
    // reflection ray can skip narrow highlights on small, high-curvature objects.
    vec3 dx=dFdx(r),dy=dFdy(r);
    if(gloss>0. && metal>.3 && dot(dx,dx)+dot(dy,dy)>.00004){
        vec3 sum=vec3(0);
        for(int i=0;i<4;i++){
            vec3 offset=(i<2 ? .375*dx+.125*dy : .125*dx-.375*dy)*(i%2==0 ? 1. : -1.);
            vec3 hit;
            bool found=reflectedColor(world+n*.002,normalize(r+offset),hit);
            sum+=found ? hit : env;
        }
        env=mix(env,sum*.25,gloss);
    } else
#endif
    if(gloss>0.){
        vec3 hit;
        if(reflectedColor(world+n*.002,r,hit)) env=mix(env,hit,gloss);
    }
#endif
    vec3 grazing=f0+(max(vec3(1.-rough),f0)-f0)*pow(1.-min(nv,1.),5.);
    return direct+(1.-grazing)*diffuse*diffuseLight+env*grazing*(1.-.65*a);
}
