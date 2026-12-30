/* Guest-side Vulkan queue submission. Only the VirtIO ICD is selected at boot. */
#define VK_NO_PROTOTYPES
#include <vulkan/vulkan.h>
#include <unistd.h>
#include <stdio.h>
#include <stdint.h>
#include <string.h>
#include <dlfcn.h>
#define FN(f) PFN_##f f=(PFN_##f)dlsym(lib,#f); if(!f){puts("SV VK missing " #f);return 2;}
#define CHECK(f) do{VkResult error=(f);if(error!=VK_SUCCESS){printf("SV VK failure=%d at %s\n",error,#f);return 1;}}while(0)
int main(void){
    setvbuf(stdout,NULL,_IOLBF,0);
    void *lib=dlopen("libvulkan.so.1",RTLD_NOW|RTLD_GLOBAL);
    if(!lib){puts(dlerror());return 2;}
    FN(vkCreateInstance)
    FN(vkEnumeratePhysicalDevices)
    FN(vkGetPhysicalDeviceProperties)
    FN(vkGetPhysicalDeviceMemoryProperties)
    FN(vkGetPhysicalDeviceQueueFamilyProperties)
    FN(vkCreateDevice)
    FN(vkGetDeviceQueue)
    FN(vkCreateBuffer)
    FN(vkGetBufferMemoryRequirements)
    FN(vkAllocateMemory)
    FN(vkBindBufferMemory)
    FN(vkMapMemory)
    FN(vkCreateCommandPool)
    FN(vkAllocateCommandBuffers)
    FN(vkBeginCommandBuffer)
    FN(vkCmdFillBuffer)
    FN(vkCmdPipelineBarrier)
    FN(vkEndCommandBuffer)
    FN(vkQueueSubmit)
    FN(vkQueueWaitIdle)
    FN(vkUnmapMemory)
    FN(vkDestroyBuffer)
    FN(vkDestroyCommandPool)
    FN(vkFreeMemory)
    FN(vkDestroyDevice)
    FN(vkDestroyInstance)
    VkApplicationInfo app={.sType=VK_STRUCTURE_TYPE_APPLICATION_INFO,.pApplicationName="SandVisor probe",.apiVersion=VK_API_VERSION_1_1};
    VkInstanceCreateInfo init={.sType=VK_STRUCTURE_TYPE_INSTANCE_CREATE_INFO,.pApplicationInfo=&app};
    VkInstance instance;
    CHECK(vkCreateInstance(&init,NULL,&instance));
    uint32_t count=1;
    VkPhysicalDevice gpu;
    CHECK(vkEnumeratePhysicalDevices(instance,&count,&gpu));
    if(count==0){puts("SV VK no_device");return 1;}
    VkPhysicalDeviceProperties p;
    vkGetPhysicalDeviceProperties(gpu,&p);
    printf("SV VK device=%s type=%d api=%d.%d.%d\n",p.deviceName,(int)p.deviceType,
        VK_API_VERSION_MAJOR(p.apiVersion),VK_API_VERSION_MINOR(p.apiVersion),VK_API_VERSION_PATCH(p.apiVersion));
    VkQueueFamilyProperties families[48];
    count=48;vkGetPhysicalDeviceQueueFamilyProperties(gpu,&count,families);
    uint32_t family=0;
    while(family<count && !(families[family].queueFlags&(VK_QUEUE_TRANSFER_BIT|VK_QUEUE_GRAPHICS_BIT|VK_QUEUE_COMPUTE_BIT)))family++;
    if(family==count)return 1;
    float priority=1;
    VkDeviceQueueCreateInfo qc={.sType=VK_STRUCTURE_TYPE_DEVICE_QUEUE_CREATE_INFO,
        .queueFamilyIndex=family,.queueCount=1,.pQueuePriorities=&priority};
    VkDeviceCreateInfo dc={.sType=VK_STRUCTURE_TYPE_DEVICE_CREATE_INFO,.queueCreateInfoCount=1,.pQueueCreateInfos=&qc};
    VkDevice dev;
    CHECK(vkCreateDevice(gpu,&dc,NULL,&dev));
    VkQueue q;vkGetDeviceQueue(dev,family,0,&q);
    const uint32_t size=65536;
    VkBufferCreateInfo bc={.sType=VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO,.size=size,.usage=VK_BUFFER_USAGE_TRANSFER_DST_BIT,
        .sharingMode=VK_SHARING_MODE_EXCLUSIVE};
    VkBuffer buffer;CHECK(vkCreateBuffer(dev,&bc,NULL,&buffer));
    VkMemoryRequirements req;vkGetBufferMemoryRequirements(dev,buffer,&req);
    VkPhysicalDeviceMemoryProperties mem;vkGetPhysicalDeviceMemoryProperties(gpu,&mem);
    uint32_t type=0,flags=VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT|VK_MEMORY_PROPERTY_HOST_COHERENT_BIT;
    while(type<mem.memoryTypeCount && (!(req.memoryTypeBits&(1u<<type))||(mem.memoryTypes[type].propertyFlags&flags)!=flags))type++;
    if(type>=mem.memoryTypeCount){puts("SV VK no_coherent_buffer");return 1;}
    VkMemoryAllocateInfo alloc={.sType=VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO,.allocationSize=req.size,.memoryTypeIndex=type};
    VkDeviceMemory memory;CHECK(vkAllocateMemory(dev,&alloc,NULL,&memory));
    CHECK(vkBindBufferMemory(dev,buffer,memory,0));
    void *mapped;
    CHECK(vkMapMemory(dev,memory,0,size,0,&mapped));
    memset(mapped,0,size);
    VkCommandPoolCreateInfo poolinfo={.sType=VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO,.queueFamilyIndex=family};
    VkCommandPool pool;CHECK(vkCreateCommandPool(dev,&poolinfo,NULL,&pool));
    VkCommandBufferAllocateInfo ai={.sType=VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO,
        .commandPool=pool,.level=VK_COMMAND_BUFFER_LEVEL_PRIMARY,.commandBufferCount=1};
    VkCommandBuffer cmd;CHECK(vkAllocateCommandBuffers(dev,&ai,&cmd));
    VkCommandBufferBeginInfo begin={.sType=VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO,.flags=VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT};
    CHECK(vkBeginCommandBuffer(cmd,&begin));
    vkCmdFillBuffer(cmd,buffer,0,size,0x1250cafeu);
    VkMemoryBarrier barrier={.sType=VK_STRUCTURE_TYPE_MEMORY_BARRIER,.srcAccessMask=VK_ACCESS_TRANSFER_WRITE_BIT,.dstAccessMask=VK_ACCESS_HOST_READ_BIT};
    vkCmdPipelineBarrier(cmd,VK_PIPELINE_STAGE_TRANSFER_BIT,VK_PIPELINE_STAGE_HOST_BIT,0,1,&barrier,0,NULL,0,NULL);
    CHECK(vkEndCommandBuffer(cmd));
    VkSubmitInfo submit={.sType=VK_STRUCTURE_TYPE_SUBMIT_INFO,.commandBufferCount=1,.pCommandBuffers=&cmd};
    CHECK(vkQueueSubmit(q,1,&submit,VK_NULL_HANDLE));CHECK(vkQueueWaitIdle(q));
    uint32_t errors=0;
    for(uint32_t i=0;i<size/4;i++)errors+=((uint32_t*)mapped)[i]!=0x1250cafeu;
    printf("SV VK fill_bytes=%u errors=%u\n",size,errors);
    vkUnmapMemory(dev,memory);
    vkDestroyBuffer(dev,buffer,NULL);
    vkFreeMemory(dev,memory,NULL);
    vkDestroyCommandPool(dev,pool,NULL);
    vkDestroyDevice(dev,NULL);
    vkDestroyInstance(instance,NULL);
    return errors!=0;
}
