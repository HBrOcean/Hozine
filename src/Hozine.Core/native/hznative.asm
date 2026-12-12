; ============================================================================
;  hznative.asm —— Horizon Launcher 的高频字节扫描原语（x86-64）
;
;  一份源码，两种调用约定：
;     nasm -f elf64 -DHZN_SYSV  hznative.asm   → Linux / macOS
;     nasm -f win64             hznative.asm   → Windows
;
;  只使用 SSE2（x86-64 架构基线）与 POPCNT 之外的基础指令；
;  POPCNT 在 2008 年后的 CPU 上全部可用，C# 侧还会再做一次 IsSupported 检查。
;
;  导出：
;     int64_t hzn_count_byte(const uint8_t* buf, size_t len, uint8_t value)
;     int64_t hzn_find_substring(const uint8_t* hay, size_t hayLen,
;                                const uint8_t* needle, size_t needleLen)
; ============================================================================

bits 64
default rel

section .text

; ---------------------------- 参数寄存器映射 ----------------------------
%ifdef HZN_SYSV
  %define A1  rdi
  %define A2  rsi
  %define A3  rdx
  %define A4  rcx
  %define A3D edx
  %define A4D ecx
%else
  %define A1  rcx
  %define A2  rdx
  %define A3  r8
  %define A4  r9
  %define A3D r8d
  %define A4D r9d
%endif

; ============================================================================
; int64_t hzn_count_byte(const uint8_t* buf, size_t len, uint8_t value)
;
; 每轮比较 16 字节（pcmpeqb + pmovmskb），用 popcnt 把掩码转成命中数。
; 尾部不足 16 字节的部分用标量循环处理。
; ============================================================================
global hzn_count_byte
hzn_count_byte:
    mov     rdi, A1                 ; buf
    mov     rsi, A2                 ; len
    mov     r9d, A3D                ; value（先存起来，edx 用作计数器）
    xor     eax, eax
    test    rsi, rsi
    jz      .c_done

    movd    xmm1, r9d
    punpcklbw xmm1, xmm1
    punpcklwd xmm1, xmm1
    pshufd  xmm1, xmm1, 0           ; 把 value 广播到 xmm1 的 16 个字节

    xor     edx, edx                ; 命中总数
    mov     r8, rsi
    shr     r8, 4                   ; 16 字节块数量
    jz      .c_tail

.c_loop:
    movdqu   xmm0, [rdi]
    pcmpeqb  xmm0, xmm1
    pmovmskb ecx, xmm0              ; 16 位掩码：命中的字节位置为 1
    popcnt   ecx, ecx
    add      edx, ecx
    add      rdi, 16
    dec      r8
    jnz      .c_loop

.c_tail:
    and      esi, 15
    jz       .c_sum
.c_tloop:
    movzx    ecx, byte [rdi]
    cmp      ecx, r9d
    jne      .c_skip
    inc      edx
.c_skip:
    inc      rdi
    dec      esi
    jnz      .c_tloop
.c_sum:
    mov      eax, edx
.c_done:
    ret

; ============================================================================
; int64_t hzn_find_substring(const uint8_t* hay, size_t hayLen,
;                            const uint8_t* needle, size_t needleLen)
;
; 返回第一次出现的下标，未找到返回 -1，needle 为空返回 0。
;
; 策略：先用 SSE2 把 needle 的首字节在 hay 中以 16 字节为单位并行比较，
; 掩码里每一位代表一个候选位置；再用标量循环核对整个 needle。
; 命中首字节之前完全不需要逐字节读取，这是相对托管 IndexOf 的主要优势。
; ============================================================================
global hzn_find_substring
hzn_find_substring:
    push    rbx

    mov     rdi, A1                 ; hay
    mov     rsi, A2                 ; hayLen
    mov     rdx, A3                 ; needle
    mov     rcx, A4                 ; needleLen

    test    rcx, rcx
    jz      .f_zero
    cmp     rsi, rcx
    jb      .f_notfound

    mov     r9, rsi
    sub     r9, rcx                 ; r9 = 最后一个可能的起始位置

    movzx   eax, byte [rdx]
    movd    xmm1, eax
    punpcklbw xmm1, xmm1
    punpcklwd xmm1, xmm1
    pshufd  xmm1, xmm1, 0           ; 广播 needle[0]

    xor     r8, r8                  ; r8 = 当前窗口起点

.f_block:
    lea     rax, [r8 + 16]
    cmp     rax, rsi
    ja      .f_tail                 ; 剩余不足 16 字节，转标量

    movdqu   xmm0, [rdi + r8]
    pcmpeqb  xmm0, xmm1
    pmovmskb r10d, xmm0
    test     r10d, r10d
    jz       .f_next16

.f_bits:
    test     r10d, r10d             ; 块内候选已处理完 -> 下一块
    jz       .f_next16
    bsf      eax, r10d              ; 最低的候选位
    btr      r10d, eax              ; 清除该位，继续处理同块内的下一个
    lea      r11, [r8 + rax]        ; cand
    cmp      r11, r9
    ja       .f_notfound            ; 越过后面的可能起点，肯定没有了

    lea      rax, [rdi + r11]       ; rax = hay + cand
    mov      r11, 1                 ; needle 下标
.f_cmp:
    cmp      r11, rcx
    jae      .f_found               ; 全字节相同
    mov      bl, [rdx + r11]
    cmp      bl, [rax + r11]
    jne      .f_bits                ; 失配，处理下一个候选位
    inc      r11
    jmp      .f_cmp

.f_found:
    sub      rax, rdi               ; rax = cand
    pop      rbx
    ret

.f_next16:
    add      r8, 16
    jmp      .f_block

.f_tail:
    cmp      r8, r9
    ja       .f_notfound
    lea      rax, [rdi + r8]
    xor      r11d, r11d
.f_tcmp:
    cmp      r11, rcx
    jae      .f_found
    mov      bl, [rdx + r11]
    cmp      bl, [rax + r11]
    jne      .f_tnext
    inc      r11
    jmp      .f_tcmp
.f_tnext:
    inc      r8
    jmp      .f_tail

.f_notfound:
    mov      rax, -1
    pop      rbx
    ret

.f_zero:
    xor      eax, eax
    pop      rbx
    ret


section .text

; ============================================================================
; int64_t hzn_find_substring_avx2(const uint8_t* hay, size_t hayLen,
;                                 const uint8_t* needle, size_t needleLen)
;
; 与 SSE2 版本逻辑相同，但一次处理 32 字节（AVX2 的 vpcmpeqb / vpmovmskb）。
; 调用前必须确认 CPU 支持 AVX2（C# 侧用 Avx2.IsSupported 判断）。
; ============================================================================
global hzn_find_substring_avx2
hzn_find_substring_avx2:
    push    rbx

%ifdef HZN_SYSV
    mov     rdi, rdi
    mov     rsi, rsi
    mov     rdx, rdx
    mov     rcx, rcx
%else
    mov     rdi, rcx
    mov     rsi, rdx
    mov     rdx, r8
    mov     rcx, r9
%endif

    test    rcx, rcx
    jz      .a_zero
    cmp     rsi, rcx
    jb      .a_notfound

    mov     r9, rsi
    sub     r9, rcx

    movzx   eax, byte [rdx]
    vmovd   xmm1, eax
    vpbroadcastb ymm1, xmm1
    vpxor   ymm2, ymm2, ymm2

    xor     r8, r8
.a_block:
    lea     rax, [r8 + 32]
    cmp     rax, rsi
    ja      .a_tail

    vmovdqu  ymm0, [rdi + r8]
    vpcmpeqb ymm0, ymm0, ymm1
    vpmovmskb r10d, ymm0
    test     r10d, r10d
    jz       .a_next32

.a_bits:
    test     r10d, r10d
    jz       .a_next32
    bsf      eax, r10d
    btr      r10d, eax
    lea      r11, [r8 + rax]
    cmp      r11, r9
    ja       .a_notfound

    lea      rax, [rdi + r11]
    mov      r11, 1
.a_cmp:
    cmp      r11, rcx
    jae      .a_found
    mov      bl, [rdx + r11]
    cmp      bl, [rax + r11]
    jne      .a_bits
    inc      r11
    jmp      .a_cmp

.a_found:
    sub      rax, rdi
    vzeroupper
    pop      rbx
    ret

.a_next32:
    add      r8, 32
    jmp      .a_block

.a_tail:
    cmp      r8, r9
    ja       .a_notfound
    lea      rax, [rdi + r8]
    xor      r11d, r11d
.a_tcmp:
    cmp      r11, rcx
    jae      .a_found
    mov      bl, [rdx + r11]
    cmp      bl, [rax + r11]
    jne      .a_tnext
    inc      r11
    jmp      .a_tcmp
.a_tnext:
    inc      r8
    jmp      .a_tail

.a_notfound:
    mov      rax, -1
    vzeroupper
    pop      rbx
    ret

.a_zero:
    xor      eax, eax
    vzeroupper
    pop      rbx
    ret

; 栈上不留可执行标记（仅对 ELF 有意义，Windows 的 COFF 会忽略）
%ifdef HZN_SYSV
section .note.GNU-stack noalloc noexec nowrite progbits
%endif
