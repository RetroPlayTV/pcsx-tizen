/*
 * Tizen TV capp smoke test (EFL template: win + conformant + content).
 * Core via dlopen after first idle. GPL-2.0-or-later.
 */
#include <app.h>
#include <app_common.h>
#include <dlog.h>
#include <dlfcn.h>
#include <Elementary.h>
#include <Ecore.h>
#include <libretro.h>
#include <limits.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <unistd.h>
#include "pcsxtizen.h"

#define LOGI(...) dlog_print(DLOG_INFO, PCSXTIZEN_LOG_TAG, __VA_ARGS__)
#define PCSX_APP_ID "org.luziberto.pcsxtizen"
#define CORE_SONAME "libpcsx_rearmed_libretro.so"
#define SMOKE_LOG_NAME "smoke_status.txt"
#define SMOKE_HEADLINE "=== PCSX SMOKE v4 (conformant) ==="

static Evas_Object *g_lbl;
static Evas_Object *g_win;
static FILE *g_smoke_fp;

static void write_smoke_file(const char *text)
{
	char *data_path;
	char path[PATH_MAX];

	if (!text)
		return;
	data_path = app_get_data_path();
	if (!data_path)
		return;
	if ((size_t)snprintf(path, sizeof path, "%s%s", data_path, SMOKE_LOG_NAME) >= sizeof path) {
		free(data_path);
		return;
	}
	free(data_path);

	if (g_smoke_fp) {
		fseek(g_smoke_fp, 0, SEEK_SET);
		ftruncate(fileno(g_smoke_fp), 0);
		fprintf(g_smoke_fp, "%s\n", text);
		fflush(g_smoke_fp);
		return;
	}
	g_smoke_fp = fopen(path, "w");
	if (!g_smoke_fp)
		return;
	fprintf(g_smoke_fp, "%s\n", text);
	fflush(g_smoke_fp);
}

static void set_status(const char *text)
{
	char full[768];

	snprintf(full, sizeof full, "%s\n\n%s", SMOKE_HEADLINE, text ? text : "");
	if (g_lbl)
		elm_object_text_set(g_lbl, full);
	LOGI("%s", text ? text : "");
	write_smoke_file(full);
}

static int exe_dir(char *buf, size_t len)
{
	char self[PATH_MAX];
	ssize_t n = readlink("/proc/self/exe", self, sizeof(self) - 1);
	char *slash;

	if (n <= 0)
		return -1;
	self[n] = '\0';
	slash = strrchr(self, '/');
	if (!slash)
		return -1;
	*slash = '\0';
	if ((size_t)snprintf(buf, len, "%s", self) >= len)
		return -1;
	return 0;
}

static void *open_core_library(char *err, size_t errlen)
{
	void *h;
	char dir[PATH_MAX];
	char path[PATH_MAX];

	h = dlopen(CORE_SONAME, RTLD_NOW | RTLD_LOCAL);
	if (h)
		return h;
	snprintf(err, errlen, "dlopen(%s): %s", CORE_SONAME, dlerror());
	if (exe_dir(dir, sizeof dir) != 0)
		return NULL;
	if ((size_t)snprintf(path, sizeof path, "%s/../lib/" CORE_SONAME, dir) >= sizeof path)
		return NULL;
	h = dlopen(path, RTLD_NOW | RTLD_LOCAL);
	if (!h)
		snprintf(err, errlen, "dlopen(%s): %s", path, dlerror());
	return h;
}

static Eina_Bool load_core_idle_cb(void *data)
{
	struct retro_system_info info = {0};
	char line[512];
	char err[384];
	void *h;
	unsigned (*api_ver)(void);
	void (*get_info)(struct retro_system_info *);

	(void)data;
	set_status("A carregar core…");

	h = open_core_library(err, sizeof err);
	if (!h) {
		snprintf(line, sizeof line, "CORE NAO CARREGOU\n\n%s", err);
		set_status(line);
		return ECORE_CALLBACK_CANCEL;
	}
	api_ver = (unsigned (*)(void))dlsym(h, "retro_api_version");
	get_info = (void (*)(struct retro_system_info *))dlsym(h, "retro_get_system_info");
	if (!api_ver || !get_info) {
		set_status("CORE NAO CARREGOU\n\nsimbolos libretro ausentes");
		dlclose(h);
		return ECORE_CALLBACK_CANCEL;
	}
	get_info(&info);
	snprintf(line, sizeof line, "CORE OK\n\n%s\n%s\nlibretro API %u",
		 info.library_name ? info.library_name : "?",
		 info.library_version ? info.library_version : "?",
		 api_ver());
	set_status(line);
	return ECORE_CALLBACK_CANCEL;
}

static bool app_create(void *data)
{
	Evas_Object *win;
	Evas_Object *conform;
	Evas_Object *bg;
	Evas_Object *lbl;

	(void)data;
	write_smoke_file("app_create: enter");

	win = elm_win_util_standard_add(PCSX_APP_ID, "PCSX SMOKE v4");
	g_win = win;
	elm_win_autodel_set(win, EINA_TRUE);
	elm_win_indicator_mode_set(win, ELM_WIN_INDICATOR_HIDE);

	conform = elm_conformant_add(win);
	evas_object_size_hint_weight_set(conform, EVAS_HINT_EXPAND, EVAS_HINT_EXPAND);
	elm_win_resize_object_add(win, conform);
	evas_object_show(conform);

	bg = elm_bg_add(win);
	elm_bg_color_set(bg, 200, 40, 40);
	evas_object_size_hint_weight_set(bg, EVAS_HINT_EXPAND, EVAS_HINT_EXPAND);
	elm_object_content_set(conform, bg);
	evas_object_show(bg);

	lbl = elm_label_add(win);
	g_lbl = lbl;
	elm_label_line_wrap_set(lbl, ELM_WRAP_WORD);
	elm_object_text_set(lbl, SMOKE_HEADLINE "\n\nSe vires ISTO, a UI passou.");
	elm_object_content_set(bg, lbl);
	evas_object_show(lbl);

	evas_object_show(win);

	set_status("app_create OK (template Tizen)\nFundo vermelho no conformant");
	ecore_idle_enterer_add(load_core_idle_cb, NULL);
	return true;
}

static void app_control(app_control_h ctl, void *data) { (void)ctl; (void)data; }
static void app_pause(void *data)     { (void)data; }
static void app_resume(void *data)    { (void)data; }
static void app_terminate(void *data)
{
	(void)data;
	if (g_smoke_fp) {
		fclose(g_smoke_fp);
		g_smoke_fp = NULL;
	}
	g_lbl = NULL;
	g_win = NULL;
}

int main(int argc, char *argv[])
{
	ui_app_lifecycle_callback_s cb = {
		.create = app_create,
		.app_control = app_control,
		.pause = app_pause,
		.resume = app_resume,
		.terminate = app_terminate,
	};
	return ui_app_main(argc, argv, &cb, NULL);
}