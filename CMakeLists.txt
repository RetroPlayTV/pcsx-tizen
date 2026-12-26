# pcsx-rearmed-tizen: build wrapper + Tizen TV app skeleton around upstream
# libretro/pcsx_rearmed (vendored unmodified in vendor/pcsx_rearmed).
#
# The emulator core is built with upstream's own Makefile.libretro. CMake only
# mirrors the pristine source into the build tree, invokes make with the right
# toolchain/platform variables, and exposes the resulting .so as an imported
# target. No emulator source is rewritten or compiled by CMake directly.
cmake_minimum_required(VERSION 3.16)
project(pcsx_rearmed_tizen C)

option(PCSX_TIZEN "Target Samsung Tizen TV (needs Tizen Studio toolchain file)" OFF)
option(PCSX_BUILD_APP "Build the Tizen native app (capp) executable" ${PCSX_TIZEN})
option(PCSX_BUILD_SMOKE "Build the host-only core smoke test" ON)

set(PCSX_CORE_SRC "${CMAKE_CURRENT_SOURCE_DIR}/vendor/pcsx_rearmed" CACHE PATH
    "Path to the pristine upstream libretro/pcsx_rearmed checkout")

include(cmake/PcsxRearmedCore.cmake)

if(PCSX_TIZEN)
  set(CMAKE_SKIP_INSTALL_RPATH FALSE)
  set(CMAKE_INSTALL_RPATH_USE_LINK_PATH FALSE)
  set(CMAKE_BUILD_WITH_INSTALL_RPATH TRUE)
  # Upstream platform for 32-bit ARMv7 + NEON, softfp ABI (Tizen TV armv7l).
  set(_default_platform "armv7-neon-softfloat")
else()
  set(_default_platform "unix")
endif()
set(PCSX_CORE_PLATFORM "${_default_platform}" CACHE STRING
    "platform= value passed to upstream Makefile.libretro")
set(PCSX_CORE_MAKE_ARGS "" CACHE STRING
    "Extra upstream make variables, e.g. 'NDRC_THREAD=0 USE_ASYNC_GPU=0'")

pcsx_rearmed_add_core(
  TARGET   pcsx_rearmed_core
  SOURCE   "${PCSX_CORE_SRC}"
  PLATFORM "${PCSX_CORE_PLATFORM}"
  EXTRA    "${PCSX_CORE_MAKE_ARGS}")

enable_testing()

if(PCSX_BUILD_SMOKE AND NOT CMAKE_CROSSCOMPILING)
  # Loads the core with dlopen and drives retro_set_environment/retro_init/
  # retro_deinit with no BIOS and no game. Proves the .so is loadable.
  add_executable(core_smoke tools/core_smoke.c)
  target_include_directories(core_smoke PRIVATE
    "${PCSX_CORE_SRC}/deps/libretro-common/include")
  target_link_libraries(core_smoke PRIVATE ${CMAKE_DL_LIBS})
  add_dependencies(core_smoke pcsx_rearmed_core)
  if(CMAKE_SYSTEM_NAME STREQUAL "Linux")
    add_executable(controller_smoke tools/controller_smoke.c)
    target_include_directories(controller_smoke PRIVATE "${PCSX_CORE_SRC}/deps/libretro-common/include")
    target_link_libraries(controller_smoke PRIVATE ${CMAKE_DL_LIBS})
    add_dependencies(controller_smoke pcsx_rearmed_core)
    add_test(NAME controller_smoke
      COMMAND controller_smoke "$<TARGET_PROPERTY:pcsx_rearmed_core,IMPORTED_LOCATION>")
    set_tests_properties(controller_smoke PROPERTIES TIMEOUT 15)
  endif()
  add_test(NAME core_symbols
    COMMAND "${CMAKE_CURRENT_SOURCE_DIR}/scripts/check-core-symbols.sh"
            "$<TARGET_PROPERTY:pcsx_rearmed_core,IMPORTED_LOCATION>")
  add_test(NAME core_smoke
    COMMAND core_smoke "$<TARGET_PROPERTY:pcsx_rearmed_core,IMPORTED_LOCATION>")
endif()

if(PCSX_BUILD_APP)
  find_package(PkgConfig REQUIRED)
  # Tizen native app framework + logging. EFL/audio/input modules get added
  # when the porting gaps (docs/PORTING_GAPS.md) are implemented.
  pkg_check_modules(TIZEN_APP REQUIRED IMPORTED_TARGET
    capi-appfw-application dlog)
  add_executable(pcsxtizen tizen/src/main.c)
  target_include_directories(pcsxtizen PRIVATE tizen/inc
    "${PCSX_CORE_SRC}/deps/libretro-common/include")
  if(PCSX_TIZEN)
    # Public mobile rootstrap has elementary.so but broken .pc (missing ector.pc).
    file(GLOB _efl_top "${CMAKE_SYSROOT}/usr/include/*-1")
    set(_efl_inc ${_efl_top})
    foreach(_top ${_efl_top})
      file(GLOB _children "${_top}/*")
      foreach(_child ${_children})
        if(IS_DIRECTORY "${_child}")
          list(APPEND _efl_inc "${_child}")
        endif()
      endforeach()
    endforeach()
    target_include_directories(pcsxtizen PRIVATE ${_efl_inc})
  endif()
  target_compile_options(pcsxtizen PRIVATE -fPIE)
  target_link_options(pcsxtizen PRIVATE -pie -Wl,--export-dynamic)
  if(PCSX_TIZEN)
    # Core is dlopen'd from lib/ at runtime (avoids loading ~2MB .so before UI).
    target_link_libraries(pcsxtizen PRIVATE
      PkgConfig::TIZEN_APP ${CMAKE_DL_LIBS}
      elementary evas ecore eina)
    add_dependencies(pcsxtizen pcsx_rearmed_core)
    set_target_properties(pcsxtizen PROPERTIES
      BUILD_RPATH "\$ORIGIN/../lib"
      INSTALL_RPATH "\$ORIGIN/../lib"
      BUILD_WITH_INSTALL_RPATH TRUE
      SKIP_BUILD_RPATH FALSE)
  else()
    pkg_check_modules(EFL REQUIRED IMPORTED_TARGET elementary)
    target_link_libraries(pcsxtizen PRIVATE
      PkgConfig::TIZEN_APP PkgConfig::EFL pcsx_rearmed_core ${CMAKE_DL_LIBS})
  endif()
  # Staging layout consumed by `tizen package -t tpk` (scripts/package-tpk.sh).
  install(FILES tizen/tizen-manifest.xml DESTINATION .)
  install(TARGETS pcsxtizen RUNTIME DESTINATION bin)
  install(FILES "$<TARGET_PROPERTY:pcsx_rearmed_core,IMPORTED_LOCATION>"
          DESTINATION lib)
  install(DIRECTORY tizen/shared/ DESTINATION shared)
endif()
