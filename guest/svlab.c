/* SandVisor Linux lab. Uses virtual devices inside the disposable guest only. */
#define _GNU_SOURCE
#include <dirent.h>
#include <errno.h>
#include <fcntl.h>
#include <inttypes.h>
#include <linux/fs.h>
#include <linux/input.h>
#include <poll.h>
#include <signal.h>
#include <drm/drm.h>
#include <drm/qxl_drm.h>
#include <drm/drm_mode.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/ioctl.h>
#include <sys/mman.h>
#include <sys/stat.h>
#include <sys/utsname.h>
#include <time.h>
#include <unistd.h>
#define MIB (1024UL * 1024)
#define PTR(p) ((uintptr_t)(p))
static const char marker[]="SandVisor offline scratch v1 62af8f17 ";
static const char disk[]="/dev/sda";
static double now(void){
    struct timespec ts;
    clock_gettime(CLOCK_MONOTONIC,&ts);
    return ts.tv_sec+ts.tv_nsec*1e-9;
}
static long memory(const char *key){
    FILE *f=fopen("/proc/meminfo","r");
    if(!f)return -1;
    char line[200]; long v=-1;
    while(fgets(line,sizeof line,f)) if(!strncmp(line,key,strlen(key))){
        v=atol(line+strlen(key));break;
    }
    fclose(f);
    return v;
}
static unsigned number(const char *dir,const char *field){
    char path[512]; unsigned x=0;
    snprintf(path,sizeof path,"%s/%s",dir,field);
    FILE *f=fopen(path,"r");
    if(f){if(fscanf(f,"%x",&x)!=1)x=0;fclose(f);}
    return x;
}
static char config[512];
static int read_conf(int fd){
    uint64_t size=0;
    return fd>=0 && ioctl(fd,BLKGETSIZE64,&size)==0 && size==1024*MIB &&
        pread(fd,config,sizeof config,64*MIB)==sizeof config &&
        memcmp(config,marker,strlen(marker))==0 && config[sizeof(config)-1]==0;
}
static const char *mode(int wait){
    for(int i=0;i<(wait?40:1);i++){
        int fd=open(disk,O_RDONLY);
        if(fd>=0){
            int ok=read_conf(fd);
            close(fd);
            if(!ok)break;
            const char *m=config+strlen(marker);
            for(int k=0;k<3;k++){
                const char *id=(const char *[]){"bench","probe","surfaces"}[k];
                if(!strncmp(m,id,strlen(id)) && m[strlen(id)]==' ')return id;
            }
            break;
        }
        if(wait)usleep(50000);
    }
    return "shell";
}
static int params(int idx){
    int sec=0,mb=0;
    if(sscanf(config+strlen(marker),"%*s %d %d",&sec,&mb)!=2)return 0;
    return idx?mb:sec;
}
static uint32_t pattern(uint32_t pos){
    return 0xb6d2715bu ^ (pos * 0x9e3779b1U);
}
static int pci(int verify){
    DIR *dir=opendir("/sys/bus/pci/devices");
    if(!dir)return 1;
    struct dirent *d; int result=1;
    while((d=readdir(dir))){
        char path[512],res[600];
        snprintf(path,sizeof path,"/sys/bus/pci/devices/%s",d->d_name);
        if((number(path,"class")>>16)!=3)continue;
        unsigned vendor=number(path,"vendor"),device=number(path,"device");
        snprintf(res,sizeof res,"%s/resource",path);
        FILE *map=fopen(res,"r"); if(!map)continue;
        printf("SV PCI vendor=%04x device=%04x",vendor,device);
        uint64_t lengths[6]={0};
        for(int i=0;i<6;i++){
            unsigned long long a,b,flags;
            if(fscanf(map,"%llx %llx %llx",&a,&b,&flags)!=3)break;
            if(b>a && (flags&0x200)){lengths[i]=b-a+1;printf(" bar%d=%llu",i,b-a+1);}
        }
        puts(""); fclose(map);
        if(!verify){result=0;continue;}
        /* Only known video memory BARs before any graphics driver binds.
           Never touch MMIO control registers, firmware or a physical display device. */
        int bar=-1;
        if(vendor==0x1234 && device==0x1111)bar=0;
        if(vendor==0x15ad && device==0x0405)bar=1;
        if(vendor==0x80ee && device==0xbeef)bar=0;
        if(vendor==0x1b36 && device==0x0100)bar=lengths[4]?4:1;
        if(bar<0 || lengths[bar]<8*MIB || lengths[bar]>4096ULL*MIB)continue;
        snprintf(res,sizeof res,"%s/driver",path);
        if(access(res,F_OK)==0){puts("SV BAR skipped=bound");continue;}
        snprintf(res,sizeof res,"%s/resource%d_wc",path,bar);
        int fd=open(res,O_RDWR|O_SYNC);
        if(fd<0){
            snprintf(res,sizeof res,"%s/resource%d",path,bar);
            fd=open(res,O_RDWR|O_SYNC);
        }
        if(fd<0){perror("PCI resource");continue;}
        size_t bytes=lengths[bar];
        volatile uint32_t *p=mmap(NULL,bytes,PROT_READ|PROT_WRITE,MAP_SHARED,fd,0);
        if(p==MAP_FAILED){perror("video map");close(fd);continue;}
        /* For large apertures bound the resident working set. Touch both ends
           and independent pages throughout. The log keeps sparse/full distinct. */
        int full=(bytes<=512*MIB || params(0)==-1);
        size_t step=full?1:1024*16;
        double start=now();
        for(size_t k=0;k<bytes/4;k+=step)p[k]=pattern(k);
        p[bytes/4-1]=pattern(bytes/4-1);
        __sync_synchronize();
        size_t errors=0;
        for(size_t k=0;k<bytes/4;k+=step)if(p[k]!=pattern(k))errors++;
        if(p[bytes/4-1]!=pattern(bytes/4-1))errors++;
        double elapsed=now()-start;
        printf("SV BAR index=%d bytes=%zu covered=%zu stride_bytes=%zu errors=%zu elapsed_ms=%.2f last=%08x\n",
                bar,bytes,full?bytes:(bytes/4/step+1)*4,step*4,errors,elapsed*1000,p[bytes/4-1]);
        munmap((void*)p,bytes);close(fd);
        result=errors==0 && (int)(bytes/MIB)==params(1)?0:1;
        break;
    }
    closedir(dir);return result;
}
static int bench_disk(void){
    int fd=open(disk,O_RDWR|O_DIRECT|O_EXCL);
    if(fd<0){perror("open scratch");return 1;}
    /* Re-check marker through a separate aligned read on this exclusive fd. */
    const size_t chunk=MIB,count=64;
    uint32_t *p=aligned_alloc(4096,chunk);
    uint64_t size=0;
    if(!p || ioctl(fd,BLKGETSIZE64,&size) || size!=1024*MIB ||
       pread(fd,p,4096,64*MIB)!=4096 || memcmp(p,config,sizeof config) ||
       memcmp(p,marker,strlen(marker)) || memcmp((char*)p+strlen(marker),"bench ",6)){
        puts("SV STORAGE skipped=marker");close(fd);free(p);return 1;
    }
    for(size_t j=0;j<chunk/4;j++)p[j]=pattern(j);
    double t0=now();
    for(unsigned i=0;i<count;i++){
        p[0]=pattern(i);
        if(pwrite(fd,p,chunk,128*MIB+i*chunk)!=(ssize_t)chunk){perror("write scratch");goto fail;}
    }
    if(fdatasync(fd)){perror("sync scratch");goto fail;}
    double t1=now();
    unsigned errors=0;
    for(unsigned i=0;i<count;i++){
        if(pread(fd,p,chunk,128*MIB+i*chunk)!=(ssize_t)chunk){perror("read scratch");goto fail;}
        errors+=p[0]!=pattern(i);
        for(size_t j=1;j<chunk/4;j++)errors+=p[j]!=pattern(j);
    }
    double t2=now();
    printf("SV STORAGE mib=%zu write_mibs=%.2f read_verify_mibs=%.2f errors=%u\n",count,count/(t1-t0),count/(t2-t1),errors);
    close(fd);free(p);return errors!=0;
fail:
    close(fd);free(p);return 1;
}
static unsigned stress(int seconds){
    size_t n=16*MIB/4; uint32_t *a=malloc(4*n);
    if(!a)return 1;
    unsigned rounds=0,errors=0;
    double start=now(),next=start+5;
    do{
        for(size_t k=0;k<n;k++)a[k]=pattern(k+rounds);
        __asm__ volatile("":::"memory");
        for(size_t k=0;k<n;k++)errors+=a[k]!=pattern(k+rounds);
        rounds++;
        if(now()>=next){
            printf("SV TICK seconds=%.1f rounds=%u errors=%u available_kib=%ld\n",now()-start,rounds,errors,memory("MemAvailable:"));
            next+=5;
        }
    }while(now()-start<seconds);
    printf("SV STRESS seconds=%.3f rounds=%u errors=%u\n",now()-start,rounds,errors);
    free(a);return errors!=0;
}

static int qxl_surface(int fd){
    struct drm_qxl_alloc_surf s={.format=32,.width=1024,.height=1024,.stride=4096};
    if(ioctl(fd,DRM_IOCTL_QXL_ALLOC_SURF,&s)){perror("QXL allocation");return 1;}
    struct drm_qxl_map m={.handle=s.handle};
    if(ioctl(fd,DRM_IOCTL_QXL_MAP,&m)){perror("QXL mapping");return 1;}
    volatile uint32_t *a=mmap(NULL,4*MIB,PROT_READ|PROT_WRITE,MAP_SHARED,fd,m.offset);
    if(a==MAP_FAILED){perror("QXL mmap");return 1;}
    for(size_t i=0;i<MIB;i++)a[i]=pattern(i)^0x10101010;
    __sync_synchronize();
    unsigned errors=0;
    for(size_t i=0;i<MIB;i++)errors+=a[i]!=(pattern(i)^0x10101010);
    munmap((void*)a,4*MIB);
    printf("SV QXL surface_bytes=%lu errors=%u\n",4*MIB,errors);
    return errors!=0;
}
static int graphics(void){
    int fd=open("/dev/dri/card0",O_RDWR);
    if(fd<0){perror("DRM card");return 1;}
    char name[64]={0};
    struct drm_version ver={.name_len=63,.name=name};
    if(ioctl(fd,DRM_IOCTL_VERSION,&ver))return 1;
    printf("SV DRIVER name=%s\n",name);
    int err=0;
    if(!strcmp(name,"qxl"))err=qxl_surface(fd);
    uint32_t connectors[64],crtcs[64];
    struct drm_mode_card_res r={0};
    if(ioctl(fd,DRM_IOCTL_MODE_GETRESOURCES,&r) || !r.count_crtcs ||
        !r.count_connectors || r.count_connectors>64 || r.count_crtcs>64){
        perror("KMS resources");return 1;
    }
    r.connector_id_ptr=PTR(connectors);r.crtc_id_ptr=PTR(crtcs);
    r.count_encoders=0;r.count_fbs=0;
    if(ioctl(fd,DRM_IOCTL_MODE_GETRESOURCES,&r))return 1;
    struct drm_mode_modeinfo modes[256];
    struct drm_mode_get_connector co={0};
    int selected=-1;
    for(unsigned i=0;i<r.count_connectors && selected<0;i++){
        co=(struct drm_mode_get_connector){.connector_id=connectors[i]};
        if(ioctl(fd,DRM_IOCTL_MODE_GETCONNECTOR,&co) || co.connection!=1 || !co.count_modes || co.count_modes>256)continue;
        co.count_encoders=0;co.count_props=0;co.modes_ptr=PTR(modes);
        if(ioctl(fd,DRM_IOCTL_MODE_GETCONNECTOR,&co))continue;
        for(unsigned j=0;j<co.count_modes && j<256;j++){
            if(modes[j].hdisplay==800 && modes[j].vdisplay==600){selected=(int)j;break;}
        }
        if(selected==-1 && co.count_modes>0)selected=0;
    }
    if(selected<0){puts("SV display=no_modes");return 1;}
    unsigned w=modes[selected].hdisplay, h=modes[selected].vdisplay;
    struct drm_mode_create_dumb b={.width=w,.height=h,.bpp=32};
    if(ioctl(fd,DRM_IOCTL_MODE_CREATE_DUMB,&b)){perror("dumb buffer");return 1;}
    struct drm_mode_fb_cmd fb={.width=w,.height=h,.bpp=32,.depth=24,.pitch=b.pitch,.handle=b.handle};
    if(ioctl(fd,DRM_IOCTL_MODE_ADDFB,&fb)){perror("ADDFB");return 1;}
    struct drm_mode_map_dumb map={.handle=b.handle};
    if(ioctl(fd,DRM_IOCTL_MODE_MAP_DUMB,&map)){perror("MAP_DUMB");return 1;}
    unsigned char *data=mmap(0,b.size,PROT_READ|PROT_WRITE,MAP_SHARED,fd,map.offset);
    if(data==MAP_FAILED){perror("KMS mmap");return 1;}
    struct drm_mode_crtc crtc={.crtc_id=crtcs[0],.mode_valid=1,.mode=modes[selected],
        .fb_id=fb.fb_id,.count_connectors=1,.set_connectors_ptr=PTR(&co.connector_id)};
    if(ioctl(fd,DRM_IOCTL_MODE_SETCRTC,&crtc)){perror("SETCRTC");return 1;}
    int dirty=0;
    struct drm_mode_fb_dirty_cmd hint={.fb_id=fb.fb_id};
    double t=now();
    const unsigned n=160;
    for(unsigned f=0;f<n;f++){
        for(unsigned y=0;y<h;y++){
            uint32_t *line=(uint32_t*)(data+b.pitch*y);
            for(unsigned x=0;x<w;x++){
                unsigned v=((x+f*5)^y)&255;
                line[x]=(v<<16)|(((y+f)&255)<<8)|0xbc;
            }
        }
        __sync_synchronize();
        if(!ioctl(fd,DRM_IOCTL_MODE_DIRTYFB,&hint))dirty++;
    }
    double elapsed=now()-t;
    printf("SV DRAW width=%u height=%u frames=%u dirty_ok=%d elapsed_ms=%.3f mpix_s=%.3f\n",
           w,h,n,dirty,elapsed*1000,n*w*(double)h/(elapsed*1e6));
    usleep(1800000);
    munmap(data,b.size);close(fd);
    return err;
}

int main(int argc,char **argv){
    setvbuf(stdout,NULL,_IOLBF,0);
    if(argc!=2)return 2;
    if(!strcmp(argv[1],"power")){
        struct pollfd devices[32]; int count=0;
        for(int i=0;i<32;i++){
            char path[64],name[128]={0};
            snprintf(path,sizeof path,"/dev/input/event%d",i);
            int fd=open(path,O_RDONLY|O_NONBLOCK);
            if(fd<0)continue;
            if(ioctl(fd,EVIOCGNAME(sizeof(name)),name)<0 || !strstr(name,"Power Button")){
                close(fd);continue;
            }
            devices[count++]=(struct pollfd){.fd=fd,.events=POLLIN};
        }
        while(count && poll(devices,count,-1)>0)for(int i=0;i<count;i++){
            struct input_event ev;
            while(read(devices[i].fd,&ev,sizeof(ev))==sizeof(ev)){
                if(ev.type==EV_KEY && ev.code==KEY_POWER && ev.value==1){
                    kill(1,SIGUSR1);return 0;
                }
            }
        }
        return 0;
    }
    if(!strcmp(argv[1],"identify"))return pci(0);
    if(!strcmp(argv[1],"mode")){puts(mode(1));return 0;}
    if(!strcmp(argv[1],"ready")){
        struct utsname uts;uname(&uts);
        printf("SV READY uptime_ms=%.2f kernel=%s total_kib=%ld available_kib=%ld cpus=%ld\n",
             now()*1000,uts.release,memory("MemTotal:"),memory("MemAvailable:"),sysconf(_SC_NPROCESSORS_ONLN));
        return 0;
    }
    if(!strcmp(argv[1],"draw"))return graphics();
    const char *m=mode(0);
    if(strcmp(m,argv[1]) || !strcmp(m,"shell"))return 2;
    if(!strcmp(m,"probe"))return pci(1);
    int sec=params(0);
    if(sec<1 || sec>3600)return 2;
    int rc=graphics();
    if(!strcmp(m,"bench")){
        rc|=bench_disk();
        rc|=stress(sec);
    }
    return rc;
}
