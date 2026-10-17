# Native Windows toolchain for the pinned WinLibs GCC (posix, UCRT, x86-64).
# The upstream preset points CMAKE_FIND_ROOT_PATH at a Linux cross sysroot.
# That directory does not exist on a Windows host, so this file does not set it.
# Compilers come from the environment, set by Build-MeleeCore.ps1 to the
# gcc/g++/windres inside the extracted toolchain.
# CMake pastes these into CMakeCCompiler.cmake, CMakeCXXCompiler.cmake and
# CMakeRCCompiler.cmake. A backslash in that generated file is an escape
# (\w in windres.exe). C and CXX are converted later by CMake; RC is not.

set(CMAKE_SYSTEM_NAME Windows)
set(CMAKE_SYSTEM_PROCESSOR AMD64)

if(NOT DEFINED ENV{TERRASMASH_CC} OR NOT DEFINED ENV{TERRASMASH_CXX})
    message(FATAL_ERROR "TERRASMASH_CC and TERRASMASH_CXX must name the toolchain gcc and g++.")
endif()

# Same conversion CMake applies to C/CXX in CMakeDetermineCompiler.cmake.
cmake_path(CONVERT "$ENV{TERRASMASH_CC}" TO_CMAKE_PATH_LIST CMAKE_C_COMPILER NORMALIZE)
cmake_path(CONVERT "$ENV{TERRASMASH_CXX}" TO_CMAKE_PATH_LIST CMAKE_CXX_COMPILER NORMALIZE)
if(DEFINED ENV{TERRASMASH_WINDRES} AND NOT "$ENV{TERRASMASH_WINDRES}" STREQUAL "")
    cmake_path(CONVERT "$ENV{TERRASMASH_WINDRES}" TO_CMAKE_PATH_LIST CMAKE_RC_COMPILER NORMALIZE)
endif()

# Same Windows 10 macros as the upstream mingw toolchain file at the pinned commit.
add_compile_definitions(NTDDI_VERSION=0x0A000000 _WIN32_WINNT=0x0A00 WINVER=0x0A00)

set(CMAKE_DISABLE_FIND_PACKAGE_PkgConfig TRUE)
