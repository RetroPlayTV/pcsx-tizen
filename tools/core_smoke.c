/*
 * Host smoke test: dlopen the built core, check exported libretro API,
 * then retro_set_environment / retro_init / retro_deinit with NO BIOS and
 * NO game. Exits 0 on success.
 */
#include <dlfcn.h>
#include <stdarg.h>
#include <stdio.h>
#include <string.h>
#include <libretro.h>

static void RETRO_CALLCONV logcb(enum retro_log_level l, const char *fmt, ...)
{
	va_list ap; (void)l;
	va_start(ap, fmt); vfprintf(stderr, fmt, ap); va_end(ap);
}

static bool RETRO_CALLCONV envcb(unsigned cmd, void *data)
{
	switch (cmd) {
	case RETRO_ENVIRONMENT_GET_LOG_INTERFACE:
		((struct retro_log_callback *)data)->log = logcb;
		return true;
	default:
		return false; /* no system/save dir, no VFS: core must cope */
	}
}

typedef unsigned (*fn_u_v)(void);
typedef void (*fn_v_v)(void);
typedef void (*fn_info)(struct retro_system_info *);
typedef void (*fn_env)(retro_environment_t);

#define SYM(T, n) T n = (T)dlsym(h, #n); if (!n) { fprintf(stderr, "missing %s\n", #n); return 1; }

int main(int argc, char **argv)
{
	if (argc < 2) { fprintf(stderr, "usage: %s core.so\n", argv[0]); return 2; }
	void *h = dlopen(argv[1], RTLD_NOW | RTLD_LOCAL);
	if (!h) { fprintf(stderr, "dlopen: %s\n", dlerror()); return 1; }
	SYM(fn_u_v, retro_api_version);
	SYM(fn_info, retro_get_system_info);
	SYM(fn_env, retro_set_environment);
	SYM(fn_v_v, retro_init);
	SYM(fn_v_v, retro_deinit);

	struct retro_system_info si; memset(&si, 0, sizeof si);
	retro_get_system_info(&si);
	printf("api=%u name=%s version=%s ext=%s need_fullpath=%d\n",
	       retro_api_version(), si.library_name, si.library_version,
	       si.valid_extensions, si.need_fullpath);
	if (retro_api_version() != RETRO_API_VERSION) return 1;
	retro_set_environment(envcb);
	retro_init();
	retro_deinit();
	puts("init/deinit OK");
	dlclose(h);
	return 0;
}
