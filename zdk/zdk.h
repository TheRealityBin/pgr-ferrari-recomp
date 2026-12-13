/* ZDK shim for PGR: Ferrari Edition PC port.
 * Implements the native "ZDK" exports that Microsoft.Xna.Zune.dll P/Invokes,
 * on top of desktop OpenGL (compatibility profile, 2.1+ with FBOs).
 * The host (managed launcher) owns the window and GL context and calls ZDKShim_* first. */
#pragma once
#include <stdint.h>
#include <stddef.h>

#ifdef _WIN32
#  define ZDK_EXPORT __declspec(dllexport)
#  define APIENTRY __stdcall
#else
#  define ZDK_EXPORT __attribute__((visibility("default")))
#  define APIENTRY
#endif

#include "zdk_gl_table.h"

typedef void* (*ZdkGetProc)(const char* name);
extern ZdkGlTable g_gl;

/* GL may be called from any thread (the Zune runtime allowed it; PGR loads on a worker thread under its own lock).
 * Each new thread gets a shared context from the host on its first GL call. */
extern __thread int t_zdk_bound, t_zdk_worker;
void zdk_bind_thread(void);
void zdk_worker_flush(void);
extern __thread int t_epoch;
extern volatile int g_epoch;
void zdk_state_sync(void);
void zdk_state_init(ZdkGetProc gp);
void zdk_state_program(unsigned p);
void zdk_state_vfbo(unsigned v);
void zdk_state_viewport(int x, int y, int w, int h);
void zdk_state_scissor(int x, int y, int w, int h);
unsigned zdk_state_get_vfbo(void);
void zdk_set_viewport_raw(int x, int y, int w, int h);
void zdk_set_scissor_raw(int x, int y, int w, int h);
void zdk_virtual_bind_fbo(unsigned v);
void zdk_apply_program_blend(unsigned prog);
#define ZDK_CTX() do { if (!t_zdk_bound) zdk_bind_thread(); if (t_epoch != g_epoch) zdk_state_sync(); } while (0)
#define ZDK_WORKER_FLUSH() do { if (t_zdk_worker) zdk_worker_flush(); } while (0)
unsigned int zdk_gl_status(void);
void zdk_log(const char* fmt, ...);
extern int g_zdk_trace;
void zdk_dump_tex(int w, int h, unsigned fmt);

/* host callbacks */
typedef void (*ZdkSwap)(void);
typedef int (*ZdkBindThread)(void);   /* host makes a shared context current on the calling thread */

/* GL constants used by the shim */
#define GL_NO_ERROR 0
#define GL_OUT_OF_MEMORY 0x0505
#define GL_FRAMEBUFFER 0x8D40
#define GL_READ_FRAMEBUFFER 0x8CA8
#define GL_DRAW_FRAMEBUFFER 0x8CA9
#define GL_RENDERBUFFER 0x8D41
#define GL_COLOR_ATTACHMENT0 0x8CE0
#define GL_DEPTH_ATTACHMENT 0x8D00
#define GL_STENCIL_ATTACHMENT 0x8D20
#define GL_DEPTH24_STENCIL8 0x88F0
#define GL_TEXTURE_2D 0x0DE1
#define GL_TEXTURE0 0x84C0
#define GL_RGBA 0x1908
#define GL_RGB 0x1907
#define GL_UNSIGNED_BYTE 0x1401
#define GL_FLOAT 0x1406
#define GL_TEXTURE_MIN_FILTER 0x2801
#define GL_TEXTURE_MAG_FILTER 0x2800
#define GL_TEXTURE_WRAP_S 0x2802
#define GL_TEXTURE_WRAP_T 0x2803
#define GL_LINEAR 0x2601
#define GL_NEAREST 0x2600
#define GL_CLAMP_TO_EDGE 0x812F
#define GL_TRIANGLE_STRIP 0x0005
#define GL_VERTEX_SHADER 0x8B31
#define GL_FRAGMENT_SHADER 0x8B30
#define GL_COMPILE_STATUS 0x8B81
#define GL_LINK_STATUS 0x8B82
#define GL_DEPTH_TEST 0x0B71
#define GL_BLEND 0x0BE2
#define GL_CULL_FACE 0x0B44
#define GL_SCISSOR_TEST 0x0C11
#define GL_STENCIL_TEST 0x0B90
#define GL_COLOR_BUFFER_BIT 0x4000
#define GL_DEPTH_BUFFER_BIT 0x0100
#define GL_STENCIL_BUFFER_BIT 0x0400
#define GL_VIEWPORT 0x0BA2
#define GL_SCISSOR_BOX 0x0C10
#define GL_CURRENT_PROGRAM 0x8B8D
#define GL_ARRAY_BUFFER 0x8892
#define GL_ELEMENT_ARRAY_BUFFER 0x8893
#define GL_ARRAY_BUFFER_BINDING 0x8894
#define GL_ACTIVE_TEXTURE 0x84E0
#define GL_TEXTURE_BINDING_2D 0x8069
#define GL_FRAMEBUFFER_BINDING 0x8CA6
#define GL_COLOR_WRITEMASK 0x0C23
#define GL_DEPTH_WRITEMASK 0x0B72
#define GL_SHADING_LANGUAGE_VERSION 0x8B8C
#define GL_VERSION 0x1F02
#define GL_VENDOR 0x1F00
#define GL_RENDERER 0x1F01
#define GL_EXTENSIONS 0x1F03
#define GL_VERTEX_PROGRAM_POINT_SIZE 0x8642
#define GL_POINT_SPRITE 0x8861
#define GL_NVIDIA_PLATFORM_BINARY_NV 0x890B
#define GL_MAX_VERTEX_UNIFORM_VECTORS 0x8DFB
#define GL_MAX_FRAGMENT_UNIFORM_VECTORS 0x8DFD
#define GL_MAX_VARYING_VECTORS 0x8DFC
#define GL_MAX_VERTEX_UNIFORM_COMPONENTS 0x8B4A
#define GL_MAX_FRAGMENT_UNIFORM_COMPONENTS 0x8B49
#define GL_MAX_VARYING_FLOATS 0x8B4B
#define GL_IMPLEMENTATION_COLOR_READ_TYPE 0x8B9A
#define GL_IMPLEMENTATION_COLOR_READ_FORMAT 0x8B9B
#define GL_SHADER_COMPILER 0x8DFA
#define GL_NUM_SHADER_BINARY_FORMATS 0x8DF9
#define GL_SHADER_BINARY_FORMATS 0x8DF8
#define GL_INT 0x1404
