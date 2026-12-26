# PROXY ONLY: Debian's arm-linux-gnueabi (softfp-compatible) cross gcc.
# Used on this box to prove the ARMv7/NEON cross path of the CMake wrapper
# compiles without Tizen Studio. The output links against Debian glibc
# (needs GLIBC_2.38) and will NOT load on a Tizen TV. Use
# tizen-tv-armv7l.cmake for real device builds.
set(CMAKE_SYSTEM_NAME Linux)
set(CMAKE_SYSTEM_PROCESSOR armv7l)
set(PCSX_CROSS_PREFIX "arm-linux-gnueabi-")
set(CMAKE_C_COMPILER /usr/bin/arm-linux-gnueabi-gcc)
set(CMAKE_AR /usr/bin/arm-linux-gnueabi-ar CACHE FILEPATH "")
set(PCSX_CORE_CFLAGS "-march=armv7-a" CACHE STRING "")
set(PCSX_CORE_PLATFORM "armv7-neon-softfloat" CACHE STRING "")
