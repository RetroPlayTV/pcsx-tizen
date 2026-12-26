#!/bin/sh
# Verify a built core exports the libretro API and nothing unexpected.
set -eu
so=${1:?usage: $0 path/to/pcsx_rearmed_libretro.so}
NM=${NM:-nm}
file "$so"
n=$($NM -D --defined-only "$so" | awk '{print $3}' | grep -c '^retro_' || true)
echo "exported retro_* symbols: $n"
for s in retro_api_version retro_init retro_deinit retro_run retro_load_game \
         retro_set_environment retro_set_video_refresh retro_set_audio_sample_batch \
         retro_set_input_poll retro_set_input_state retro_set_controller_port_device retro_get_system_av_info; do
  $NM -D --defined-only "$so" | grep -qw "$s" || { echo "MISSING $s"; exit 1; }
done
other=$($NM -D --defined-only "$so" | awk '{print $3}' | grep -v '^retro_' | grep -v '^GLIBC\|^_' || true)
[ -z "$other" ] || { echo "unexpected exports:"; echo "$other"; }
echo "OK"
