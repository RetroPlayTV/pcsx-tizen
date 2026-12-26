# CMake toolchain file for Samsung Tizen TV 6.5+ (32-bit armv7l, softfp ABI).
#
# Requires Tizen Studio with the TV extension (Samsung TV SDK) installed.
#   TIZEN_STUDIO   root of Tizen Studio (default: $HOME/tizen-studio)
#   TIZEN_ROOTSTRAP  optional explicit sysroot; otherwise searched under
#                    $TIZEN_STUDIO/platforms/tizen-<ver>/tv-samsung/rootstraps/
#   TIZEN_API      platform version to search for (default 6.5)
#   TIZEN_GCC      toolchain dir name (default arm-linux-gnueabi-gcc-9.2)
#
# Paths below follow Tizen Studio's documented layout but have NOT been
# verified on this box (no Tizen Studio installed here). Override as needed.
set(CMAKE_SYSTEM_NAME Linux)
set(CMAKE_SYSTEM_PROCESSOR armv7l)

if(NOT DEFINED TIZEN_STUDIO)
  if(DEFINED ENV{TIZEN_STUDIO})
    set(TIZEN_STUDIO "$ENV{TIZEN_STUDIO}")
  else()
    set(TIZEN_STUDIO "$ENV{HOME}/tizen-studio")
  endif()
endif()
if(NOT DEFINED TIZEN_API)
  set(TIZEN_API 6.5)
endif()
if(NOT DEFINED TIZEN_GCC)
  set(TIZEN_GCC arm-linux-gnueabi-gcc-9.2)
endif()
list(APPEND CMAKE_TRY_COMPILE_PLATFORM_VARIABLES TIZEN_STUDIO TIZEN_API TIZEN_GCC TIZEN_ROOTSTRAP)

set(_tc "${TIZEN_STUDIO}/tools/${TIZEN_GCC}/bin")
set(PCSX_CROSS_PREFIX "arm-linux-gnueabi-")
if(NOT EXISTS "${_tc}/${PCSX_CROSS_PREFIX}gcc")
  message(FATAL_ERROR "Tizen cross gcc not found at ${_tc}/${PCSX_CROSS_PREFIX}gcc. "
          "Install Tizen Studio + TV extension and set TIZEN_STUDIO.")
endif()
set(CMAKE_C_COMPILER   "${_tc}/${PCSX_CROSS_PREFIX}gcc")
set(CMAKE_CXX_COMPILER "${_tc}/${PCSX_CROSS_PREFIX}g++")
set(CMAKE_AR           "${_tc}/${PCSX_CROSS_PREFIX}ar" CACHE FILEPATH "")

if(NOT DEFINED TIZEN_ROOTSTRAP)
  file(GLOB _rs LIST_DIRECTORIES true
    "${TIZEN_STUDIO}/platforms/tizen-${TIZEN_API}/tv-samsung/rootstraps/*device*")
  if(NOT _rs)
    file(GLOB _rs LIST_DIRECTORIES true
      "${TIZEN_STUDIO}/platforms/tizen-*/tv-samsung/rootstraps/*device*")
  endif()
  # Public TV extension often ships web/tools only; native sysroot may live under mobile.
  if(NOT _rs)
    file(GLOB _rs LIST_DIRECTORIES true
      "${TIZEN_STUDIO}/platforms/tizen-${TIZEN_API}/mobile/rootstraps/*device*")
  endif()
  if(NOT _rs)
    file(GLOB _rs LIST_DIRECTORIES true
      "${TIZEN_STUDIO}/platforms/tizen-*/mobile/rootstraps/*device*")
  endif()
  list(LENGTH _rs _n)
  if(_n EQUAL 0)
    message(FATAL_ERROR "No tv-samsung device rootstrap under ${TIZEN_STUDIO}/platforms/; set TIZEN_ROOTSTRAP.")
  endif()
  list(SORT _rs)
  list(GET _rs -1 TIZEN_ROOTSTRAP)
endif()
set(CMAKE_SYSROOT "${TIZEN_ROOTSTRAP}")
# Tizen's gcc-9.2 embeds host-only include paths; pin all phases to the sysroot.
set(CMAKE_C_FLAGS_INIT "--sysroot=${CMAKE_SYSROOT}")
set(CMAKE_CXX_FLAGS_INIT "--sysroot=${CMAKE_SYSROOT}")
set(CMAKE_EXE_LINKER_FLAGS_INIT "--sysroot=${CMAKE_SYSROOT}")
set(CMAKE_SHARED_LINKER_FLAGS_INIT "--sysroot=${CMAKE_SYSROOT}")
set(CMAKE_TRY_COMPILE_TARGET_TYPE STATIC_LIBRARY)
set(CMAKE_FIND_ROOT_PATH "${TIZEN_ROOTSTRAP}")
set(CMAKE_FIND_ROOT_PATH_MODE_PROGRAM NEVER)
set(CMAKE_FIND_ROOT_PATH_MODE_LIBRARY ONLY)
set(CMAKE_FIND_ROOT_PATH_MODE_INCLUDE ONLY)
set(CMAKE_FIND_ROOT_PATH_MODE_PACKAGE ONLY)
set(ENV{PKG_CONFIG_SYSROOT_DIR} "${TIZEN_ROOTSTRAP}")
set(ENV{PKG_CONFIG_LIBDIR} "${TIZEN_ROOTSTRAP}/usr/lib/pkgconfig:${TIZEN_ROOTSTRAP}/usr/share/pkgconfig")

set(PCSX_TIZEN ON CACHE BOOL "" FORCE)
# Same ISA flags as upstream's armv7-neon-softfloat platform; -march pins v7-A.
# TV retail: dynarec init on dlopen has crashed the .NET host; smoke with interpreter.
set(PCSX_CORE_CFLAGS "-march=armv7-a -DDRC_DISABLE" CACHE STRING "")
set(PCSX_CORE_MAKE_ARGS "NDRC_THREAD=0" CACHE STRING "")
