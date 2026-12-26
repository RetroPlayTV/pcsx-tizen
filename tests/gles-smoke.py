"""Run from Linux with Mesa EGL/GLES. Exercises the actual fragment body, not DALi."""
import os, ctypes as c
from pathlib import Path
os.environ.setdefault("EGL_PLATFORM", "surfaceless")
egl, gl = c.CDLL("libEGL.so.1"), c.CDLL("libGLESv2.so.2")
I,U,P,S,F=c.c_int,c.c_uint,c.c_void_p,c.c_char_p,c.c_float

def bind(lib, name, result, *params):
    f=getattr(lib,name)
    f.restype,f.argtypes=result,params
    return f

def fn(name, result, *params):
    return bind(gl,'gl'+name,result,*params)

def arr(*values):
    return (I*len(values))(*values)

end=0x3038
d=bind(egl,'eglGetDisplay',P,P)(None)
assert bind(egl,'eglInitialize',U,P,P,P)(d,None,None)
conf=P()
count=I()
assert bind(egl,'eglChooseConfig',U,P,P,P,I,P)(d,arr(0x3033,1,0x3040,4,0x3024,8,0x3023,8,0x3022,8,end),c.byref(conf),1,c.byref(count)) and count.value
surf=bind(egl,'eglCreatePbufferSurface',P,P,P,P)(d,conf,arr(0x3057,32,0x3056,32,end))
ctx=bind(egl,'eglCreateContext',P,P,P,P,P)(d,conf,None,arr(0x3098,2,end))
assert surf and ctx and bind(egl,'eglMakeCurrent',U,P,P,P,P)(d,surf,surf,ctx)
print(fn('GetString',S,U)(0x1F01).decode())
body=(Path(__file__).resolve().parents[1]/'tizen/dotnet-host/TvFragment.cs').read_text().split('Body = @"')[1].split('";')[0]
vert='attribute vec2 a; varying mediump vec2 vTexCoord; void main(){vTexCoord=a*0.5+0.5;gl_Position=vec4(a,0.,1.);}'
def check(kind,obj,key):
    ok=I()
    fn('Get'+kind+'iv',None,U,U,P)(obj,key,c.byref(ok))
    if not ok.value:
        buf=c.create_string_buffer(4096)
        fn('Get'+kind+'InfoLog',None,U,I,P,P)(obj,4096,None,buf)
        raise ValueError(buf.value)
def shader(kind,source):
    obj=fn('CreateShader',U,U)(kind)
    fn('ShaderSource',None,U,I,P,P)(obj,1,c.byref(S(source.encode())),None)
    fn('CompileShader',None,U)(obj)
    check('Shader',obj,0x8b81)
    return obj
vs=shader(0x8b31,vert)
vertices=(F*8)(-1,-1,1,-1,-1,1,1,1)
tex=U()
fn('GenTextures',None,I,P)(1,c.byref(tex))
fn('BindTexture',None,U,U)(3553,tex)
for key in (10240,10241): fn('TexParameteri',None,U,U,I)(3553,key,9729)
pixels=bytes(v for y in range(8) for x in range(8) for v in (x*30,y*30,180 if x>y else 60,255))
fn('TexImage2D',None,U,I,I,I,I,I,U,U,P)(3553,0,6408,8,8,0,6408,5121,pixels)
fn('Viewport',None,I,I,I,I)(0,0,32,32)
for mode in range(1,5):
    for compare in range(2):
        program=fn('CreateProgram',U)()
        fs=shader(0x8b30,f'#define MODE {mode}\n#define SIZE vec2(8.0,8.0)\n#define COMPARE {compare}\n'+body)
        for sh in (vs,fs): fn('AttachShader',None,U,U)(program,sh)
        fn('LinkProgram',None,U)(program)
        check('Program',program,0x8b82)
        fn('UseProgram',None,U)(program)
        loc=fn('GetAttribLocation',I,U,S)(program,b'a')
        fn('EnableVertexAttribArray',None,U)(loc)
        fn('VertexAttribPointer',None,U,I,U,U,I,P)(loc,2,5126,0,0,vertices)
        u=fn('GetUniformLocation',I,U,S)(program,b'uColor')
        fn('Uniform4f',None,I,F,F,F,F)(u,1,1,1,1)
        fn('DrawArrays',None,U,I,I)(5,0,4)
        out=(c.c_ubyte*4096)()
        fn('ReadPixels',None,I,I,I,I,U,U,P)(0,0,32,32,6408,5121,out)
        assert fn('GetError',U)()==0 and max(out[::4])>120 and min(out[::4])<50
        print('PASS mode',mode,'compare',compare,'RGB sum',sum(out)-255*1024)
