#!/usr/bin/env bash
# 编译 Hozine 的原生扫描库（x86-64）。
#   Linux x64   -> out/libhznative.so
#   Windows x64 -> out/hznative.dll（交叉编译，需要 mingw-w64）
# macOS / ARM 不提供二进制，运行时会自动回退到托管实现。
#
# 依赖：nasm、gcc、x86_64-w64-mingw32-gcc
set -euo pipefail

cd "$(dirname "$0")"
OUT="out"
mkdir -p "$OUT"

echo "[1/3] Linux x64 (ELF, System V ABI)"
nasm -f elf64 -DHZN_SYSV -o "$OUT/hznative_sysv.o" hznative.asm
gcc -shared -fPIC -o "$OUT/libhznative.so" "$OUT/hznative_sysv.o"

echo "[2/3] Windows x64 (COFF, Microsoft ABI)"
nasm -f win64 -o "$OUT/hznative_win.o" hznative.asm
x86_64-w64-mingw32-gcc -shared -o "$OUT/hznative.dll" \
    "$OUT/hznative_win.o" hznative.def \
    -Wl,--out-implib,"$OUT/libhznative.a"

echo "[3/3] 产物"
ls -lh "$OUT/libhznative.so" "$OUT/hznative.dll"
