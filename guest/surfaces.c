/* Keep a set of Linux QXL DRM surfaces mapped and verify independent contents.
 * Read the guest QXL driver's own allocation counters when present. */
#define _GNU_SOURCE
#include <errno.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>
#include <fcntl.h>
#include <drm/drm.h>
#include <drm/qxl_drm.h>
#include <sys/ioctl.h>
#include <sys/mman.h>

#define UNIT (1024u * 1024u)
#define ROW 8192u
#define ALLOCATION (16u*UNIT)
#define MAX_OBJECTS 320
#define STEP 65536u
struct Surface {
    uint32_t handle,bytes;
    volatile uint32_t *data;
};
static struct Surface objects[MAX_OBJECTS];
static uint64_t bar_size[6];
static int resources(void){
    FILE *f=fopen("/sys/class/drm/card0/device/resource","r");
    if(!f)return 1;
    for(int i=0;i<6;i++){
        unsigned long long start,end,flags;
        if(fscanf(f,"%llx %llx %llx",&start,&end,&flags)!=3)break;
        if(end>start&&(flags&0x200)){
            bar_size[i]=end-start+1;
        }
    }
    fclose(f);
    return !bar_size[4]||bar_size[4]%ALLOCATION||bar_size[4]>(uint64_t)MAX_OBJECTS*ALLOCATION;
}
static uint32_t value(uint32_t index,uint32_t offset){
    return ((index*(ALLOCATION/4)+offset)*0x9e3779b1u)^0x5e6d71c7u;
}
/* qxl_ttm_debugfs_init exposes the TTM_PL_PRIV manager as qxl_surf_mm.
 * Read counters only. This is optional on distribution kernels without debugfs. */
static long long usage(const char *pool){
    char path[128],line[256];
    snprintf(path,sizeof path,"/sys/kernel/debug/dri/0/%s",pool);
    FILE *f=fopen(path,"r");
    if(!f){perror(pool);return -1;}
    long long bytes=-1;
    while(fgets(line,sizeof line,f)){
        if(sscanf(line," usage: %lld",&bytes)==1)break;
    }
    fclose(f);
    return bytes;
}
static long long report(const char *stage){
    long long surface=usage("qxl_surf_mm");
    printf("SV TTM stage=%s surface_bytes=%lld primary_bytes=%lld\n",
        stage,surface,usage("qxl_mem_mm"));
    return surface;
}
int main(void){
    setvbuf(stdout,NULL,_IOLBF,0);
    int fd=open("/dev/dri/card0",O_RDWR);
    if(fd<0){perror("DRM");return 1;}
    char driver[64]={0};
    struct drm_version v={.name_len=63,.name=driver};
    if(ioctl(fd,DRM_IOCTL_VERSION,&v) || strcmp(driver,"qxl") || resources() || sysconf(_SC_PAGESIZE)!=4096){
        puts("SV GEM unsupported");return 1;
    }
    long long before=report("before");
    if(before<0 || (uint64_t)before>=bar_size[4])return 1;
    uint64_t goal=bar_size[4]-before,allocated=0;
    /* Split the actual free intervals instead of assuming that the scanout
       starts at page zero. A surface cannot straddle a used interval. */
    uint32_t sizes[MAX_OBJECTS]={0};
    unsigned count=0;
    FILE *range=fopen("/sys/kernel/debug/dri/0/qxl_surf_mm","r");
    if(!range)return 1;
    char line[256];
    uint64_t planned=0;
    while(fgets(line,sizeof line,range)){
        unsigned long long from,to,pages;
        if(!strstr(line,": free") || sscanf(line," %llx-%llx: %llu:",&from,&to,&pages)!=3)continue;
        if(to<=from || to-from!=pages || to>bar_size[4]/4096)return 1;
        uint64_t length=pages*4096;
        while(length){
            if(count>=MAX_OBJECTS)return 1;
            uint32_t span=length>ALLOCATION?ALLOCATION:(uint32_t)length;
            sizes[count++]=span;length-=span;planned+=span;
        }
    }
    fclose(range);
    if(planned!=goal){printf("SV TTM free_bytes=%llu expected=%llu\n",(unsigned long long)planned,(unsigned long long)goal);return 1;}
    printf("SV GEM planned=%u bar_bytes=%llu\n",count,(unsigned long long)bar_size[4]);
    /* qxl_alloc_surf_ioctl reserves (height + 1) * stride. Use 16 MiB
       including the extra row and smaller objects to fill gaps around fbcon. */
    unsigned made=0;
    size_t usable=0;
    for(unsigned i=0;i<count;i++){
        uint32_t span=sizes[i];
        uint32_t stride=span>ROW&&span%ROW==0?ROW:span>=8192?4096:2048;
        uint32_t pixels=span-stride;
        objects[i].bytes=pixels;
        struct drm_qxl_alloc_surf s={.format=32,.width=stride/4,.height=pixels/stride,.stride=(int32_t)stride};
        if(ioctl(fd,DRM_IOCTL_QXL_ALLOC_SURF,&s)){perror("alloc_surf");break;}
        struct drm_qxl_map m={.handle=s.handle};
        if(ioctl(fd,DRM_IOCTL_QXL_MAP,&m)){perror("qxl_map");break;}
        objects[i].handle=s.handle;
        volatile uint32_t *p=mmap(NULL,pixels,PROT_READ|PROT_WRITE,MAP_SHARED,fd,m.offset);
        if(p==MAP_FAILED){perror("mmap");break;}
        objects[i].data=p;
        for(uint32_t j=0;j<pixels/4;j+=STEP/4)p[j]=value(i,j);
        p[pixels/4-1]=value(i,pixels/4-1);
        made++;allocated+=span;usable+=pixels;
    }
    __sync_synchronize();
    size_t checked=0,bad=0;
    report("mapped");
    for(unsigned k=made;k>0;k--){
        unsigned i=k-1;
        uint32_t pixels=objects[i].bytes;
        volatile uint32_t *p=objects[i].data;
        for(uint32_t j=0;j<pixels/4;j+=STEP/4){
            bad+=p[j]!=value(i,j);checked++;
        }
        bad+=p[pixels/4-1]!=value(i,pixels/4-1);checked++;
    }
    printf("SV GEM objects=%u allocation_bytes=%llu pixel_bytes=%llu checked_bytes=%zu stride_bytes=%u errors=%zu\n",
        made,(unsigned long long)allocated,(unsigned long long)usable,checked*4,STEP,bad);
    long long verified=report("verified");
    if(verified!=(long long)bar_size[4]){
        FILE *ranges=fopen("/sys/kernel/debug/dri/0/qxl_surf_mm","r");
        if(ranges){
            char line[256];
            while(fgets(line,sizeof line,ranges))if(strstr(line,"free")||strstr(line,"size:"))printf("SV POOL %s",line);
            fclose(ranges);
        }
    }
    for(unsigned i=0;i<made;i++){
        munmap((void*)objects[i].data,objects[i].bytes);
        struct drm_gem_close g={.handle=objects[i].handle};
        if(ioctl(fd,DRM_IOCTL_GEM_CLOSE,&g))return 1;
    }
    report("released");
    close(fd);
    return made!=count||bad!=0||verified!=(long long)bar_size[4]||allocated!=goal;
}
