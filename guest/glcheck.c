/* A guest-side OpenGL draw and readback with a DRM render node, GBM and EGL.
 * No X server, network or host device is needed. */
#include <dlfcn.h>
#include <fcntl.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>
#include <sys/ioctl.h>
#include <stdint.h>
#include <linux/fb.h>
#include <time.h>
#define LOAD(lib,res,f,...) res (*f)(__VA_ARGS__)=dlsym(lib,#f); if(!f){puts("SV GL missing " #f);return 2;}
#define GL(res,f,...) res (*f)(__VA_ARGS__)=eglGetProcAddress(#f); if(!f){puts("SV GL missing " #f);return 3;}
#define REQUIRE(expr) do{if(!(expr)){printf("SV GL failed=%s egl=%x\n",#expr,eglGetError());return 1;}}while(0)
typedef unsigned U;
/* Copy actual GL pixels to the primary QXL fbdev. This last transfer is on
 * the guest CPU. It does not require the renderer to own a scanout. */
static int present(const unsigned char *rgba){
    int fb=open("/dev/fb0",O_RDWR|O_CLOEXEC);
    struct fb_var_screeninfo v={0};
    struct fb_fix_screeninfo f={0};
    if(fb<0||ioctl(fb,FBIOGET_FSCREENINFO,&f)||ioctl(fb,FBIOGET_VSCREENINFO,&v))return 0;
    printf("SV FB name=%.16s width=%u height=%u bpp=%u\n",f.id,v.xres,v.yres,v.bits_per_pixel);
    if(!strstr(f.id,"qxl")||v.bits_per_pixel!=32||v.xres<640||v.yres<480||
        v.red.length!=8||v.green.length!=8||v.blue.length!=8)return 0;
    const unsigned side=320;
    uint32_t row[320];
    const unsigned left=(v.xres-side)/2,top=(v.yres-side)/2;
    for(unsigned y=0;y<side;y++){
        for(unsigned x=0;x<side;x++){
            const unsigned char *src=rgba+((63-y/5)*64+x/5)*4;
            row[x]=((uint32_t)src[0]<<v.red.offset)|((uint32_t)src[1]<<v.green.offset)|((uint32_t)src[2]<<v.blue.offset);
        }
        off_t pos=(off_t)(top+v.yoffset+y)*f.line_length+(off_t)(left+v.xoffset)*4;
        if(pwrite(fb,row,sizeof(row),pos)!=(ssize_t)sizeof(row)){
            perror("fbdev");close(fb);return 0;
        }
    }
    close(fb);
    printf("SV PRESENT left=%u top=%u size=%u copy=fbdev\n",left,top,side);
    return 1;
}
static double monotonic(void){
    struct timespec t;
    clock_gettime(CLOCK_MONOTONIC,&t);
    return t.tv_sec+t.tv_nsec*1e-9;
}
int main(void){
    setvbuf(stdout,NULL,_IOLBF,0);
    void *gbm=dlopen("libgbm.so.1",RTLD_NOW|RTLD_GLOBAL);
    if(!gbm){puts(dlerror());return 2;}
    void *egl=dlopen("libEGL.so.1",RTLD_NOW|RTLD_GLOBAL);
    if(!egl){puts(dlerror());return 2;}
    LOAD(gbm,void*,gbm_create_device,int)
    LOAD(egl,void*,eglGetPlatformDisplay,U,void*,const long*)
    LOAD(egl,U,eglBindAPI,U)
    LOAD(egl,U,eglInitialize,void*,int*,int*)
    LOAD(egl,U,eglGetError,void)
    LOAD(egl,void*,eglGetProcAddress,const char*)
    LOAD(egl,U,eglChooseConfig,void*,const int*,void**,int,int*)
    LOAD(egl,void*,eglCreateContext,void*,void*,void*,const int*)
    LOAD(egl,U,eglMakeCurrent,void*,void*,void*,void*)
    int fd=open("/dev/dri/renderD128",O_RDWR|O_CLOEXEC);
    if(fd<0)fd=open("/dev/dri/card0",O_RDWR|O_CLOEXEC);
    if(fd<0){perror("DRM node");return 1;}
    void *gpu=gbm_create_device(fd);
    REQUIRE(gpu);
    void *dpy=eglGetPlatformDisplay(0x31d7,gpu,NULL); /* EGL_PLATFORM_GBM_KHR */
    int major=0,minor=0;
    REQUIRE(dpy && eglInitialize(dpy,&major,&minor));
    REQUIRE(eglBindAPI(0x30a2)); /* EGL_OPENGL_API */
    int n=0;
    void *cfg=NULL;
    int attrs[]={0x3040,8,0x3033,0,0x3038};
    REQUIRE(eglChooseConfig(dpy,attrs,&cfg,1,&n)&&n!=0);
    void *ctx=eglCreateContext(dpy,cfg,NULL,NULL);
    REQUIRE(ctx && eglMakeCurrent(dpy,NULL,NULL,ctx));
    GL(const char*,glGetString,U)
    GL(U,glGetError,void)
    GL(void,glGenTextures,int,U*)
    GL(void,glBindTexture,U,U)
    GL(void,glTexImage2D,U,int,int,int,int,int,U,U,const void*)
    GL(void,glGenFramebuffers,int,U*)
    GL(void,glBindFramebuffer,U,U)
    GL(void,glFramebufferTexture2D,U,U,U,U,int)
    GL(U,glCheckFramebufferStatus,U)
    GL(void,glViewport,int,int,int,int)
    GL(void,glClearColor,float,float,float,float)
    GL(void,glClear,U)
    GL(U,glCreateShader,U)
    GL(void,glShaderSource,U,int,const char*const*,const int*)
    GL(void,glCompileShader,U)
    GL(void,glGetShaderiv,U,U,int*)
    GL(void,glGetShaderInfoLog,U,int,int*,char*)
    GL(U,glCreateProgram,void)
    GL(void,glAttachShader,U,U)
    GL(void,glLinkProgram,U)
    GL(void,glGetProgramiv,U,U,int*)
    GL(void,glUseProgram,U)
    GL(void,glBindAttribLocation,U,U,const char*)
    GL(void,glGenBuffers,int,U*)
    GL(void,glBindBuffer,U,U)
    GL(void,glBufferData,U,long,const void*,U)
    GL(void,glEnableVertexAttribArray,U)
    GL(void,glVertexAttribPointer,U,int,U,unsigned char,int,const void*)
    GL(void,glDrawArrays,U,int,int)
    GL(void,glReadPixels,int,int,int,int,U,U,void*)
    GL(void,glFinish,void)
    const char *renderer=glGetString(0x1f01);
    printf("SV GL EGL=%d.%d vendor=%s version=%s renderer=%s\n",major,minor,glGetString(0x1f00),glGetString(0x1f02),renderer);
    U texture=0,fb=0,array=0;
    glGenTextures(1,&texture);
    glBindTexture(0x0de1,texture);
    glTexImage2D(0x0de1,0,0x8058,64,64,0,0x1908,0x1401,NULL);
    glGenFramebuffers(1,&fb);
    glBindFramebuffer(0x8d40,fb);
    glFramebufferTexture2D(0x8d40,0x8ce0,0x0de1,texture,0);
    REQUIRE(glCheckFramebufferStatus(0x8d40)==0x8cd5);
    glViewport(0,0,64,64);
    glClearColor(1,0,0,1);
    glClear(0x4000);
    const char *shaders[]={
        "#version 120\nattribute vec2 v; void main(){gl_Position=vec4(v,0.0,1.0);}",
        "#version 120\nvoid main(){gl_FragColor=vec4(0.0,1.0,0.0,1.0);}"};
    U prog=glCreateProgram();
    for(int i=0;i<2;i++){
        U shader=glCreateShader(i?0x8b30:0x8b31);
        glShaderSource(shader,1,&shaders[i],NULL);
        glCompileShader(shader);
        int ok=0;glGetShaderiv(shader,0x8b81,&ok);
        if(!ok){char reason[512]={0};glGetShaderInfoLog(shader,511,NULL,reason);puts(reason);return 1;}
        glAttachShader(prog,shader);
    }
    glBindAttribLocation(prog,0,"v");
    glLinkProgram(prog);
    int linked=0;glGetProgramiv(prog,0x8b82,&linked);
    REQUIRE(linked);
    glUseProgram(prog);
    const float verts[6]={-1,-1,1,-1,-1,1};
    glGenBuffers(1,&array);
    glBindBuffer(0x8892,array);
    glBufferData(0x8892,sizeof(verts),verts,0x88e4);
    glEnableVertexAttribArray(0);
    glVertexAttribPointer(0,2,0x1406,0,0,NULL);
    glDrawArrays(4,0,3);
    unsigned char pixels[64*64*4]={0};
    glReadPixels(0,0,64,64,0x1908,0x1401,pixels);
    glFinish();
    U errors=0,checked=0;
    for(int y=0;y<64;y++)for(int x=0;x<64;x++){
        if(x+y==63)continue; /* Exclude samples directly on the shared edge. */
        unsigned char *p=pixels+(y*64+x)*4;
        int green=x+y<63;
        if(p[0]!=(green?0:255)||p[1]!=(green?255:0)||p[2]!=0||p[3]!=255)errors++;
        checked++;
    }
    U status=glGetError();
    printf("SV GL triangle_pixels=%u errors=%u gl_error=%x\n",checked,errors,status);
    if(errors||status)return 1;
    if(!renderer||!strstr(renderer,"virgl"))return 4;
    glTexImage2D(0x0de1,0,0x8058,800,600,0,0x1908,0x1401,NULL);
    REQUIRE(glCheckFramebufferStatus(0x8d40)==0x8cd5);
    glViewport(0,0,800,600);glFinish();
    double t=monotonic();
    for(int i=0;i<160;i++){
        glClearColor(i/160.0f,0,0,1);glClear(0x4000);
        glDrawArrays(4,0,3);
    }
    glFinish();
    double ms=(monotonic()-t)*1000;
    status=glGetError();
    printf("SV GL batch=160 width=800 height=600 elapsed_ms=%.3f gl_error=%x\n",ms,status);
    if(status)return 1;
    if(present(pixels))sleep(5);
    return 0;
}
