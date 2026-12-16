cmake_minimum_required(VERSION 3.20)
project(CyberCenterVnc C)

include(FetchContent)
set(LIBVNCSERVER_ARCHIVE "" CACHE FILEPATH "Local LibVNCServer source archive")
if(NOT LIBVNCSERVER_ARCHIVE)
  set(LIBVNCSERVER_ARCHIVE "https://codeload.github.com/LibVNC/libvncserver/tar.gz/refs/tags/LibVNCServer-0.9.15")
endif()

set(BUILD_SHARED_LIBS OFF CACHE BOOL "" FORCE)
set(LIBVNCSERVER_INSTALL OFF CACHE BOOL "" FORCE)
foreach(feature ZLIB LZO JPEG PNG SDL GTK LIBSSHTUNNEL THREADS GNUTLS OPENSSL SYSTEMD
                GCRYPT FFMPEG TIGHTVNC_FILETRANSFER WEBSOCKETS SASL XCB EXAMPLES TESTS QT)
  set(WITH_${feature} OFF CACHE BOOL "" FORCE)
endforeach()
if(MINGW)
  add_compile_options(-ffunction-sections -fdata-sections)
endif()

FetchContent_Declare(libvncserver
  URL "${LIBVNCSERVER_ARCHIVE}"
  URL_HASH SHA256=62352c7795e231dfce044beb96156065a05a05c974e5de9e023d688d8ff675d7
  DOWNLOAD_EXTRACT_TIMESTAMP TRUE
  PATCH_COMMAND ${CMAKE_COMMAND} -P "${CMAKE_CURRENT_SOURCE_DIR}/ConfigureLibVncClient.cmake")
FetchContent_MakeAvailable(libvncserver)

add_executable(CyberCenterVnc viewer.c remote_input.c)
target_link_libraries(CyberCenterVnc PRIVATE vncclient)
if(MINGW)
  target_compile_options(CyberCenterVnc PRIVATE -Wall -Wextra -Werror)
  target_link_options(CyberCenterVnc PRIVATE -static -Wl,--gc-sections)
endif()
target_include_directories(CyberCenterVnc PRIVATE "${libvncserver_SOURCE_DIR}/include" "${libvncserver_BINARY_DIR}/include")
