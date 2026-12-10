# Included by PPSSPP's top-level CMakeLists (CMAKE_PROJECT_INCLUDE). draw_text_uwp.cpp is guarded by _WIN32 alone while
# its header is also guarded by !__LIBRETRO__, so in a libretro build it compiles against an empty header. The libretro
# core doesn't use it (it draws no UI text): once the directory is configured, it is left out of the build.
cmake_language(DEFER DIRECTORY "${CMAKE_SOURCE_DIR}" CALL
  set_source_files_properties "${CMAKE_SOURCE_DIR}/Common/Render/Text/draw_text_uwp.cpp" DIRECTORY "${CMAKE_SOURCE_DIR}/Common"
  PROPERTIES HEADER_FILE_ONLY TRUE)
