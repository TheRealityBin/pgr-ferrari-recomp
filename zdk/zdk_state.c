/* Single-logical-context emulation.
 * The Zune ran PGR's loader thread and main thread against ONE GL context, and both Microsoft.Xna.Zune and PGR cache
 * GL state in shared fields (active texture, cull face, depth mask, enabled attribs...). On the PC every thread gets its
 * own shared context, so all state-setting calls are recorded here as the "logical" state; whenever a thread's context
 * is behind (another thread changed state since), the logical state is replayed into it before its next GL call. */
#include "zdk.h"
#include <string.h>
#include <stdio.h>
#include <stdlib.h>

#define MAX_UNITS 8
#define MAX_ATTRIBS 16
#define NCAPS 9
static const unsigned k_caps[NCAPS] = { 0x0BE2 /*BLEND*/, 0x0B44 /*CULL_FACE*/, 0x0B71 /*DEPTH_TEST*/, 0x0BD0 /*DITHER*/,
    0x8037 /*POLYGON_OFFSET_FILL*/, 0x809E /*SAMPLE_ALPHA_TO_COVERAGE*/, 0x80A0 /*SAMPLE_COVERAGE*/, 0x0C11 /*SCISSOR_TEST*/, 0x0B90 /*STENCIL_TEST*/ };

typedef struct { int enabled; int size; unsigned type; unsigned norm; int stride; const void* ptr; unsigned buffer; float cur[4]; } AttribState;
typedef struct {
    unsigned activeTex, tex2D[MAX_UNITS], texCube[MAX_UNITS];
    unsigned program, arrayBuf, elementBuf, renderbuffer, vfbo;
    unsigned char caps[NCAPS];
    unsigned cullFace, frontFace, depthFunc; unsigned char depthMask, colorMask[4];
    float depthRange[2], clearColor[4], clearDepth, polyOffset[2], lineWidth, blendColor[4];
    int clearStencil; int viewport[4], scissor[4];
    unsigned blendEq[2], blendFunc[4];
    unsigned stencilFunc[2][3], stencilOp[2][3], stencilMask[2];
    int unpackAlign, packAlign;
    AttribState attr[MAX_ATTRIBS];
} GState;

static GState G;
volatile int g_epoch = 1;
__thread int t_epoch;
extern void zdk_virtual_bind_fbo(unsigned vfbo);     /* zdk_core.c: binds the per-context real fbo for a virtual name */
extern void zdk_apply_program_blend(unsigned prog);  /* zdk_core.c */
extern void zdk_set_viewport_raw(int x, int y, int w, int h);  /* zdk_core.c: applies screen scaling */
extern void zdk_set_scissor_raw(int x, int y, int w, int h);

static int s_lock;
static ZdkGetProc s_gp;
static void* gl_proc(const char* n) { return s_gp ? s_gp(n) : 0; }
static void lock(void) { while (__sync_lock_test_and_set(&s_lock, 1)) { } }
static void unlock(void) { __sync_lock_release(&s_lock); }

#define FN(name, ret, ...) typedef ret (APIENTRY *PF_##name)(__VA_ARGS__); static PF_##name R_##name;
FN(ActiveTexture, void, unsigned) FN(BindTexture, void, unsigned, unsigned) FN(UseProgram, void, unsigned)
FN(BindBuffer, void, unsigned, unsigned) FN(BindRenderbuffer, void, unsigned, unsigned)
FN(Enable, void, unsigned) FN(Disable, void, unsigned) FN(CullFace, void, unsigned) FN(FrontFace, void, unsigned)
FN(DepthFunc, void, unsigned) FN(DepthMask, void, unsigned char) FN(ColorMask, void, unsigned char, unsigned char, unsigned char, unsigned char)
FN(DepthRange, void, double, double) FN(ClearColor, void, float, float, float, float) FN(ClearDepth, void, double)
FN(ClearStencil, void, int) FN(PolygonOffset, void, float, float) FN(LineWidth, void, float) FN(BlendColor, void, float, float, float, float)
FN(BlendEquationSeparate, void, unsigned, unsigned) FN(BlendFuncSeparate, void, unsigned, unsigned, unsigned, unsigned)
FN(StencilFuncSeparate, void, unsigned, unsigned, int, unsigned) FN(StencilOpSeparate, void, unsigned, unsigned, unsigned, unsigned)
FN(StencilMaskSeparate, void, unsigned, unsigned) FN(PixelStorei, void, unsigned, int)
FN(EnableVertexAttribArray, void, unsigned) FN(DisableVertexAttribArray, void, unsigned)
FN(VertexAttribPointer, void, unsigned, int, unsigned, unsigned char, int, const void*) FN(VertexAttrib4f, void, unsigned, float, float, float, float)

void zdk_draw_trace_init(void);
void zdk_state_init(ZdkGetProc gp)
{
    s_gp = gp;
#define L(n) R_##n = (PF_##n)gp("gl" #n);
    L(ActiveTexture) L(BindTexture) L(UseProgram) L(BindBuffer) L(BindRenderbuffer) L(Enable) L(Disable) L(CullFace) L(FrontFace)
    L(DepthFunc) L(DepthMask) L(ColorMask) L(DepthRange) L(ClearColor) L(ClearDepth) L(ClearStencil) L(PolygonOffset) L(LineWidth)
    L(BlendColor) L(BlendEquationSeparate) L(BlendFuncSeparate) L(StencilFuncSeparate) L(StencilOpSeparate) L(StencilMaskSeparate)
    L(PixelStorei) L(EnableVertexAttribArray) L(DisableVertexAttribArray) L(VertexAttribPointer) L(VertexAttrib4f)
#undef L
    /* GL/GLES defaults */
    memset(&G, 0, sizeof G);
    G.activeTex = 0x84C0; G.caps[3] = 1; /* dither on */
    G.cullFace = 0x0405; G.frontFace = 0x0901; G.depthFunc = 0x0201; G.depthMask = 1;
    G.colorMask[0] = G.colorMask[1] = G.colorMask[2] = G.colorMask[3] = 1;
    G.depthRange[1] = 1; G.clearDepth = 1; G.lineWidth = 1;
    G.blendEq[0] = G.blendEq[1] = 0x8006; G.blendFunc[0] = G.blendFunc[2] = 1;
    for (int f = 0; f < 2; f++) { G.stencilFunc[f][0] = 0x0207; G.stencilFunc[f][2] = 0xFFFFFFFF; G.stencilOp[f][0] = G.stencilOp[f][1] = G.stencilOp[f][2] = 0x1E00; G.stencilMask[f] = 0xFFFFFFFF; }
    G.unpackAlign = G.packAlign = 4;
    for (int i = 0; i < MAX_ATTRIBS; i++) { G.attr[i].size = 4; G.attr[i].type = 0x1406; G.attr[i].cur[3] = 1; }
    G.viewport[2] = 272; G.viewport[3] = 480; G.scissor[2] = 272; G.scissor[3] = 480;
    t_epoch = g_epoch;
    zdk_draw_trace_init();
}

/* replay the logical state into the calling thread's context */
void zdk_state_sync(void)
{
    lock();
    for (int u = 0; u < MAX_UNITS; u++) { R_ActiveTexture(0x84C0 + u); R_BindTexture(0x0DE1, G.tex2D[u]); R_BindTexture(0x8513, G.texCube[u]); }
    R_ActiveTexture(G.activeTex);
    for (int i = 0; i < MAX_ATTRIBS; i++) {
        AttribState* a = &G.attr[i];
        R_BindBuffer(0x8892, a->buffer);
        R_VertexAttribPointer(i, a->size, a->type, (unsigned char)a->norm, a->stride, a->ptr);
        if (a->enabled) R_EnableVertexAttribArray(i); else R_DisableVertexAttribArray(i);
        R_VertexAttrib4f(i, a->cur[0], a->cur[1], a->cur[2], a->cur[3]);
    }
    R_BindBuffer(0x8892, G.arrayBuf);
    R_BindBuffer(0x8893, G.elementBuf);
    R_BindRenderbuffer(0x8D41, G.renderbuffer);
    for (int c = 0; c < NCAPS; c++) if (G.caps[c]) R_Enable(k_caps[c]); else R_Disable(k_caps[c]);
    R_CullFace(G.cullFace); R_FrontFace(G.frontFace); R_DepthFunc(G.depthFunc); R_DepthMask(G.depthMask);
    R_ColorMask(G.colorMask[0], G.colorMask[1], G.colorMask[2], G.colorMask[3]);
    R_DepthRange(G.depthRange[0], G.depthRange[1]);
    R_ClearColor(G.clearColor[0], G.clearColor[1], G.clearColor[2], G.clearColor[3]); R_ClearDepth(G.clearDepth); R_ClearStencil(G.clearStencil);
    R_PolygonOffset(G.polyOffset[0], G.polyOffset[1]); R_LineWidth(G.lineWidth);
    R_BlendColor(G.blendColor[0], G.blendColor[1], G.blendColor[2], G.blendColor[3]);
    R_BlendEquationSeparate(G.blendEq[0], G.blendEq[1]); R_BlendFuncSeparate(G.blendFunc[0], G.blendFunc[1], G.blendFunc[2], G.blendFunc[3]);
    for (int f = 0; f < 2; f++) {
        unsigned face = f ? 0x0405 : 0x0404;
        R_StencilFuncSeparate(face, G.stencilFunc[f][0], (int)G.stencilFunc[f][1], G.stencilFunc[f][2]);
        R_StencilOpSeparate(face, G.stencilOp[f][0], G.stencilOp[f][1], G.stencilOp[f][2]);
        R_StencilMaskSeparate(face, G.stencilMask[f]);
    }
    R_PixelStorei(0x0CF5, G.unpackAlign); R_PixelStorei(0x0D05, G.packAlign);
    unsigned vfbo = G.vfbo; int vp[4], sc[4]; memcpy(vp, G.viewport, sizeof vp); memcpy(sc, G.scissor, sizeof sc);
    unsigned prog = G.program;
    t_epoch = g_epoch;
    unlock();
    zdk_virtual_bind_fbo(vfbo);
    zdk_set_viewport_raw(vp[0], vp[1], vp[2], vp[3]);
    zdk_set_scissor_raw(sc[0], sc[1], sc[2], sc[3]);
    R_UseProgram(prog);
    zdk_apply_program_blend(prog);
}


#define BEGIN() ZDK_CTX(); lock()
#define END() t_epoch = __sync_add_and_fetch(&g_epoch, 1); unlock()

/* ---- recorded state setters (exported to the Zune wrapper) ---- */
ZDK_EXPORT void ZDKGL_glActiveTexture(unsigned t) { BEGIN(); G.activeTex = t; R_ActiveTexture(t); END(); }
ZDK_EXPORT void ZDKGL_glBindTexture(unsigned target, unsigned tex)
{
    BEGIN();
    unsigned u = G.activeTex - 0x84C0; if (u >= MAX_UNITS) u = 0;
    if (target == 0x8513) G.texCube[u] = tex; else G.tex2D[u] = tex;
    R_BindTexture(target, tex);
    { extern float g_zdk_aniso; static unsigned char done[65536];
      if (g_zdk_aniso > 1.0f && target == 0x0DE1 && tex && tex < 65536 && !done[tex]) {
          done[tex] = 1; ((void (APIENTRY *)(unsigned, unsigned, float))g_gl.glTexParameterf)(target, 0x84FE, g_zdk_aniso); } }
    if (g_zdk_trace) zdk_log("glBindTexture unit %u -> %u", u, tex);
    END();
}
ZDK_EXPORT void ZDKGL_glBindBuffer(unsigned target, unsigned b) { BEGIN(); if (target == 0x8893) G.elementBuf = b; else G.arrayBuf = b; R_BindBuffer(target, b); END(); }
ZDK_EXPORT void ZDKGL_glBindRenderbuffer(unsigned target, unsigned rb) { BEGIN(); G.renderbuffer = rb; R_BindRenderbuffer(target, rb); END(); }
static int cap_index(unsigned cap) { for (int i = 0; i < NCAPS; i++) if (k_caps[i] == cap) return i; return -1; }
static int s_noCull = -1, s_noDepth = -1;
ZDK_EXPORT void ZDKGL_glEnable(unsigned cap)
{
    if (s_noCull < 0) { const char* a = getenv("ZDK_NOCULL"); const char* b = getenv("ZDK_NODEPTH"); s_noCull = a && *a == '1'; s_noDepth = b && *b == '1'; }
    if ((cap == 0x0B44 && s_noCull) || (cap == 0x0B71 && s_noDepth)) return;
    if (g_zdk_trace && (cap == 0x0B44 || cap == 0x0B71)) zdk_log("enable %x w=%d", cap, t_zdk_worker);
    BEGIN(); int i = cap_index(cap); if (i >= 0) G.caps[i] = 1; R_Enable(cap); END();
}
ZDK_EXPORT void ZDKGL_glDisable(unsigned cap) { if (g_zdk_trace && (cap == 0x0B44 || cap == 0x0B71)) zdk_log("disable %x w=%d", cap, t_zdk_worker); BEGIN(); int i = cap_index(cap); if (i >= 0) G.caps[i] = 0; R_Disable(cap); END(); }
ZDK_EXPORT void ZDKGL_glCullFace(unsigned m) { if (g_zdk_trace) zdk_log("cullface %x w=%d", m, t_zdk_worker); BEGIN(); G.cullFace = m; R_CullFace(m); END(); }
ZDK_EXPORT void ZDKGL_glFrontFace(unsigned m) { { const char* e = getenv("ZDK_FLIPFRONT"); if (e && *e == '1') m = m == 0x900 ? 0x901 : 0x900; } if (g_zdk_trace) zdk_log("frontface %x w=%d", m, t_zdk_worker); BEGIN(); G.frontFace = m; R_FrontFace(m); END(); }
ZDK_EXPORT void ZDKGL_glDepthFunc(unsigned f) { BEGIN(); G.depthFunc = f; R_DepthFunc(f); END(); }
ZDK_EXPORT void ZDKGL_glDepthMask(unsigned m) { BEGIN(); G.depthMask = m != 0; R_DepthMask((unsigned char)(m != 0)); END(); }
ZDK_EXPORT void ZDKGL_glColorMask(unsigned r, unsigned g, unsigned b, unsigned a)
{ BEGIN(); G.colorMask[0] = r != 0; G.colorMask[1] = g != 0; G.colorMask[2] = b != 0; G.colorMask[3] = a != 0; R_ColorMask(r != 0, g != 0, b != 0, a != 0); END(); }
ZDK_EXPORT void ZDKGL_glDepthRangef(float n, float f) { BEGIN(); G.depthRange[0] = n; G.depthRange[1] = f; R_DepthRange(n, f); END(); }
ZDK_EXPORT void ZDKGL_glClearColor(float r, float g, float b, float a) { BEGIN(); G.clearColor[0] = r; G.clearColor[1] = g; G.clearColor[2] = b; G.clearColor[3] = a; R_ClearColor(r, g, b, a); END(); }
ZDK_EXPORT void ZDKGL_glClearDepthf(float d) { BEGIN(); G.clearDepth = d; R_ClearDepth(d); END(); }
ZDK_EXPORT void ZDKGL_glClearStencil(int s) { BEGIN(); G.clearStencil = s; R_ClearStencil(s); END(); }
ZDK_EXPORT void ZDKGL_glPolygonOffset(float f, float u) { BEGIN(); G.polyOffset[0] = f; G.polyOffset[1] = u; R_PolygonOffset(f, u); END(); }
ZDK_EXPORT void ZDKGL_glLineWidth(float w) { BEGIN(); G.lineWidth = w; R_LineWidth(w); END(); }
ZDK_EXPORT void ZDKGL_glBlendColor(float r, float g, float b, float a) { BEGIN(); G.blendColor[0] = r; G.blendColor[1] = g; G.blendColor[2] = b; G.blendColor[3] = a; R_BlendColor(r, g, b, a); END(); }
ZDK_EXPORT void ZDKGL_glBlendEquation(unsigned m) { BEGIN(); G.blendEq[0] = G.blendEq[1] = m; R_BlendEquationSeparate(m, m); END(); }
ZDK_EXPORT void ZDKGL_glBlendEquationSeparate(unsigned a, unsigned b) { BEGIN(); G.blendEq[0] = a; G.blendEq[1] = b; R_BlendEquationSeparate(a, b); END(); }
ZDK_EXPORT void ZDKGL_glBlendFunc(unsigned s, unsigned d) { BEGIN(); G.blendFunc[0] = G.blendFunc[2] = s; G.blendFunc[1] = G.blendFunc[3] = d; R_BlendFuncSeparate(s, d, s, d); END(); }
ZDK_EXPORT void ZDKGL_glBlendFuncSeparate(unsigned a, unsigned b, unsigned c, unsigned d) { BEGIN(); G.blendFunc[0] = a; G.blendFunc[1] = b; G.blendFunc[2] = c; G.blendFunc[3] = d; R_BlendFuncSeparate(a, b, c, d); END(); }
static void stencil_faces(unsigned face, int* f0, int* f1) { *f0 = face != 0x0405; *f1 = face != 0x0404; }
ZDK_EXPORT void ZDKGL_glStencilFunc(unsigned f, int r, unsigned m) { BEGIN(); for (int i = 0; i < 2; i++) { G.stencilFunc[i][0] = f; G.stencilFunc[i][1] = (unsigned)r; G.stencilFunc[i][2] = m; } R_StencilFuncSeparate(0x0408, f, r, m); END(); }
ZDK_EXPORT void ZDKGL_glStencilFuncSeparate(unsigned face, unsigned f, int r, unsigned m)
{ BEGIN(); int a, b; stencil_faces(face, &a, &b); for (int i = 0; i < 2; i++) if (i ? b : a) { G.stencilFunc[i][0] = f; G.stencilFunc[i][1] = (unsigned)r; G.stencilFunc[i][2] = m; } R_StencilFuncSeparate(face, f, r, m); END(); }
ZDK_EXPORT void ZDKGL_glStencilOp(unsigned s, unsigned z, unsigned p) { BEGIN(); for (int i = 0; i < 2; i++) { G.stencilOp[i][0] = s; G.stencilOp[i][1] = z; G.stencilOp[i][2] = p; } R_StencilOpSeparate(0x0408, s, z, p); END(); }
ZDK_EXPORT void ZDKGL_glStencilOpSeparate(unsigned face, unsigned s, unsigned z, unsigned p)
{ BEGIN(); int a, b; stencil_faces(face, &a, &b); for (int i = 0; i < 2; i++) if (i ? b : a) { G.stencilOp[i][0] = s; G.stencilOp[i][1] = z; G.stencilOp[i][2] = p; } R_StencilOpSeparate(face, s, z, p); END(); }
ZDK_EXPORT void ZDKGL_glStencilMask(unsigned m) { BEGIN(); G.stencilMask[0] = G.stencilMask[1] = m; R_StencilMaskSeparate(0x0408, m); END(); }
ZDK_EXPORT void ZDKGL_glStencilMaskSeparate(unsigned face, unsigned m) { BEGIN(); int a, b; stencil_faces(face, &a, &b); if (a) G.stencilMask[0] = m; if (b) G.stencilMask[1] = m; R_StencilMaskSeparate(face, m); END(); }
ZDK_EXPORT void ZDKGL_glPixelStorei(unsigned p, int v) { BEGIN(); if (p == 0x0CF5) G.unpackAlign = v; else if (p == 0x0D05) G.packAlign = v; R_PixelStorei(p, v); END(); }
ZDK_EXPORT void ZDKGL_glEnableVertexAttribArray(unsigned i) { BEGIN(); if (i < MAX_ATTRIBS) G.attr[i].enabled = 1; R_EnableVertexAttribArray(i); END(); }
ZDK_EXPORT void ZDKGL_glDisableVertexAttribArray(unsigned i) { BEGIN(); if (i < MAX_ATTRIBS) G.attr[i].enabled = 0; R_DisableVertexAttribArray(i); END(); }

static void rec_pointer(unsigned i, int size, unsigned type, unsigned norm, int stride, const void* ptr)
{
    if (i >= MAX_ATTRIBS) return;
    AttribState* a = &G.attr[i];
    a->size = size; a->type = type; a->norm = norm; a->stride = stride; a->ptr = ptr; a->buffer = G.arrayBuf;
}
ZDK_EXPORT void ZDKGL_glVertexAttribPointer(unsigned i, int size, unsigned type, unsigned norm, int stride, void* ptr)
{ BEGIN(); rec_pointer(i, size, type, norm, stride, ptr); R_VertexAttribPointer(i, size, type, (unsigned char)norm, stride, ptr); END(); }

typedef struct { unsigned indx; int size; unsigned type; unsigned normalized; int stride; void* ptr; } ZDKGL_VERTEXATTRIBPOINTER;
ZDK_EXPORT void ZDKGL_glVertexAttribPointerEx(unsigned n, void* arr)
{
    BEGIN();
    const ZDKGL_VERTEXATTRIBPOINTER* a = (const ZDKGL_VERTEXATTRIBPOINTER*)arr;
    for (unsigned k = 0; k < n; k++) {
        rec_pointer(a[k].indx, a[k].size, a[k].type, a[k].normalized, a[k].stride, a[k].ptr);
        R_VertexAttribPointer(a[k].indx, a[k].size, a[k].type, (unsigned char)a[k].normalized, a[k].stride, a[k].ptr);
    }
    END();
}

#define VA(nm, cnt, ...) ZDK_EXPORT void ZDKGL_glVertexAttrib##nm
VA(1f,1)(unsigned i, float x) { BEGIN(); if (i < MAX_ATTRIBS) { G.attr[i].cur[0] = x; G.attr[i].cur[1] = 0; G.attr[i].cur[2] = 0; G.attr[i].cur[3] = 1; } R_VertexAttrib4f(i, x, 0, 0, 1); END(); }
VA(2f,2)(unsigned i, float x, float y) { BEGIN(); if (i < MAX_ATTRIBS) { G.attr[i].cur[0] = x; G.attr[i].cur[1] = y; G.attr[i].cur[2] = 0; G.attr[i].cur[3] = 1; } R_VertexAttrib4f(i, x, y, 0, 1); END(); }
VA(3f,3)(unsigned i, float x, float y, float z) { BEGIN(); if (i < MAX_ATTRIBS) { G.attr[i].cur[0] = x; G.attr[i].cur[1] = y; G.attr[i].cur[2] = z; G.attr[i].cur[3] = 1; } R_VertexAttrib4f(i, x, y, z, 1); END(); }
VA(4f,4)(unsigned i, float x, float y, float z, float w) { BEGIN(); if (i < MAX_ATTRIBS) { G.attr[i].cur[0] = x; G.attr[i].cur[1] = y; G.attr[i].cur[2] = z; G.attr[i].cur[3] = w; } R_VertexAttrib4f(i, x, y, z, w); END(); }
ZDK_EXPORT void ZDKGL_glVertexAttrib1fv(unsigned i, void* v) { const float* f = (const float*)v; ZDKGL_glVertexAttrib1f(i, f[0]); }
ZDK_EXPORT void ZDKGL_glVertexAttrib2fv(unsigned i, void* v) { const float* f = (const float*)v; ZDKGL_glVertexAttrib2f(i, f[0], f[1]); }
ZDK_EXPORT void ZDKGL_glVertexAttrib3fv(unsigned i, void* v) { const float* f = (const float*)v; ZDKGL_glVertexAttrib3f(i, f[0], f[1], f[2]); }
ZDK_EXPORT void ZDKGL_glVertexAttrib4fv(unsigned i, void* v) { const float* f = (const float*)v; ZDKGL_glVertexAttrib4f(i, f[0], f[1], f[2], f[3]); }

/* program / framebuffer / viewport / scissor are recorded by zdk_core.c through these hooks */
void zdk_state_program(unsigned p) { lock(); G.program = p; t_epoch = __sync_add_and_fetch(&g_epoch, 1); unlock(); }
void zdk_state_vfbo(unsigned v) { lock(); G.vfbo = v; t_epoch = __sync_add_and_fetch(&g_epoch, 1); unlock(); }
void zdk_state_viewport(int x, int y, int w, int h) { lock(); G.viewport[0] = x; G.viewport[1] = y; G.viewport[2] = w; G.viewport[3] = h; t_epoch = __sync_add_and_fetch(&g_epoch, 1); unlock(); }
void zdk_state_scissor(int x, int y, int w, int h) { lock(); G.scissor[0] = x; G.scissor[1] = y; G.scissor[2] = w; G.scissor[3] = h; t_epoch = __sync_add_and_fetch(&g_epoch, 1); unlock(); }
unsigned zdk_state_get_vfbo(void) { return G.vfbo; }

/* ---- draw calls (+ optional single-frame trace: ZDK_FRAMETRACE=<frame number>) ---- */
static int s_frame, s_traceFrame = -1;
void zdk_frame_end(void) { s_frame++; }
void zdk_trace_next_frame(void) { s_traceFrame = s_frame + 1; }
void zdk_draw_trace_init(void) { const char* e = getenv("ZDK_FRAMETRACE"); if (e) s_traceFrame = atoi(e); }
static unsigned s_dumped[4096];
static void dump_unit(unsigned unit)
{
    unsigned tex = G.tex2D[unit];
    if (!tex || tex >= 4096 || s_dumped[tex]) return;
    s_dumped[tex] = 1;
    void (APIENTRY *getLvl)(unsigned, int, unsigned, int*) = (void*)gl_proc("glGetTexLevelParameteriv");
    void (APIENTRY *getImg)(unsigned, int, unsigned, unsigned, void*) = (void*)gl_proc("glGetTexImage");
    R_ActiveTexture(0x84C0 + unit);
    int w = 0, h = 0, mx = 0, mn = 0; getLvl(0x0DE1, 0, 0x1000, &w); getLvl(0x0DE1, 0, 0x1001, &h);
    void (APIENTRY *getTp)(unsigned, unsigned, int*) = (void*)gl_proc("glGetTexParameteriv");
    getTp(0x0DE1, 0x813D, &mx); getTp(0x0DE1, 0x2801, &mn);
    int lw[16] = {0}; for (int l = 0; l < 12; l++) getLvl(0x0DE1, l, 0x1000, &lw[l]);
    zdk_log("tex %u: %dx%d maxlevel=%d minfilter=%x levels w: %d %d %d %d %d %d %d %d %d %d %d", tex, w, h, mx, mn, lw[0], lw[1], lw[2], lw[3], lw[4], lw[5], lw[6], lw[7], lw[8], lw[9], lw[10]);
    if (w > 0 && h > 0 && w <= 2048 && h <= 2048) {
        unsigned char* px = (unsigned char*)malloc((size_t)w * h * 4);
        getImg(0x0DE1, 0, 0x1908, 0x1401, px);
        char path[128]; snprintf(path, sizeof path, "/tmp/draw_tex_%u.pam", tex);
        FILE* f = fopen(path, "wb");
        if (f) { fprintf(f, "P7\nWIDTH %d\nHEIGHT %d\nDEPTH 4\nMAXVAL 255\nTUPLTYPE RGB_ALPHA\nENDHDR\n", w, h); fwrite(px, 1, (size_t)w * h * 4, f); fclose(f); }
        free(px);
    }
    R_ActiveTexture(G.activeTex);
}
const char* zdk_program_name(unsigned prog);
void* g_getBufSub;
const char* zdk_program_name(unsigned prog);
/* ZDK_DUMPVERTS=<shader name>: in the traced frame, read back that program's indexed positions and report outliers. */
static void dump_verts(unsigned mode, int count, unsigned type, const void* idx)
{
    const char* want = getenv("ZDK_DUMPVERTS");
    if (!want || !*want || strcmp(want, zdk_program_name(G.program)) != 0 || !g_getBufSub) return;
    if (!G.elementBuf || !G.attr[0].buffer || type != 0x1403 /* USHORT */) { zdk_log("  dumpverts: unsupported (ebuf %u, vbuf %u, type %x)", G.elementBuf, G.attr[0].buffer, type); return; }
    void (APIENTRY *gbs)(unsigned, intptr_t, intptr_t, void*) = (void (APIENTRY *)(unsigned, intptr_t, intptr_t, void*))g_getBufSub;
    void (APIENTRY *bind)(unsigned, unsigned) = (void (APIENTRY *)(unsigned, unsigned))g_gl.glBindBuffer;
    unsigned short* ix = (unsigned short*)malloc((size_t)count * 2);
    gbs(0x8893, (intptr_t)idx, (intptr_t)count * 2, ix);   /* element buffer is bound */
    int mx = 0; for (int i = 0; i < count; i++) if (ix[i] > mx) mx = ix[i];
    int stride = G.attr[0].stride ? G.attr[0].stride : 12;
    size_t bytes = (size_t)(mx + 1) * stride;
    unsigned char* vb = (unsigned char*)malloc(bytes);
    bind(0x8892, G.attr[0].buffer); gbs(0x8892, (intptr_t)G.attr[0].ptr, (intptr_t)bytes, vb); bind(0x8892, G.arrayBuf);
    float lo[3] = { 1e30f, 1e30f, 1e30f }, hi[3] = { -1e30f, -1e30f, -1e30f }; int bad = 0;
    for (int i = 0; i < count; i++) {
        float* p = (float*)(vb + (size_t)ix[i] * stride);
        int odd = 0;
        for (int c = 0; c < 3; c++) { float v = p[c]; if (v != v || v > 1e5f || v < -1e5f) odd = 1; else { if (v < lo[c]) lo[c] = v; if (v > hi[c]) hi[c] = v; } }
        if (odd && bad++ < 6) zdk_log("  dumpverts: idx[%d]=%u pos %g %g %g", i, ix[i], p[0], p[1], p[2]);
    }
    zdk_log("  dumpverts: mode %u n %d maxidx %d stride %d range x[%g,%g] y[%g,%g] z[%g,%g] outliers %d", mode, count, mx, stride, lo[0], hi[0], lo[1], hi[1], lo[2], hi[2], bad);
    free(ix); free(vb);
}
static void trace_draw(const char* what, unsigned mode, int count, unsigned type, const void* idx)
{
    if (s_frame != s_traceFrame) return;
    dump_unit(0); dump_unit(1);
    char a[512]; int o = 0;
    for (int i = 0; i < MAX_ATTRIBS; i++) if (G.attr[i].enabled)
        o += snprintf(a + o, sizeof a - o, " a%d:%d/%x/n%u/s%d/b%u/%p", i, G.attr[i].size, G.attr[i].type, G.attr[i].norm, G.attr[i].stride, G.attr[i].buffer, G.attr[i].ptr);
    zdk_log("DRAW %s mode=%u n=%d prog=%u(%s) abuf=%u fbo=%u tex0=%u tex1=%u ebuf=%u cull=%d/%x front=%x depth=%d/%x mask=%d %s", what, mode, count,
        G.program, zdk_program_name(G.program), G.arrayBuf, G.vfbo, G.tex2D[0], G.tex2D[1], G.elementBuf, G.caps[1], G.cullFace, G.frontFace, G.caps[2], G.depthFunc, G.depthMask, a);
    if (strcmp(what, "arr") != 0) dump_verts(mode, count, type, idx);
}
const char* zdk_program_name(unsigned prog);
typedef void (APIENTRY *PF_DrawElements)(unsigned, int, unsigned, const void*);
typedef void (APIENTRY *PF_DrawArrays)(unsigned, int, int);
typedef void (APIENTRY *PF_DrawRangeElements)(unsigned, unsigned, unsigned, int, unsigned, const void*);
static int s_onlyProg = -2;
/* F10 / Shift+F10: hide one 3D program at a time (diagnostics); F9 shows everything again. */

static unsigned s_seen[256]; static int s_nSeen; static unsigned s_hideProg; static int s_hideIdx = -1;
static void note_prog(unsigned p)
{
    for (int i = 0; i < s_nSeen; i++) if (s_seen[i] == p) return;
    if (s_nSeen < 256) { int i = s_nSeen++; while (i > 0 && s_seen[i - 1] > p) { s_seen[i] = s_seen[i - 1]; i--; } s_seen[i] = p; }
}
int zdk_state_seen_count(void) { return s_nSeen; }
unsigned zdk_state_seen(int i) { return s_seen[i]; }
void zdk_state_set_hide(unsigned p) { s_hideProg = p; s_hideIdx = -1; }
ZDK_EXPORT void ZDKShim_CycleHide(int dir)
{
    if (dir == 0 || s_nSeen == 0) { s_hideIdx = -1; s_hideProg = 0; zdk_log("F9: showing all programs"); return; }
    s_hideIdx += dir;
    if (s_hideIdx >= s_nSeen) s_hideIdx = -1; else if (s_hideIdx < -1) s_hideIdx = s_nSeen - 1;
    s_hideProg = s_hideIdx < 0 ? 0 : s_seen[s_hideIdx];
    if (s_hideProg) zdk_log("F10: hiding program %u (%s)  [%d of %d]", s_hideProg, zdk_program_name(s_hideProg), s_hideIdx + 1, s_nSeen);
    else zdk_log("F10: showing all programs");
}
/* ZDK semantics: vertex attribute layouts follow the buffer bound at draw time. PGR binds the next mesh's VBO and
 * draws without respecifying the layout when it is unchanged; desktop GL would keep reading the previous VBO
 * (out of bounds -> streaks). Re-point buffer-backed attributes at the currently bound array buffer. */
static int s_noRepoint = -1;
static void repoint_attribs(void)
{
    if (s_noRepoint < 0) { const char* e = getenv("ZDK_NOREPOINT"); s_noRepoint = e && *e == '1'; }
    if (s_noRepoint || !G.arrayBuf) return;
    for (int i = 0; i < MAX_ATTRIBS; i++) {
        AttribState* a = &G.attr[i];
        if (!a->enabled || !a->buffer || a->buffer == G.arrayBuf) continue;
        a->buffer = G.arrayBuf;
        R_VertexAttribPointer(i, a->size, a->type, (unsigned char)a->norm, a->stride, a->ptr);
    }
}
static int skip_draw(void)
{
    repoint_attribs();
    if (s_onlyProg == -2) { const char* e = getenv("ZDK_ONLYPROG"); s_onlyProg = e && *e ? atoi(e) : -1; }
    if (G.vfbo != 0) { note_prog(G.program); if (s_hideProg && G.program == s_hideProg) return 1; }
    return s_onlyProg >= 0 && G.vfbo != 0 && (int)G.program != s_onlyProg;
}
ZDK_EXPORT void ZDKGL_glDrawElements(unsigned mode, int count, unsigned type, void* idx) { ZDK_CTX(); if (skip_draw()) return; trace_draw("elem", mode, count, type, idx); ((PF_DrawElements)g_gl.glDrawElements)(mode, count, type, idx); }
ZDK_EXPORT void ZDKGL_glDrawArrays(unsigned mode, int first, int count) { ZDK_CTX(); if (skip_draw()) return; trace_draw("arr", mode, count, first, 0); ((PF_DrawArrays)g_gl.glDrawArrays)(mode, first, count); }
ZDK_EXPORT void ZDKGL_glDrawRangeElements(unsigned mode, unsigned start, unsigned end, int count, unsigned type, void* idx) { ZDK_CTX(); if (skip_draw()) return; trace_draw("range", mode, count, type, idx); ((PF_DrawRangeElements)g_gl.glDrawRangeElements)(mode, start, end, count, type, idx); }

/* ---- buffer objects (hand-written for ZDK_BUFLOG diagnostics) ---- */
static int buflog(void) { static int v = -1; if (v < 0) { const char* e = getenv("ZDK_BUFLOG"); v = e && *e == '1'; } return v; }
static unsigned bound_buf(unsigned target)
{
    int b = 0; ((void (APIENTRY *)(unsigned, int*))g_gl.glGetIntegerv)(target == 0x8893 ? 0x8895 : 0x8894, &b); return (unsigned)b;
}
ZDK_EXPORT unsigned ZDKGL_glBufferData(unsigned target, int size, void* data, unsigned usage)
{
    ZDK_CTX();
    ((void (APIENTRY *)(unsigned, intptr_t, const void*, unsigned))g_gl.glBufferData)(target, size, data, usage);
    ZDK_WORKER_FLUSH();
    if (buflog()) { const float* f = (const float*)data; zdk_log("bufdata %s buf %u size %d data %p usage %x worker %d first %g %g %g", target == 0x8893 ? "elem" : "array", bound_buf(target), size, data, usage, t_zdk_worker, f && size >= 12 ? f[0] : 0, f && size >= 12 ? f[1] : 0, f && size >= 12 ? f[2] : 0); }
    return 0;
}
ZDK_EXPORT void ZDKGL_glBufferSubData(unsigned target, int offset, int size, void* data)
{
    ZDK_CTX();
    ((void (APIENTRY *)(unsigned, intptr_t, intptr_t, const void*))g_gl.glBufferSubData)(target, offset, size, data);
    ZDK_WORKER_FLUSH();
    if (buflog()) zdk_log("bufsub %s buf %u off %d size %d worker %d", target == 0x8893 ? "elem" : "array", bound_buf(target), offset, size, t_zdk_worker);
}
ZDK_EXPORT void ZDKGL_glGenBuffers(int n, void* bufs)
{
    ZDK_CTX();
    ((void (APIENTRY *)(int, unsigned*))g_gl.glGenBuffers)(n, (unsigned*)bufs);
    if (buflog()) for (int i = 0; i < n; i++) zdk_log("genbuf %u worker %d", ((unsigned*)bufs)[i], t_zdk_worker);
}
ZDK_EXPORT void ZDKGL_glDeleteBuffers(int n, void* bufs)
{
    ZDK_CTX();
    if (buflog()) for (int i = 0; i < n; i++) zdk_log("delbuf %u worker %d", ((unsigned*)bufs)[i], t_zdk_worker);
    ((void (APIENTRY *)(int, const unsigned*))g_gl.glDeleteBuffers)(n, (const unsigned*)bufs);
}
