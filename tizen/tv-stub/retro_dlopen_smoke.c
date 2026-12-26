/* Minimal libretro exports — TV dlopen/UEP smoke only (no PCSX code). GPL-2.0-or-later. */
#include <stddef.h>

#define RETRO_EXPORT __attribute__((visibility("default")))

struct retro_system_info
{
	const char *library_name;
	const char *library_version;
	const char *valid_extensions;
	int need_fullpath;
	int block_extract;
};

RETRO_EXPORT unsigned retro_api_version(void)
{
	return 1;
}

RETRO_EXPORT void retro_get_system_info(struct retro_system_info *info)
{
	if (!info)
		return;
	info->library_name = "pcsx_tv_dlopen_stub";
	info->library_version = "0.0.1";
	info->valid_extensions = "bin";
	info->need_fullpath = 0;
	info->block_extract = 0;
}