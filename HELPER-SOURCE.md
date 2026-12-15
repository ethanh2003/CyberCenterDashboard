# CyberCenterVnc helper source

The separate CyberCenterVnc executable links LibVNCClient 0.9.15 under GPL-2.0-or-later. This folder contains the corresponding source and build settings. LibVNCClient copyright notices are in the upstream source archive. The helper changes are in the Native directory.

Build using CMake and an x64 MinGW-w64 toolchain. Run these commands from this folder with the compiler and mingw32-make on PATH.

```powershell
$archive = Join-Path (Get-Location) 'libvncserver-0.9.15.tar.gz'
cmake -S Native -B build -G 'MinGW Makefiles' -DCMAKE_BUILD_TYPE=Release "-DLIBVNCSERVER_ARCHIVE=$archive"
cmake --build build --target CyberCenterVnc --parallel 4
```
