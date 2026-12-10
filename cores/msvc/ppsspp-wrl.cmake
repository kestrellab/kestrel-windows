# Included by PPSSPP's top-level CMakeLists (CMAKE_PROJECT_INCLUDE). Once the top directory is configured, gives
# Common's draw_text_uwp.cpp the WRL header it uses without including it (only that file: windows.h's macros break
# glslang's grammar when included everywhere).
cmake_language(DEFER DIRECTORY "${CMAKE_SOURCE_DIR}" CALL
  set_source_files_properties "${CMAKE_SOURCE_DIR}/Common/Render/Text/draw_text_uwp.cpp" DIRECTORY "${CMAKE_SOURCE_DIR}/Common"
  PROPERTIES COMPILE_OPTIONS "/FIwrl/client.h;/DNOMINMAX")
