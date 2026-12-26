using System.Globalization;

namespace PcsxTizenTv;

// Experimental DALi ImageVisual fragment programs. Keep the stock vertex
// transform, texture lease, alpha and UI composition. No second EGL window.
internal static class TvFragment
{
    internal static string Source(int mode, int width, int height, bool compare)
    {
        var header = "#define MODE " + mode + "\n#define SIZE vec2(" +
            width.ToString(CultureInfo.InvariantCulture) + ".0," + height.ToString(CultureInfo.InvariantCulture) +
            ".0)\n#define COMPARE " + (compare ? "1" : "0") + "\n";
        return header + Body;
    }
    internal const string Body = @"
#ifdef GL_FRAGMENT_PRECISION_HIGH
precision highp float;
#else
precision mediump float;
#endif
varying mediump vec2 vTexCoord;
uniform sampler2D sTexture;
uniform lowp vec4 uColor;
vec3 at(vec2 p) {
    return texture2D(sTexture,clamp(p,0.5/SIZE,1.0-0.5/SIZE)).rgb;
}
float luma(vec3 rgb){return dot(rgb,vec3(0.299,0.587,0.114));}
float kernel(float t){
    float a=abs(t)*3.14159265;
    if(a<0.001) return 1.0;
    return 2.0*sin(a)*sin(0.5*a)/(a*a);
}
vec3 effect(vec2 uv){
    vec2 stepUV=1.0/SIZE;
    vec3 m=at(uv);
#if MODE == 3
    float line=0.86-0.14*cos(6.2831853*uv.y*SIZE.y);
    return m*line;
#elif MODE == 4
    vec2 pos=uv*SIZE-0.5;
    vec2 base=floor(pos);
    vec2 f=pos-base;
    vec3 sum=vec3(0.0);
    float total=0.0;
    for(int j=-1;j<=2;j++){
        for(int i=-1;i<=2;i++){
            vec2 k=vec2(float(i),float(j));
            float weight=kernel(k.x-f.x)*kernel(k.y-f.y);
            sum+=at((base+k+0.5)*stepUV)*weight;
            total+=weight;
        }
    }
    return clamp(sum/total,0.0,1.0);
#elif MODE == 2
    vec3 l=at(uv-vec2(stepUV.x,0.0)), r=at(uv+vec2(stepUV.x,0.0));
    vec3 t=at(uv-vec2(0.0,stepUV.y)), b=at(uv+vec2(0.0,stepUV.y));
    vec3 lo=min(m,min(min(l,r),min(t,b))), hi=max(m,max(max(l,r),max(t,b)));
    vec3 amp=sqrt(clamp(min(lo,1.0-hi)/max(hi,vec3(0.001)),0.0,1.0));
    vec3 weight=-0.15*amp;
    return clamp((m+weight*(l+r+t+b))/(1.0+4.0*weight),0.0,1.0);
#else
    float a=luma(at(uv-stepUV)), b=luma(at(uv+stepUV*vec2(1.0,-1.0)));
    float c=luma(at(uv+stepUV*vec2(-1.0,1.0))), d=luma(at(uv+stepUV));
    float low=min(luma(m),min(min(a,b),min(c,d)));
    float high=max(luma(m),max(max(a,b),max(c,d)));
    if(high-low<max(0.035,0.125*high)) return m;
    vec2 dir=vec2(c+d-a-b,a+c-b-d);
    dir=stepUV*clamp(dir/(min(abs(dir.x),abs(dir.y))+0.02),-6.0,6.0);
    vec3 inner=0.5*(at(uv-dir/6.0)+at(uv+dir/6.0));
    vec3 outer=inner*0.5+0.25*(at(uv-dir*0.5)+at(uv+dir*0.5));
    float v=luma(outer);
    return v<low || v>high ? inner : outer;
#endif
}
void main(){
    vec2 uv=vTexCoord;
    vec4 pixel=texture2D(sTexture,uv);
#if COMPARE == 1
    if(uv.x<0.5){gl_FragColor=pixel*uColor; return;}
#endif
    gl_FragColor=vec4(effect(uv),pixel.a)*uColor;
}";
}
