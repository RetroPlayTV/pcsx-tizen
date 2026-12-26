/* Run a private, synthetic PS-X EXE containing only a branch and a NOP.
 * Confirm both libretro ports query all four axes after device changes. */
#include <libretro.h>
#include <dlfcn.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <unistd.h>

static unsigned axes[2], digital, polls;
static bool env(unsigned cmd, void *p) {
    return cmd == RETRO_ENVIRONMENT_GET_INPUT_BITMASKS || cmd == RETRO_ENVIRONMENT_SET_PIXEL_FORMAT;
}
static void poll(void) { polls++; }
static int16_t read_state(unsigned port,unsigned device,unsigned index,unsigned id) {
    if(port>1) return 0;
    if(device==RETRO_DEVICE_JOYPAD) digital |= 1u<<port;
    if(device==RETRO_DEVICE_ANALOG && index<2 && id<2) {
        axes[port] |= 1u<<(index*2+id);
        return port==0 ? 12000 : -12000;
    }
    return 0;
}
static void video(const void *data,unsigned w,unsigned h,size_t stride) {}
static size_t audio(const int16_t *data,size_t n) { return n; }
#define BIND(name) __typeof__(&name) name = dlsym(handle,#name); if(!name) return 2
int main(int argc,char **argv) {
    if(argc!=2) return 2;
    void *handle=dlopen(argv[1],RTLD_NOW|RTLD_LOCAL);
    if(!handle) return 2;
    BIND(retro_init); BIND(retro_deinit); BIND(retro_set_environment);
    BIND(retro_set_input_poll); BIND(retro_set_input_state); BIND(retro_set_video_refresh);
    BIND(retro_set_audio_sample_batch); BIND(retro_load_game); BIND(retro_unload_game);
    BIND(retro_set_controller_port_device); BIND(retro_run);
    char path[]="/tmp/pcsx-tv-XXXXXX.exe";
    int fd=mkstemps(path,4);
    if(fd<0) return 2;
    uint8_t image[4096]="PS-X EXE";
    image[0x12]=image[0x1a]=1;
    image[0x13]=image[0x1b]=0x80;
    image[0x1d]=8;
    image[0x800]=image[0x801]=0xff;
    image[0x803]=0x10;
    if(write(fd,image,sizeof image)!=sizeof image) {close(fd);unlink(path);return 2;}
    close(fd);
    retro_set_environment(env);
    retro_set_input_poll(poll); retro_set_input_state(read_state);
    retro_set_video_refresh(video); retro_set_audio_sample_batch(audio);
    retro_init();
    struct retro_game_info info={.path=path};
    bool loaded=retro_load_game(&info);
    unlink(path);
    if(!loaded) return 3;
    unsigned devices[]={1,517,261,1};
    for(unsigned step=0;step<4;step++) {
        unsigned p1=devices[step],p2=devices[3-step];
        retro_set_controller_port_device(0,p1);
        retro_set_controller_port_device(1,p2);
        axes[0]=axes[1]=digital=polls=0;
        retro_run();
        printf("devices %u/%u poll %u digital %u axes %x/%x\n",p1,p2,polls,digital,axes[0],axes[1]);
        if(!polls || digital!=3 || axes[0]!=(p1==1?0:15) || axes[1]!=(p2==1?0:15)) return 4;
    }
    retro_unload_game();retro_deinit();dlclose(handle);
    return 0;
}
