import os, subprocess, zipfile, io, tarfile, shutil
from pathlib import Path
w=Path(os.environ["DNO_OCR_WORK"])
archive=Path(os.environ["DNO_OCR_SOURCE"])
tool=Path(os.environ["DNO_OCR_TOOLCHAIN"])
w.mkdir(parents=True,exist_ok=True)
prefix=w/"prefix"
prefix.mkdir(exist_ok=True)
env=os.environ.copy()
env["PATH"]=str(tool)+os.pathsep+env["PATH"]
env["PKG_CONFIG_PATH"]=str(prefix/"lib/pkgconfig")
env["PKG_CONFIG_LIBDIR"]=str(prefix/"lib/pkgconfig")
log=w/"build.log"
sources=[("zlib","zlib-1.4-source.zip"),("jpeg","libjpeg-turbo-3.2.1-source.zip"),("png","libpng-1.6.59-source.zip"),("webp","libwebp-1.6.0-source.zip"),("openjpeg","OpenJPEG-2.5.4-source.zip"),("tiff","libtiff-4.7.2-source.zip"),("leptonica","Leptonica-1.87.0-source.zip"),("tesseract","Tesseract-5.5.4-source.zip")]
src={}
with zipfile.ZipFile(archive) as outer:
 for key,file in sources:
  with zipfile.ZipFile(io.BytesIO(outer.read(file))) as z:
   root=z.namelist()[0].split("/")[0]
   dst=w/"sources"
   if not (dst/root).exists(): z.extractall(dst)
   src[key]=dst/root

 with tarfile.open(fileobj=io.BytesIO(outer.read("GIFLIB-6.1.3.tar.gz"))) as gz:
  gd=w/"sources/giflib-6.1.3"
  if not gd.exists(): gz.extractall(w/"sources")
def run(args):
 print("RUN",args[0],args[1:4],flush=True)
 with open(log,"a",encoding="utf-8") as f:
  f.write("\n"+" ".join(map(str,args))+"\n");f.flush()
  res=subprocess.run([str(x) for x in args],env=env,stdout=f,stderr=subprocess.STDOUT)
 if res.returncode:
  print(log.read_text(encoding="utf-8",errors="replace")[-5000:])
  raise SystemExit(res.returncode)
def configure(key,*opts):
 b=w/"build2"/key
 cmd=[tool/"cmake.exe","-S",src[key],"-B",b,"-G","Ninja",f"-DCMAKE_MAKE_PROGRAM={(tool/'ninja.exe').as_posix()}",f"-DCMAKE_C_COMPILER={(tool/'gcc.exe').as_posix()}",f"-DCMAKE_CXX_COMPILER={(tool/'g++.exe').as_posix()}",f"-DCMAKE_RC_COMPILER={(tool/'windres.exe').as_posix()}",f"-DCMAKE_ASM_NASM_COMPILER={(tool/'nasm.exe').as_posix()}","-DCMAKE_BUILD_TYPE=Release",f"-DCMAKE_INSTALL_PREFIX={prefix.as_posix()}",f"-DCMAKE_PREFIX_PATH={prefix.as_posix()}","-DBUILD_SHARED_LIBS=OFF","-DCMAKE_EXE_LINKER_FLAGS=-static -static-libgcc -static-libstdc++",*opts]
 run(cmd)
 run([tool/"cmake.exe","--build",b,"--parallel","4"])
 run([tool/"cmake.exe","--install",b])
 print("COMPLETE",key,flush=True)
configure("zlib","-DZLIB_BUILD_SHARED=OFF","-DZLIB_BUILD_STATIC=ON","-DZLIB_BUILD_TESTING=OFF")
configure("jpeg","-DENABLE_SHARED=OFF","-DENABLE_STATIC=ON","-DWITH_TOOLS=OFF","-DWITH_TESTS=OFF","-DWITH_TURBOJPEG=OFF")
ls=prefix/"lib"; inc=prefix/"include"
zlib=next(ls.glob("libz*.a"))
configure("png","-DPNG_SHARED=OFF","-DPNG_STATIC=ON","-DPNG_TESTS=OFF","-DPNG_TOOLS=OFF",f"-DZLIB_LIBRARY={zlib.as_posix()}",f"-DZLIB_INCLUDE_DIR={inc.as_posix()}")
print("libs",[x.name for x in ls.iterdir()],flush=True)
png=next(ls.glob("libpng16*.a"))
jpeg=next(ls.glob("libjpeg*.a"))

# GIFLIB archive's eight source files are exactly its upstream Makefile static library recipe.
gb=w/"build2"/"gif"
gb.mkdir(parents=True,exist_ok=True)
objects=[]
for f in ("dgif_lib","egif_lib","gifalloc","gif_err","gif_font","gif_hash","openbsd-reallocarray","quantize"):
 o=gb/(f+".o")
 run([tool/"gcc.exe","-O2","-std=gnu99","-c",gd/(f+".c"),"-o",o])
 objects.append(o)
run([tool/"ar.exe","rcs",ls/"libgif.a",*objects])
for f in ("gif_lib.h","gif_hash.h","gif_lib_private.h"): shutil.copy2(gd/f, inc/f)
configure("webp","-DWEBP_BUILD_ANIM_UTILS=OFF","-DWEBP_BUILD_CWEBP=OFF","-DWEBP_BUILD_DWEBP=OFF","-DWEBP_BUILD_GIF2WEBP=OFF","-DWEBP_BUILD_IMG2WEBP=OFF","-DWEBP_BUILD_VWEBP=OFF","-DWEBP_BUILD_WEBPINFO=OFF","-DWEBP_BUILD_WEBPMUX=OFF","-DWEBP_BUILD_EXTRAS=OFF","-DWEBP_BUILD_LIBWEBPMUX=ON")
configure("openjpeg","-DBUILD_CODEC=OFF","-DBUILD_TESTING=OFF","-DBUILD_STATIC_LIBS=ON","-DBUILD_THIRDPARTY=OFF")
configure("tiff","-Dtiff-tools=OFF","-Dtiff-tests=OFF","-Dtiff-contrib=OFF","-Dtiff-docs=OFF","-Dtiff-cxx=OFF","-Dtiff-opengl=OFF","-Dlibdeflate=OFF","-Djbig=OFF","-Dlerc=OFF","-Dlzma=OFF","-Dzstd=OFF","-Dwebp=OFF","-Djpeg=ON","-Dzlib=ON",f"-DJPEG_LIBRARY={jpeg.as_posix()}",f"-DJPEG_INCLUDE_DIR={inc.as_posix()}",f"-DZLIB_LIBRARY={zlib.as_posix()}",f"-DZLIB_INCLUDE_DIR={inc.as_posix()}")
tiff=next(ls.glob("libtiff.a"))
configure("leptonica","-DENABLE_GIF=ON","-DENABLE_TIFF=ON","-DENABLE_WEBP=ON","-DENABLE_OPENJPEG=ON",f"-DGIF_LIBRARY={(ls/'libgif.a').as_posix()}",f"-DGIF_INCLUDE_DIR={inc.as_posix()}",f"-DTIFF_LIBRARY={tiff.as_posix()}",f"-DTIFF_INCLUDE_DIR={inc.as_posix()}","-DBUILD_PROG=OFF","-DSW_BUILD=OFF",f"-DJPEG_LIBRARY={jpeg.as_posix()}",f"-DJPEG_INCLUDE_DIR={inc.as_posix()}",f"-DPNG_LIBRARY={png.as_posix()}",f"-DPNG_PNG_INCLUDE_DIR={inc.as_posix()}",f"-DZLIB_LIBRARY={zlib.as_posix()}",f"-DZLIB_INCLUDE_DIR={inc.as_posix()}")

lpconfig=ls/"cmake/leptonica/LeptonicaConfig.cmake"
lpc=lpconfig.read_text()
insertion="include(CMakeFindDependencyMacro)\nfind_dependency(ZLIB)\nfind_dependency(JPEG)\nfind_dependency(OpenJPEG CONFIG)\nfind_dependency(WebP CONFIG)\n"
lpc=lpc.replace("include(CMakeFindDependencyMacro)\n",insertion,1) if "find_dependency(ZLIB)" not in lpc else lpc
lpconfig.write_text(lpc)
configure("tesseract","-DDISABLED_LEGACY_ENGINE=OFF","-DBUILD_TRAINING_TOOLS=OFF","-DDISABLE_CURL=ON","-DDISABLE_ARCHIVE=ON","-DDISABLE_TIFF=OFF",f"-DZLIB_LIBRARY={zlib.as_posix()}",f"-DZLIB_INCLUDE_DIR={inc.as_posix()}",f"-DJPEG_LIBRARY={jpeg.as_posix()}",f"-DJPEG_INCLUDE_DIR={inc.as_posix()}",f"-DTIFF_LIBRARY={tiff.as_posix()}",f"-DTIFF_INCLUDE_DIR={inc.as_posix()}","-DGRAPHICS_DISABLED=ON","-DENABLE_LTO=OFF","-DENABLE_PRECOMPILED_HEADERS=OFF","-DOPENMP_BUILD=OFF")
run([prefix/"bin/tesseract.exe","--version"])
print("PINNED OCR BUILD COMPLETE",flush=True)
