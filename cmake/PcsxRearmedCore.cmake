# pcsx_rearmed_add_core(TARGET <name> SOURCE <dir> PLATFORM <p> [EXTRA "<k=v ...>"])
#
# Builds upstream's libretro core with upstream's Makefile.libretro.
# The upstream tree is mirrored (rsync, .git excluded) into the build dir first,
# because Makefile.libretro writes objects next to sources; this keeps
# vendor/pcsx_rearmed byte-for-byte clean.
#
# Output is renamed via upstream's own TARGET= variable to
# libpcsx_rearmed_libretro.so (upstream default: pcsx_rearmed_libretro.so).
#
# Toolchain is taken from CMAKE_C_COMPILER / CMAKE_AR / CMAKE_SYSROOT, so the
# same function serves the host build and the Tizen cross build.
#
# NOTE: CFLAGS/LDFLAGS are passed through the *environment*. Passing CFLAGS=
# on the make command line would override upstream's `CFLAGS +=` lines and
# break the build (config.h not found).
find_program(MAKE_EXECUTABLE NAMES gmake make REQUIRED)
find_program(RSYNC_EXECUTABLE rsync REQUIRED)
include(ProcessorCount)
ProcessorCount(_pcsx_jobs)
if(_pcsx_jobs EQUAL 0)
  set(_pcsx_jobs 1)
endif()

function(pcsx_rearmed_add_core)
  cmake_parse_arguments(A "" "TARGET;SOURCE;PLATFORM;EXTRA" "" ${ARGN})
  set(work "${CMAKE_BINARY_DIR}/core-src")
  set(soname "libpcsx_rearmed_libretro.so")
  set(sofile "${work}/${soname}")

  set(env_cflags "${PCSX_CORE_CFLAGS}")
  # Upstream emits no SONAME; give it one so the app's DT_NEEDED is portable.
  set(env_ldflags "${PCSX_CORE_LDFLAGS} -Wl,-soname,${soname}")
  if(CMAKE_SYSROOT)
    string(APPEND env_cflags " --sysroot=${CMAKE_SYSROOT}")
    string(APPEND env_ldflags " --sysroot=${CMAKE_SYSROOT}")
  endif()

  get_filename_component(_ccdir "${CMAKE_C_COMPILER}" DIRECTORY)
  set(tool_args CC=${CMAKE_C_COMPILER} AR=${CMAKE_AR})
  if(CMAKE_CROSSCOMPILING AND PCSX_CROSS_PREFIX)
    list(APPEND tool_args
      CXX=${_ccdir}/${PCSX_CROSS_PREFIX}g++
      AS=${_ccdir}/${PCSX_CROSS_PREFIX}as
      LD=${_ccdir}/${PCSX_CROSS_PREFIX}ld)
  endif()
  # The mirror has no .git, so hand upstream the version string it would
  # otherwise compute with `git rev-parse` (Makefile.libretro GIT_VERSION).
  execute_process(COMMAND git -C "${A_SOURCE}" rev-parse --short HEAD
    OUTPUT_VARIABLE _rev OUTPUT_STRIP_TRAILING_WHITESPACE ERROR_QUIET)
  if(_rev)
    list(APPEND tool_args "GIT_VERSION=\" ${_rev}\"")
  endif()
  separate_arguments(extra UNIX_COMMAND "${A_EXTRA}")

  add_custom_command(
    OUTPUT "${sofile}"
    COMMAND "${RSYNC_EXECUTABLE}" -a --exclude=.git "${A_SOURCE}/" "${work}/"
    COMMAND "${CMAKE_COMMAND}" -E env
            "CFLAGS=${env_cflags}" "LDFLAGS=${env_ldflags}"
            "${MAKE_EXECUTABLE}" -C "${work}" -f Makefile.libretro
            -j${_pcsx_jobs} platform=${A_PLATFORM} TARGET=${soname} ${tool_args} ${extra}
    COMMENT "Building PCSX ReARMed libretro core (platform=${A_PLATFORM})"
    VERBATIM USES_TERMINAL)
  add_custom_target(${A_TARGET}_build ALL DEPENDS "${sofile}")

  add_library(${A_TARGET} SHARED IMPORTED GLOBAL)
  set_target_properties(${A_TARGET} PROPERTIES
    IMPORTED_LOCATION "${sofile}"
    IMPORTED_SONAME "${soname}")
  add_dependencies(${A_TARGET} ${A_TARGET}_build)
endfunction()
