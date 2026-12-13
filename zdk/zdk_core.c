/* ZDK shim core: host API, GL specials, shader translation, offscreen screen + present. */
#include "zdk.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <stdarg.h>
#include <time.h>
#include <sys/stat.h>
#ifdef _WIN32
#include <direct.h>
#endif

ZdkGlTable g_gl;
int g_zdk_trace;

/* desktop-only entry points the shim uses itself */
static struct {
    void (APIENTRY *ShaderSource)(unsigned, int, const char* const*, const int*);
    void (APIENTRY *CompileShader)(unsigned);
    void (APIENTRY *GetShaderiv)(unsigned, unsigned, int*);
    void (APIENTRY *GetShaderInfoLog)(unsigned, int, int*, char*);
    void (APIENTRY *GetProgramiv)(unsigned, unsigned, int*);
    void (APIENTRY *GetProgramInfoLog)(unsigned, int, int*, char*);
    void (APIENTRY *BlitFramebuffer)(int, int, int, int, int, int, int, int, unsigned, unsigned);
    void (APIENTRY *GenVertexArrays)(int, unsigned*);
    void (APIENTRY *BindVertexArray)(unsigned);
    void (APIENTRY *ClearDepth)(double);
    void (APIENTRY *DepthRange)(double, double);
    void (APIENTRY *ClearDepthf)(float);
    void (APIENTRY *DepthRangef)(float, float);
    const unsigned char* (APIENTRY *GetString)(unsigned);
    void (APIENTRY *GetIntegerv)(unsigned, int*);
    void (APIENTRY *GetFloatv)(unsigned, float*);
    void (APIENTRY *GetBooleanv)(unsigned, unsigned char*);
    void (APIENTRY *VertexAttribPointer)(unsigned, int, unsigned, unsigned char, int, const void*);
    void (APIENTRY *BindFramebuffer)(unsigned, unsigned);
    void (APIENTRY *Viewport)(int, int, int, int);
    void (APIENTRY *Scissor)(int, int, int, int);
    void (APIENTRY *GetShaderPrecisionFormat)(unsigned, unsigned, int*, int*);
    void (APIENTRY *ReadPixels)(int, int, int, int, unsigned, unsigned, void*);
    void (APIENTRY *CopyTexImage2D)(unsigned, int, unsigned, int, int, int, int, int);
    void (APIENTRY *CopyTexSubImage2D)(unsigned, int, int, int, int, int, int, int);
    void (APIENTRY *Enable)(unsigned);
    void (APIENTRY *Disable)(unsigned);
    unsigned char (APIENTRY *IsEnabled)(unsigned);
    unsigned (APIENTRY *GetError)(void);
    void (APIENTRY *ColorMask)(unsigned char, unsigned char, unsigned char, unsigned char);
    void (APIENTRY *DepthMask)(unsigned char);
    void (APIENTRY *ClearColor)(float, float, float, float);
    void (APIENTRY *Clear)(unsigned);
    void (APIENTRY *GenFramebuffers)(int, unsigned*);
    void (APIENTRY *DeleteFramebuffers)(int, const unsigned*);
    void (APIENTRY *GenRenderbuffers)(int, unsigned*);
    void (APIENTRY *DeleteRenderbuffers)(int, const unsigned*);
    void (APIENTRY *BindRenderbuffer)(unsigned, unsigned);
    void (APIENTRY *RenderbufferStorage)(unsigned, unsigned, int, int);
    void (APIENTRY *FramebufferRenderbuffer)(unsigned, unsigned, unsigned, unsigned);
    void (APIENTRY *FramebufferTexture2D)(unsigned, unsigned, unsigned, unsigned, int);
    void (APIENTRY *GenTextures)(int, unsigned*);
    void (APIENTRY *DeleteTextures)(int, const unsigned*);
    void (APIENTRY *BindTexture)(unsigned, unsigned);
    void (APIENTRY *ActiveTexture)(unsigned);
    void (APIENTRY *TexImage2D)(unsigned, int, int, int, int, int, unsigned, unsigned, const void*);
    void (APIENTRY *TexParameteri)(unsigned, unsigned, int);
    unsigned (APIENTRY *CreateShader)(unsigned);
    unsigned (APIENTRY *CreateProgram)(void);
    void (APIENTRY *AttachShader)(unsigned, unsigned);
    void (APIENTRY *BindAttribLocation)(unsigned, unsigned, const char*);
    void (APIENTRY *LinkProgram)(unsigned);
    void (APIENTRY *UseProgram)(unsigned);
    int (APIENTRY *GetUniformLocation)(unsigned, const char*);
    void (APIENTRY *Uniform1i)(int, int);
    void (APIENTRY *Uniform4f)(int, float, float, float, float);
    void (APIENTRY *GenBuffers)(int, unsigned*);
    void (APIENTRY *BindBuffer)(unsigned, unsigned);
    void (APIENTRY *BufferData)(unsigned, ptrdiff_t, const void*, unsigned);
    void (APIENTRY *EnableVertexAttribArray)(unsigned);
    void (APIENTRY *DisableVertexAttribArray)(unsigned);
    void (APIENTRY *GetVertexAttribiv)(unsigned, unsigned, int*);
    void (APIENTRY *GetVertexAttribPointerv)(unsigned, unsigned, void**);
    void (APIENTRY *DrawArrays)(unsigned, int, int);
} X;

static ZdkSwap s_swap;
static ZdkBindThread s_bindThread;
__thread int t_zdk_bound, t_zdk_worker;
static __thread unsigned t_screenFbo;     /* per-context fbo object wrapping the shared screen texture */
void (APIENTRY *s_glFlush)(void);
static void* s_getTexImage;
static void* s_getTexLevel;
static int s_dumpCount;
static FILE* s_log;
static int s_scale = 2;                  /* offscreen "screen" = 272*s x 480*s */
static int s_winW = 960, s_winH = 544;
static int s_rotation = 1;               /* 0..3 quarter turns applied when presenting */
static int s_smooth = 1;
static unsigned s_fbo, s_fboTex, s_fboDepth, s_tmpFbo, s_tmpTex;
static int s_tmpW, s_tmpH;
#define s_curFbo (zdk_state_get_vfbo())   /* framebuffer the game thinks is bound (logical, shared by all threads) */
static __thread int t_ctxIndex;         /* 0 = main context, 1.. = worker contexts */
static unsigned s_presentProg, s_presentVbo, s_presentVao;
static int s_uRot, s_uScale;
static unsigned s_orientation = 0;
static int s_hasVao;
enum { SCREEN_W = 272, SCREEN_H = 480 };

void zdk_log(const char* fmt, ...)
{
    va_list ap;
    if (!s_log) { s_log = fopen("zdk.log", "w"); if (!s_log) s_log = stderr; }
    va_start(ap, fmt); vfprintf(s_log, fmt, ap); va_end(ap);
    fputc('\n', s_log); fflush(s_log);
}

unsigned int zdk_gl_status(void)
{
    /* ZDK returns non-zero on out-of-memory; other errors are reported via glGetError by the caller. */
    return 0;
}

/* ---------------- shader registry: Tegra binary -> GLSL ES source ---------------- */
typedef struct { int set; unsigned eqRGB, srcRGB, dstRGB, eqA, srcA, dstA; } Blend;
typedef struct ShaderSrc { uint64_t hash; int len; char* src; Blend blend; char name[48]; struct ShaderSrc* next; } ShaderSrc;
static ShaderSrc* s_shaders;

static uint64_t fnv1a(const unsigned char* p, int n)
{
    uint64_t h = 1469598103934665603ull;
    for (int i = 0; i < n; i++) { h ^= p[i]; h *= 1099511628211ull; }
    return h;
}

ZDK_EXPORT void ZDKShim_RegisterShaderBlend(const void* bin, int len, unsigned eqRGB, unsigned srcRGB, unsigned dstRGB, unsigned eqA, unsigned srcA, unsigned dstA);
ZDK_EXPORT void ZDKShim_RegisterShaderSource(const void* bin, int len, const char* src)
{
    uint64_t h = fnv1a((const unsigned char*)bin, len);
    for (ShaderSrc* s = s_shaders; s; s = s->next) if (s->hash == h && s->len == len) return;
    if (getenv("ZDK_TRACE")) zdk_log("register shader %d bytes hash %016llx", len, (unsigned long long)h);
    ShaderSrc* s = (ShaderSrc*)calloc(1, sizeof *s);
    s->hash = h; s->len = len; s->src = strdup(src); s->next = s_shaders; s_shaders = s;
}

static ShaderSrc* find_entry(const void* bin, int len)
{
    uint64_t h = fnv1a((const unsigned char*)bin, len);
    for (ShaderSrc* s = s_shaders; s; s = s->next) if (s->hash == h && s->len == len) return s;
    return NULL;
}
static const char* find_source(const void* bin, int len) { ShaderSrc* e = find_entry(bin, len); return e ? e->src : NULL; }

/* Tegra fragment programs carried their own blend operation (#pragma profilepragma blendoperation / the effect's
 * blend enums); GL blend state was never used. Emulate: shader -> program -> applied on glUseProgram. */
ZDK_EXPORT void ZDKShim_RegisterShaderBlend(const void* bin, int len, unsigned eqRGB, unsigned srcRGB, unsigned dstRGB, unsigned eqA, unsigned srcA, unsigned dstA)
{
    ShaderSrc* e = find_entry(bin, len);
    if (!e) return;
    Blend b = { 1, eqRGB, srcRGB, dstRGB, eqA, srcA, dstA };
    e->blend = b;
}

#define MAX_GL_IDS 4096
static Blend s_shaderBlend[MAX_GL_IDS], s_progBlend[MAX_GL_IDS];
static const char* s_shaderNm[MAX_GL_IDS];
static char s_progNm[MAX_GL_IDS][48];
const char* zdk_program_name(unsigned prog) { return prog < MAX_GL_IDS && s_progNm[prog][0] ? s_progNm[prog] : "?"; }
ZDK_EXPORT void ZDKShim_NameShader(const void* bin, int len, const char* name)
{
    ShaderSrc* e = find_entry(bin, len);
    if (e && name) snprintf(e->name, sizeof e->name, "%s", name);
}


/* ---- GLSL ES (Tegra dialect) -> desktop GLSL 1.20 ----
 * NVIDIA's Tegra compiler accepted several non-standard constructs that PGR's shaders use:
 *   tex2D()               -> texture2D()
 *   1.0f float suffixes   -> 1.0
 *   (int)x / (float)x     -> int(x) / float(x)
 *   cross(vec4, vec4)     -> cross(vec3(..), vec3(..))
 *   vec3 v = tex2D(..)..  -> vec3 v = tex2D(..).rgb..   (implicit vec4 -> vec3 truncation)
 * plus the usual ES-only lines (#version / precision / #extension) dropped. */
typedef struct { char* p; size_t n, cap; } Buf;
static void bput(Buf* b, const char* s, size_t n)
{
    if (b->n + n + 1 > b->cap) { b->cap = (b->n + n + 1) * 2; b->p = (char*)realloc(b->p, b->cap); }
    memcpy(b->p + b->n, s, n); b->n += n; b->p[b->n] = 0;
}
static void bputs(Buf* b, const char* s) { bput(b, s, strlen(s)); }
static int is_id(char c) { return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_'; }
static int is_digit(char c) { return c >= '0' && c <= '9'; }
static char* zstrndup(const char* s, size_t n) { char* r = (char*)malloc(n + 1); memcpy(r, s, n); r[n] = 0; return r; }

/* index just past the balanced (...) starting at s[i]=='(' */
static size_t match_paren(const char* s, size_t i)
{
    int d = 0;
    for (; s[i]; i++) { if (s[i] == '(') d++; else if (s[i] == ')') { if (--d == 0) return i + 1; } }
    return i;
}

static char* pass_lines(const char* es)
{
    Buf b = {0};
    const char* p = es;
    while (*p) {
        const char* eol = strchr(p, '\n');
        size_t ll = eol ? (size_t)(eol - p + 1) : strlen(p);
        const char* q = p; while (q < p + ll && (*q == ' ' || *q == '\t')) q++;
        if (!strncmp(q, "#version", 8) || !strncmp(q, "precision ", 10) || !strncmp(q, "#extension", 10) || !strncmp(q, "#pragma", 7) || !strncmp(q, "#line", 5))
            bputs(&b, "\n");                     /* keep line numbers stable */
        else bput(&b, p, ll);
        p += ll;
    }
    if (!b.p) bputs(&b, "");
    return b.p;
}

/* float suffixes and C casts */
static char* pass_tokens(const char* s)
{
    Buf b = {0};
    size_t n = strlen(s);
    for (size_t i = 0; i < n;) {
        /* skip comments verbatim */
        if (s[i] == '/' && s[i + 1] == '/') { size_t j = i; while (j < n && s[j] != '\n') j++; bput(&b, s + i, j - i); i = j; continue; }
        if (s[i] == '/' && s[i + 1] == '*') { const char* e = strstr(s + i + 2, "*/"); size_t j = e ? (size_t)(e - s) + 2 : n; bput(&b, s + i, j - i); i = j; continue; }
        /* number literal: copy, drop trailing f/F */
        if ((is_digit(s[i]) || (s[i] == '.' && is_digit(s[i + 1]))) && (i == 0 || !is_id(s[i - 1]))) {
            size_t j = i;
            while (j < n && (is_digit(s[j]) || s[j] == '.')) j++;
            if (j < n && (s[j] == 'e' || s[j] == 'E')) { j++; if (s[j] == '+' || s[j] == '-') j++; while (j < n && is_digit(s[j])) j++; }
            bput(&b, s + i, j - i);
            if (j < n && (s[j] == 'f' || s[j] == 'F') && !is_id(s[j + 1])) j++;
            i = j; continue;
        }
        /* C-style cast: ( int|float|bool ) primary */
        if (s[i] == '(') {
            size_t j = i + 1; while (s[j] == ' ' || s[j] == '\t') j++;
            const char* types[] = { "int", "float", "bool" };
            for (int t = 0; t < 3; t++) {
                size_t tl = strlen(types[t]);
                if (!strncmp(s + j, types[t], tl) && !is_id(s[j + tl])) {
                    size_t k = j + tl; while (s[k] == ' ' || s[k] == '\t') k++;
                    if (s[k] != ')') break;
                    k++; while (s[k] == ' ' || s[k] == '\t') k++;
                    size_t e = k;
                    if (s[e] == '(') e = match_paren(s, e);
                    else {
                        while (is_id(s[e]) || s[e] == '.') {
                            while (is_id(s[e]) || s[e] == '.') e++;
                            if (s[e] == '[') { int d = 0; for (; s[e]; e++) { if (s[e] == '[') d++; else if (s[e] == ']' && --d == 0) { e++; break; } } }
                        }
                    }
                    if (e == k) break;
                    bputs(&b, types[t]); bputs(&b, "(");
                    char* inner = (char*)malloc(e - k + 1); memcpy(inner, s + k, e - k); inner[e - k] = 0;
                    char* conv = pass_tokens(inner); bputs(&b, conv); free(conv); free(inner);
                    bputs(&b, ")");
                    i = e; goto next;
                }
            }
        }
        bput(&b, s + i, 1); i++;
    next:;
    }
    if (!b.p) bputs(&b, "");
    return b.p;
}

/* cross(a, b) -> cross(vec3(a), vec3(b)); within "vec3 name = ...;" add .rgb to tex2D()/texture2D() results */
static char* pass_vectors(const char* s)
{
    Buf b = {0};
    size_t n = strlen(s);
    int inVec3Init = 0;
    for (size_t i = 0; i < n;) {
        if (!strncmp(s + i, "vec3", 4) && (i == 0 || !is_id(s[i - 1])) && !is_id(s[i + 4])) {
            size_t j = i + 4; while (s[j] == ' ' || s[j] == '\t') j++;
            if (is_id(s[j])) { size_t k = j; while (is_id(s[k])) k++; while (s[k] == ' ' || s[k] == '\t') k++; if (s[k] == '=' && s[k + 1] != '=') inVec3Init = 1; }
        }
        if (s[i] == ';') inVec3Init = 0;
        if (!strncmp(s + i, "cross", 5) && (i == 0 || !is_id(s[i - 1])) && !is_id(s[i + 5])) {
            size_t j = i + 5; while (s[j] == ' ') j++;
            if (s[j] == '(') {
                size_t e = match_paren(s, j);
                /* split top-level comma */
                int d = 0; size_t comma = 0;
                for (size_t k = j + 1; k < e - 1; k++) { if (s[k] == '(') d++; else if (s[k] == ')') d--; else if (s[k] == ',' && d == 0) { comma = k; break; } }
                if (comma) {
                    char *a = zstrndup(s + j + 1, comma - j - 1), *c = zstrndup(s + comma + 1, e - comma - 2);
                    char *ca = pass_vectors(a), *cc = pass_vectors(c);
                    bputs(&b, "cross(vec3("); bputs(&b, ca); bputs(&b, "), vec3("); bputs(&b, cc); bputs(&b, "))");
                    free(a); free(c); free(ca); free(cc);
                    i = e; continue;
                }
            }
        }
        if (inVec3Init) {
            const char* fns[] = { "texture2D", "tex2D" };
            for (int f = 0; f < 2; f++) {
                size_t fl = strlen(fns[f]);
                if (!strncmp(s + i, fns[f], fl) && (i == 0 || !is_id(s[i - 1])) && !is_id(s[i + fl])) {
                    size_t j = i + fl; while (s[j] == ' ') j++;
                    if (s[j] != '(') break;
                    size_t e = match_paren(s, j);
                    bput(&b, s + i, e - i);
                    if (s[e] != '.') bputs(&b, ".rgb");
                    i = e; goto next2;
                }
            }
        }
        bput(&b, s + i, 1); i++;
    next2:;
    }
    if (!b.p) bputs(&b, "");
    return b.p;
}

static char* convert_glsl(const char* es, int isFrag)
{
    (void)isFrag;
    char* a = pass_lines(es);
    char* t = pass_tokens(a); free(a);
    char* v = pass_vectors(t); free(t);
    const char* hdr =
        "#version 120\n"
        "#define lowp\n#define mediump\n#define highp\n#define tex2D texture2D\n";
    char* out = (char*)malloc(strlen(hdr) + strlen(v) + 1);
    strcpy(out, hdr); strcat(out, v);
    free(v);
    return out;
}

static int compile_desktop(unsigned shader, const char* es)
{
    int type = 0;
    X.GetShaderiv(shader, 0x8B4F /* GL_SHADER_TYPE */, &type);
    /* sources registered by the host are already translated to desktop GLSL */
    char* src = !strncmp(es, "#version", 8) ? strdup(es) : convert_glsl(es, type == GL_FRAGMENT_SHADER);
    const char* srcs[1] = { src };
    X.ShaderSource(shader, 1, srcs, NULL);
    X.CompileShader(shader);
    int ok = 0; X.GetShaderiv(shader, GL_COMPILE_STATUS, &ok);
    if (!ok) {
        char logbuf[4096]; int l = 0;
        X.GetShaderInfoLog(shader, sizeof logbuf, &l, logbuf);
        zdk_log("shader compile FAILED (%s):\n%s", type == GL_FRAGMENT_SHADER ? "frag" : "vert", logbuf);
        int ln = 1; const char* q = src; zdk_log("--- source ---");
        while (*q) { const char* e = strchr(q, '\n'); int l = e ? (int)(e - q) : (int)strlen(q); zdk_log("%4d| %.*s", ln++, l, q); if (!e) break; q = e + 1; }
    }
    free(src);
    return ok;
}

ZDK_EXPORT void ZDKGL_glShaderBinary(int n, void* shaders, unsigned int fmt, void* binary, int length)
{ ZDK_CTX();
    const unsigned* sh = (const unsigned*)shaders;
    ShaderSrc* ent = find_entry(binary, length);
    const char* es = ent ? ent->src : NULL;
    for (int i = 0; i < n; i++) if (sh[i] < MAX_GL_IDS) { s_shaderBlend[sh[i]] = ent ? ent->blend : (Blend){0}; s_shaderNm[sh[i]] = ent && ent->name[0] ? ent->name : NULL; }
    if (!es) { zdk_log("glShaderBinary: no registered source for %d-byte binary (fmt 0x%X) hash %016llx", length, fmt, (unsigned long long)fnv1a((const unsigned char*)binary, length)); return; }
    for (int i = 0; i < n; i++) compile_desktop(sh[i], es);
}

/* ---------------- offscreen screen ---------------- */
static void create_screen_fbo(void)
{
    if (s_fbo) { X.DeleteFramebuffers(1, &s_fbo); X.DeleteTextures(1, &s_fboTex); X.DeleteRenderbuffers(1, &s_fboDepth); }
    int w = SCREEN_W * s_scale, h = SCREEN_H * s_scale;
    X.GenTextures(1, &s_fboTex);
    X.BindTexture(GL_TEXTURE_2D, s_fboTex);
    X.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, w, h, 0, GL_RGBA, GL_UNSIGNED_BYTE, NULL);
    X.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
    X.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
    X.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
    X.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
    X.GenRenderbuffers(1, &s_fboDepth);
    X.BindRenderbuffer(GL_RENDERBUFFER, s_fboDepth);
    X.RenderbufferStorage(GL_RENDERBUFFER, GL_DEPTH24_STENCIL8, w, h);
    X.GenFramebuffers(1, &s_fbo);
    X.BindFramebuffer(GL_FRAMEBUFFER, s_fbo);
    X.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, s_fboTex, 0);
    X.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_RENDERBUFFER, s_fboDepth);
    X.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_STENCIL_ATTACHMENT, GL_RENDERBUFFER, s_fboDepth);
    X.BindTexture(GL_TEXTURE_2D, 0);
    X.BindRenderbuffer(GL_RENDERBUFFER, 0);
    zdk_log("screen fbo %dx%d (scale %d)", w, h, s_scale);
}

/* ---- virtual framebuffers ----
 * FBOs are container objects and are NOT shared between GL contexts, but PGR creates some render targets on its
 * loader thread and uses them on the main thread (the Zune had a single context). Game-visible framebuffer names are
 * virtual; each context lazily builds its own real FBO from the recorded attachments. */
#define MAX_VFBO 256
#define MAX_CTX 8
typedef struct { unsigned target, name, level; int isRb; } Attach;
typedef struct { int used; Attach color, depth, stencil; unsigned real[MAX_CTX]; unsigned version, built[MAX_CTX]; } VFbo;
static VFbo s_vfbo[MAX_VFBO];

/* ---- high-resolution 3D: PGR renders the scene into 480x272 targets; allocate those at s_scale ---- */
#define RT_W 480
#define RT_H 272
static unsigned s_scaledTex[64], s_scaledRb[64]; static int s_nScaledTex, s_nScaledRb;
static int s_rtScaleOff = -1;
static int rt_scale(void) { if (s_rtScaleOff < 0) { const char* e = getenv("ZDK_NATIVE3D"); s_rtScaleOff = e && *e == '1'; } return s_rtScaleOff ? 1 : s_scale; }
static int in_list(const unsigned* l, int n, unsigned v) { for (int i = 0; i < n; i++) if (l[i] == v) return 1; return 0; }
static void list_add(unsigned* l, int* n, unsigned v) { if (!v || in_list(l, *n, v)) return; if (*n < 64) l[(*n)++] = v; }
static void list_del(unsigned* l, int* n, unsigned v) { for (int i = 0; i < *n; i++) if (l[i] == v) { l[i] = l[--*n]; return; } }
static int vfbo_scale(unsigned v)
{
    if (!v || v >= MAX_VFBO || !s_vfbo[v].used) return 1;
    const Attach* c = &s_vfbo[v].color;
    if (c->isRb ? in_list(s_scaledRb, s_nScaledRb, c->name) : in_list(s_scaledTex, s_nScaledTex, c->name)) return rt_scale();
    return 1;
}

static Attach* vfbo_slot(VFbo* f, unsigned attachment)
{
    if (attachment == GL_DEPTH_ATTACHMENT) return &f->depth;
    if (attachment == GL_STENCIL_ATTACHMENT) return &f->stencil;
    return &f->color;
}

static void vfbo_apply(VFbo* f, const Attach* a, unsigned attachment)
{
    if (!a->name && !a->target) return;
    if (a->isRb) X.FramebufferRenderbuffer(GL_FRAMEBUFFER, attachment, GL_RENDERBUFFER, a->name);
    else X.FramebufferTexture2D(GL_FRAMEBUFFER, attachment, a->target, a->name, (int)a->level);
}

static unsigned real_fbo(unsigned fb)
{
    if (fb == 0) return t_screenFbo ? t_screenFbo : s_fbo;
    if (fb >= MAX_VFBO || !s_vfbo[fb].used) return 0;
    VFbo* f = &s_vfbo[fb];
    int c = t_ctxIndex < MAX_CTX ? t_ctxIndex : MAX_CTX - 1;
    if (!f->real[c]) X.GenFramebuffers(1, &f->real[c]);
    if (f->built[c] != f->version) {
        X.BindFramebuffer(GL_FRAMEBUFFER, f->real[c]);
        vfbo_apply(f, &f->color, GL_COLOR_ATTACHMENT0);
        vfbo_apply(f, &f->depth, GL_DEPTH_ATTACHMENT);
        vfbo_apply(f, &f->stencil, GL_STENCIL_ATTACHMENT);
        f->built[c] = f->version;
        if (f->color.name) {
            unsigned (APIENTRY *chk)(unsigned) = (unsigned (APIENTRY *)(unsigned))g_gl.glCheckFramebufferStatus;
            unsigned st = chk(GL_FRAMEBUFFER);
            if (st != 0x8CD5) zdk_log("framebuffer %u (ctx %d) incomplete: 0x%X", fb, c, st);
        }
    }
    return f->real[c];
}

ZDK_EXPORT void ZDKGL_glGenFramebuffers(int n, void* ids)
{
    ZDK_CTX();
    unsigned* out = (unsigned*)ids;
    static unsigned next = 1;
    for (int i = 0; i < n; i++) {
        unsigned v = 0;
        for (unsigned k = 0; k < MAX_VFBO && !v; k++) { unsigned id = (next + k) % MAX_VFBO; if (id && !s_vfbo[id].used) v = id; }
        if (!v) { zdk_log("out of virtual framebuffers"); out[i] = 0; continue; }
        memset(&s_vfbo[v], 0, sizeof s_vfbo[v]);
        s_vfbo[v].used = 1; s_vfbo[v].version = 1;
        next = v + 1; out[i] = v;
    }
}

ZDK_EXPORT void ZDKGL_glDeleteFramebuffers(int n, void* ids)
{
    ZDK_CTX();
    const unsigned* in = (const unsigned*)ids;
    int c = t_ctxIndex < MAX_CTX ? t_ctxIndex : MAX_CTX - 1;
    for (int i = 0; i < n; i++) {
        unsigned v = in[i];
        if (!v || v >= MAX_VFBO || !s_vfbo[v].used) continue;
        if (s_vfbo[v].real[c]) X.DeleteFramebuffers(1, &s_vfbo[v].real[c]);   /* other contexts' copies are leaked (rare) */
        if (s_curFbo == v) { zdk_state_vfbo(0); X.BindFramebuffer(GL_FRAMEBUFFER, real_fbo(0)); }
        s_vfbo[v].used = 0;
    }
}

ZDK_EXPORT unsigned ZDKGL_glIsFramebuffer(unsigned v) { return v && v < MAX_VFBO && s_vfbo[v].used; }

ZDK_EXPORT void ZDKGL_glFramebufferTexture2D(unsigned target, unsigned attachment, unsigned textarget, unsigned tex, int level)
{
    ZDK_CTX();
    if (s_curFbo && s_curFbo < MAX_VFBO) {
        VFbo* f = &s_vfbo[s_curFbo];
        Attach a = { textarget, tex, (unsigned)level, 0 };
        *vfbo_slot(f, attachment) = a; f->version++;
        f->built[t_ctxIndex < MAX_CTX ? t_ctxIndex : MAX_CTX - 1] = f->version;
    }
    X.FramebufferTexture2D(target, attachment, textarget, tex, level);
}

ZDK_EXPORT void ZDKGL_glFramebufferRenderbuffer(unsigned target, unsigned attachment, unsigned rbtarget, unsigned rb)
{
    ZDK_CTX();
    if (s_curFbo && s_curFbo < MAX_VFBO) {
        VFbo* f = &s_vfbo[s_curFbo];
        Attach a = { rbtarget, rb, 0, 1 };
        *vfbo_slot(f, attachment) = a; f->version++;
        f->built[t_ctxIndex < MAX_CTX ? t_ctxIndex : MAX_CTX - 1] = f->version;
    }
    X.FramebufferRenderbuffer(target, attachment, rbtarget, rb);
}

void zdk_bind_thread(void)
{
    t_zdk_bound = 1;
    int slot = s_bindThread ? s_bindThread() : 0;
    if (slot <= 0) { zdk_log("GL call from a thread with no context available"); return; }
    t_zdk_worker = 1;
    t_ctxIndex = slot < MAX_CTX ? slot : MAX_CTX - 1;   /* same GL context -> same per-context caches */
    static unsigned s_ctxScreenFbo[MAX_CTX];
    if (s_ctxScreenFbo[t_ctxIndex]) { t_screenFbo = s_ctxScreenFbo[t_ctxIndex]; zdk_log("worker thread reuses shared GL context %d", slot); return; }
    /* FBOs are per-context: wrap the shared screen texture/depth in this context too */
    X.GenFramebuffers(1, &t_screenFbo);
    s_ctxScreenFbo[t_ctxIndex] = t_screenFbo;
    X.BindFramebuffer(GL_FRAMEBUFFER, t_screenFbo);
    X.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, s_fboTex, 0);
    X.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_RENDERBUFFER, s_fboDepth);
    X.FramebufferRenderbuffer(GL_FRAMEBUFFER, GL_STENCIL_ATTACHMENT, GL_RENDERBUFFER, s_fboDepth);
    X.Enable(GL_VERTEX_PROGRAM_POINT_SIZE);
    X.Enable(GL_POINT_SPRITE);
    zdk_log("worker thread got a shared GL context");
}

/* The thread is ending and hands its context back: finish its GL work so the next owner sees it. */
ZDK_EXPORT void ZDKShim_ThreadDone(void) { if (t_zdk_bound && t_zdk_worker) { if (s_glFlush) s_glFlush(); t_zdk_bound = 0; t_zdk_worker = 0; } }

void zdk_worker_flush(void) { if (s_glFlush) s_glFlush(); }

static const char* k_presentVS =
    "#version 120\n"
    "attribute vec2 a_pos;\n"
    "uniform vec4 u_rot;\n"      /* 2x2 rotation applied to uv-space */
    "uniform vec2 u_scale;\n"
    "varying vec2 v_uv;\n"
    "void main(){\n"
    "  vec2 c = a_pos;\n"
    "  vec2 r = vec2(dot(u_rot.xy, c), dot(u_rot.zw, c));\n"
    "  v_uv = r * 0.5 + 0.5;\n"
    "  gl_Position = vec4(a_pos * u_scale, 0.0, 1.0);\n"
    "}\n";
static const char* k_presentFS =
    "#version 120\n"
    "uniform sampler2D u_tex;\n"
    "varying vec2 v_uv;\n"
    "void main(){ gl_FragColor = vec4(texture2D(u_tex, v_uv).rgb, 1.0); }\n";

static unsigned mk_shader(unsigned type, const char* src)
{
    unsigned s = X.CreateShader(type);
    X.ShaderSource(s, 1, &src, NULL); X.CompileShader(s);
    int ok = 0; X.GetShaderiv(s, GL_COMPILE_STATUS, &ok);
    if (!ok) { char b[2048]; int l; X.GetShaderInfoLog(s, sizeof b, &l, b); zdk_log("present shader: %s", b); }
    return s;
}

static void create_present(void)
{
    s_presentProg = X.CreateProgram();
    X.AttachShader(s_presentProg, mk_shader(GL_VERTEX_SHADER, k_presentVS));
    X.AttachShader(s_presentProg, mk_shader(GL_FRAGMENT_SHADER, k_presentFS));
    X.BindAttribLocation(s_presentProg, 0, "a_pos");
    X.LinkProgram(s_presentProg);
    s_uRot = X.GetUniformLocation(s_presentProg, "u_rot");
    s_uScale = X.GetUniformLocation(s_presentProg, "u_scale");
    static const float quad[8] = { -1, -1, 1, -1, -1, 1, 1, 1 };
    if (s_hasVao) { X.GenVertexArrays(1, &s_presentVao); X.BindVertexArray(s_presentVao); }
    X.GenBuffers(1, &s_presentVbo);
    X.BindBuffer(GL_ARRAY_BUFFER, s_presentVbo);
    X.BufferData(GL_ARRAY_BUFFER, sizeof quad, quad, 0x88E4 /* STATIC_DRAW */);
    if (s_hasVao) {
        X.EnableVertexAttribArray(0);
        X.VertexAttribPointer(0, 2, GL_FLOAT, 0, 0, 0);
        X.BindVertexArray(0);
    }
    X.BindBuffer(GL_ARRAY_BUFFER, 0);
}

static int s_cursorOn; static float s_cursorX, s_cursorY;   /* raw portrait screen coords (272x480, top-left) */
static unsigned s_cursorProg, s_cursorVbo;
static int s_cuSize;
ZDK_EXPORT void ZDKShim_SetCursor(int visible, float x, float y) { s_cursorOn = visible; s_cursorX = x; s_cursorY = y; }
static const char* k_cursorVS = "#version 120\nattribute vec2 a_pos;\nuniform float u_size;\nvoid main(){ gl_Position = vec4(a_pos, 0.0, 1.0); gl_PointSize = u_size; }\n";
static const char* k_cursorFS = "#version 120\nvoid main(){ vec2 d = gl_PointCoord * 2.0 - 1.0; float r = length(d);\n"
    " if (r > 1.0) discard;\n float ring = smoothstep(0.55, 0.65, r) * (1.0 - smoothstep(0.85, 1.0, r));\n"
    " float dot_ = 1.0 - smoothstep(0.15, 0.25, r);\n float edge = smoothstep(0.65, 0.72, r) * (1.0 - smoothstep(0.78, 0.85, r));\n"
    " vec3 c = mix(vec3(1.0, 0.85, 0.1), vec3(0.0), edge);\n gl_FragColor = vec4(c, max(ring, dot_) * 0.95); }\n";
static void draw_cursor(void)
{
    if (!s_cursorOn) return;
    if (!s_cursorProg) {
        s_cursorProg = X.CreateProgram();
        X.AttachShader(s_cursorProg, mk_shader(GL_VERTEX_SHADER, k_cursorVS));
        X.AttachShader(s_cursorProg, mk_shader(GL_FRAGMENT_SHADER, k_cursorFS));
        X.BindAttribLocation(s_cursorProg, 0, "a_pos");
        X.LinkProgram(s_cursorProg);
        s_cuSize = X.GetUniformLocation(s_cursorProg, "u_size");
        X.GenBuffers(1, &s_cursorVbo);
    }
    float pos[2] = { s_cursorX / SCREEN_W * 2.0f - 1.0f, 1.0f - s_cursorY / SCREEN_H * 2.0f };
    X.BindFramebuffer(GL_FRAMEBUFFER, s_fbo);
    X.Viewport(0, 0, SCREEN_W * s_scale, SCREEN_H * s_scale);
    X.UseProgram(s_cursorProg);
    void (APIENTRY *u1f)(int, float) = (void (APIENTRY *)(int, float))g_gl.glUniform1f; u1f(s_cuSize, 22.0f * s_scale);
    int bs[4], be[2];
    X.GetIntegerv(0x80C9, &bs[0]); X.GetIntegerv(0x80C8, &bs[1]); X.GetIntegerv(0x80CB, &bs[2]); X.GetIntegerv(0x80CA, &bs[3]);
    X.GetIntegerv(0x8009, &be[0]); X.GetIntegerv(0x883D, &be[1]);
    X.Enable(GL_BLEND);
    ((void (APIENTRY *)(unsigned, unsigned))g_gl.glBlendEquationSeparate)(0x8006, 0x8006);
    ((void (APIENTRY *)(unsigned, unsigned, unsigned, unsigned))g_gl.glBlendFuncSeparate)(0x302, 0x303, 1, 0x303);
    if (s_hasVao) X.BindVertexArray(s_presentVao);   /* reuse a private VAO so the game's attrib state is untouched */
    X.BindBuffer(GL_ARRAY_BUFFER, s_cursorVbo);
    X.BufferData(GL_ARRAY_BUFFER, sizeof pos, pos, 0x88E8 /* DYNAMIC_DRAW */);
    X.VertexAttribPointer(0, 2, GL_FLOAT, 0, 0, 0);
    X.EnableVertexAttribArray(0);
    X.DrawArrays(0 /* POINTS */, 0, 1);
    /* restore the private VAO's quad binding */
    X.BindBuffer(GL_ARRAY_BUFFER, s_presentVbo);
    X.VertexAttribPointer(0, 2, GL_FLOAT, 0, 0, 0);
    if (s_hasVao) X.BindVertexArray(0);
    ((void (APIENTRY *)(unsigned, unsigned))g_gl.glBlendEquationSeparate)(be[0], be[1]);
    ((void (APIENTRY *)(unsigned, unsigned, unsigned, unsigned))g_gl.glBlendFuncSeparate)(bs[0], bs[1], bs[2], bs[3]);
    X.Disable(GL_BLEND);
}

static void present(void)
{
    /* save the state we touch */
    int prog, abuf, atex, tex0, vp[4], fb; unsigned char cm[4], dm;
    unsigned char en[5]; static const unsigned caps[5] = { GL_DEPTH_TEST, GL_BLEND, GL_CULL_FACE, GL_SCISSOR_TEST, GL_STENCIL_TEST };
    X.GetIntegerv(GL_CURRENT_PROGRAM, &prog);
    X.GetIntegerv(GL_ARRAY_BUFFER_BINDING, &abuf);
    X.GetIntegerv(GL_ACTIVE_TEXTURE, &atex);
    X.ActiveTexture(GL_TEXTURE0);
    X.GetIntegerv(GL_TEXTURE_BINDING_2D, &tex0);
    X.GetIntegerv(GL_VIEWPORT, vp);
    X.GetIntegerv(GL_FRAMEBUFFER_BINDING, &fb);
    X.GetBooleanv(GL_COLOR_WRITEMASK, cm);
    X.GetBooleanv(GL_DEPTH_WRITEMASK, &dm);
    for (int i = 0; i < 5; i++) { en[i] = X.IsEnabled(caps[i]); X.Disable(caps[i]); }

    draw_cursor();
    X.BindFramebuffer(GL_FRAMEBUFFER, 0);
    X.Viewport(0, 0, s_winW, s_winH);
    X.ColorMask(1, 1, 1, 1);
    X.ClearColor(0, 0, 0, 1);
    X.Clear(GL_COLOR_BUFFER_BIT);

    /* letterbox: rotated image aspect */
    float imgW = (s_rotation & 1) ? SCREEN_H : SCREEN_W;
    float imgH = (s_rotation & 1) ? SCREEN_W : SCREEN_H;
    float sx = 1, sy = 1;
    float wa = (float)s_winW / s_winH, ia = imgW / imgH;
    if (wa > ia) sx = ia / wa; else sy = wa / ia;

    /* uv rotation: quarter turns counter-clockwise */
    static const float rots[4][4] = { {1,0, 0,1}, {0,-1, 1,0}, {-1,0, 0,-1}, {0,1, -1,0} };
    const float* r = rots[s_rotation & 3];

    X.UseProgram(s_presentProg);
    X.Uniform4f(s_uRot, r[0], r[1], r[2], r[3]);
    { void (APIENTRY *u2f)(int, float, float) = (void (APIENTRY *)(int, float, float))g_gl.glUniform2f; u2f(s_uScale, sx, sy); }
    X.BindTexture(GL_TEXTURE_2D, s_fboTex);
    X.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, s_smooth ? GL_LINEAR : GL_NEAREST);
    X.TexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, s_smooth ? GL_LINEAR : GL_NEAREST);
    if (s_hasVao) {
        X.BindVertexArray(s_presentVao);
        X.DrawArrays(GL_TRIANGLE_STRIP, 0, 4);
        X.BindVertexArray(0);
    } else {
        /* no VAOs: save attrib 0 */
        int en0, sz, ty, nm, st, bb; void* ptr;
        X.GetVertexAttribiv(0, 0x8622, &en0); X.GetVertexAttribiv(0, 0x8623, &sz); X.GetVertexAttribiv(0, 0x8625, &ty);
        X.GetVertexAttribiv(0, 0x886A, &nm); X.GetVertexAttribiv(0, 0x8624, &st); X.GetVertexAttribiv(0, 0x889F, &bb);
        X.GetVertexAttribPointerv(0, 0x8645, &ptr);
        X.BindBuffer(GL_ARRAY_BUFFER, s_presentVbo);
        X.EnableVertexAttribArray(0);
        X.VertexAttribPointer(0, 2, GL_FLOAT, 0, 0, 0);
        X.DrawArrays(GL_TRIANGLE_STRIP, 0, 4);
        X.BindBuffer(GL_ARRAY_BUFFER, bb);
        X.VertexAttribPointer(0, sz, ty, (unsigned char)nm, st, ptr);
        if (!en0) X.DisableVertexAttribArray(0);
    }

    if (s_swap) s_swap();

    /* restore */
    X.BindFramebuffer(GL_FRAMEBUFFER, fb);
    X.Viewport(vp[0], vp[1], vp[2], vp[3]);
    X.BindTexture(GL_TEXTURE_2D, tex0);
    X.ActiveTexture(atex);
    X.BindBuffer(GL_ARRAY_BUFFER, abuf);
    X.UseProgram(prog);
    X.ColorMask(cm[0], cm[1], cm[2], cm[3]);
    X.DepthMask(dm);
    for (int i = 0; i < 5; i++) if (en[i]) X.Enable(caps[i]);
}

/* ---------------- host API ---------------- */
#define LOAD(field, name) X.field = (void*)gp(name)

ZDK_EXPORT int ZDKShim_Init(ZdkGetProc gp, ZdkSwap swap, int scale, int winW, int winH)
{
    t_zdk_bound = 1;
    g_zdk_trace = getenv("ZDK_TRACE") != NULL;
    s_swap = swap; s_scale = scale < 1 ? 1 : scale; s_winW = winW; s_winH = winH;
#define X(n) g_gl.n = gp(#n);
    ZDK_GL_NAMES
#undef X
    LOAD(ShaderSource, "glShaderSource"); LOAD(CompileShader, "glCompileShader");
    LOAD(GetShaderiv, "glGetShaderiv"); LOAD(GetShaderInfoLog, "glGetShaderInfoLog");
    LOAD(GetProgramiv, "glGetProgramiv"); LOAD(GetProgramInfoLog, "glGetProgramInfoLog");
    LOAD(BlitFramebuffer, "glBlitFramebuffer");
    LOAD(GenVertexArrays, "glGenVertexArrays"); LOAD(BindVertexArray, "glBindVertexArray");
    LOAD(ClearDepth, "glClearDepth"); LOAD(DepthRange, "glDepthRange");
    LOAD(ClearDepthf, "glClearDepthf"); LOAD(DepthRangef, "glDepthRangef");
    LOAD(GetString, "glGetString"); LOAD(GetIntegerv, "glGetIntegerv"); LOAD(GetFloatv, "glGetFloatv");
    LOAD(GetBooleanv, "glGetBooleanv"); LOAD(VertexAttribPointer, "glVertexAttribPointer");
    LOAD(BindFramebuffer, "glBindFramebuffer"); LOAD(Viewport, "glViewport"); LOAD(Scissor, "glScissor");
    LOAD(GetShaderPrecisionFormat, "glGetShaderPrecisionFormat"); LOAD(ReadPixels, "glReadPixels");
    LOAD(CopyTexImage2D, "glCopyTexImage2D"); LOAD(CopyTexSubImage2D, "glCopyTexSubImage2D");
    LOAD(Enable, "glEnable"); LOAD(Disable, "glDisable"); LOAD(IsEnabled, "glIsEnabled"); LOAD(GetError, "glGetError");
    LOAD(ColorMask, "glColorMask"); LOAD(DepthMask, "glDepthMask"); LOAD(ClearColor, "glClearColor"); LOAD(Clear, "glClear");
    LOAD(GenFramebuffers, "glGenFramebuffers"); LOAD(DeleteFramebuffers, "glDeleteFramebuffers");
    LOAD(GenRenderbuffers, "glGenRenderbuffers"); LOAD(DeleteRenderbuffers, "glDeleteRenderbuffers");
    LOAD(BindRenderbuffer, "glBindRenderbuffer"); LOAD(RenderbufferStorage, "glRenderbufferStorage");
    LOAD(FramebufferRenderbuffer, "glFramebufferRenderbuffer"); LOAD(FramebufferTexture2D, "glFramebufferTexture2D");
    LOAD(GenTextures, "glGenTextures"); LOAD(DeleteTextures, "glDeleteTextures"); LOAD(BindTexture, "glBindTexture");
    LOAD(ActiveTexture, "glActiveTexture"); LOAD(TexImage2D, "glTexImage2D"); LOAD(TexParameteri, "glTexParameteri");
    LOAD(CreateShader, "glCreateShader"); LOAD(CreateProgram, "glCreateProgram"); LOAD(AttachShader, "glAttachShader");
    LOAD(BindAttribLocation, "glBindAttribLocation"); LOAD(LinkProgram, "glLinkProgram"); LOAD(UseProgram, "glUseProgram");
    LOAD(GetUniformLocation, "glGetUniformLocation"); LOAD(Uniform1i, "glUniform1i"); LOAD(Uniform4f, "glUniform4f");
    LOAD(GenBuffers, "glGenBuffers"); LOAD(BindBuffer, "glBindBuffer"); LOAD(BufferData, "glBufferData");
    LOAD(EnableVertexAttribArray, "glEnableVertexAttribArray"); LOAD(DisableVertexAttribArray, "glDisableVertexAttribArray");
    LOAD(GetVertexAttribiv, "glGetVertexAttribiv"); LOAD(GetVertexAttribPointerv, "glGetVertexAttribPointerv");
    LOAD(DrawArrays, "glDrawArrays");
    s_glFlush = (void (APIENTRY *)(void))gp("glFinish");   /* cross-context visibility needs completion, not just a flush */
    s_getTexImage = gp("glGetTexImage");
    s_getTexLevel = gp("glGetTexLevelParameteriv");
    { extern void* g_getBufSub; g_getBufSub = gp("glGetBufferSubData"); }
    if (!X.ShaderSource || !X.GenFramebuffers || !X.BindFramebuffer) { zdk_log("required GL 2.0 + FBO entry points missing"); return 0; }
    s_hasVao = X.GenVertexArrays && X.BindVertexArray;
    zdk_state_init(gp);
    zdk_log("GL: %s | %s | GLSL %s", X.GetString(GL_RENDERER), X.GetString(GL_VERSION), X.GetString(GL_SHADING_LANGUAGE_VERSION));
    X.Enable(GL_VERTEX_PROGRAM_POINT_SIZE);
    X.Enable(GL_POINT_SPRITE);   /* GLES point sprites are always on */
    X.GetError();
    create_present();
    create_screen_fbo();
    X.BindFramebuffer(GL_FRAMEBUFFER, s_fbo);
    X.Viewport(0, 0, SCREEN_W * s_scale, SCREEN_H * s_scale);
    return 1;
}

ZDK_EXPORT void ZDKShim_SetWindowSize(int w, int h) { s_winW = w; s_winH = h; }
ZDK_EXPORT void ZDKShim_SetBindThread(ZdkBindThread cb) { s_bindThread = cb; }
ZDK_EXPORT void ZDKShim_SetRotation(int quarterTurns) { s_rotation = quarterTurns & 3; }
ZDK_EXPORT void ZDKShim_SetSmooth(int smooth) { s_smooth = smooth; }
ZDK_EXPORT unsigned ZDKShim_GetOrientation(void) { return s_orientation; }
ZDK_EXPORT void ZDKShim_SetScale(int scale)
{
    if (scale < 1) scale = 1;
    if (scale == s_scale) return;
    s_scale = scale; create_screen_fbo();
    X.BindFramebuffer(GL_FRAMEBUFFER, real_fbo(s_curFbo));
}
ZDK_EXPORT void ZDKShim_Present(void) { present(); }

/* ---------------- debug: dump the bound 2D texture (level 0) to a PAM file ---------------- */
ZDK_EXPORT void ZDKShim_DumpBoundTexture(const char* path, int w, int h)
{
    void (APIENTRY *getTexImage)(unsigned, int, unsigned, unsigned, void*) = (void (APIENTRY *)(unsigned, int, unsigned, unsigned, void*))s_getTexImage;
    if (!getTexImage) return;
    unsigned char* px = (unsigned char*)malloc((size_t)w * h * 4);
    getTexImage(GL_TEXTURE_2D, 0, GL_RGBA, GL_UNSIGNED_BYTE, px);
    FILE* f = fopen(path, "wb");
    if (f) { fprintf(f, "P7\nWIDTH %d\nHEIGHT %d\nDEPTH 4\nMAXVAL 255\nTUPLTYPE RGB_ALPHA\nENDHDR\n", w, h); fwrite(px, 1, (size_t)w * h * 4, f); fclose(f); }
    free(px);
}

void zdk_dump_tex(int w, int h, unsigned fmt)
{
    char p[256]; snprintf(p, sizeof p, "/tmp/tex_%02d_%dx%d_%x.pam", s_dumpCount++, w, h, fmt);
    ZDKShim_DumpBoundTexture(p, w, h);
}

/* ---------------- F12 capture: render targets + screen to BMP, fbo status, next-frame draw trace ---------------- */
static int s_captureReq, s_captureNo;
void zdk_trace_next_frame(void);
static void write_bmp(const char* path, const unsigned char* rgba, int w, int h)
{
    FILE* f = fopen(path, "wb"); if (!f) return;
    int row = w * 3, pad = (4 - row % 4) % 4, size = 54 + (row + pad) * h;
    unsigned char hdr[54] = { 'B','M' };
    #define P32(o, v) do { hdr[o] = (unsigned char)(v); hdr[o+1] = (unsigned char)((v) >> 8); hdr[o+2] = (unsigned char)((v) >> 16); hdr[o+3] = (unsigned char)((v) >> 24); } while (0)
    P32(2, size); P32(10, 54); P32(14, 40); P32(18, w); P32(22, h); hdr[26] = 1; hdr[28] = 24;
    fwrite(hdr, 1, 54, f);
    unsigned char z[3] = {0};
    for (int y = 0; y < h; y++) {           /* GL rows are bottom-up, same as BMP */
        for (int x = 0; x < w; x++) { const unsigned char* p = rgba + ((size_t)y * w + x) * 4; unsigned char bgr[3] = { p[2], p[1], p[0] }; fwrite(bgr, 1, 3, f); }
        fwrite(z, 1, pad, f);
    }
    fclose(f);
}
static void dump_texture(unsigned tex, const char* label)
{
    void (APIENTRY *getLvl)(unsigned, int, unsigned, int*) = (void*)g_gl.glGetError ? (void (APIENTRY *)(unsigned, int, unsigned, int*))s_getTexLevel : 0;
    if (!tex || !getLvl || !s_getTexImage) return;
    int prev = 0; X.GetIntegerv(GL_TEXTURE_BINDING_2D, &prev);
    X.BindTexture(GL_TEXTURE_2D, tex);
    int w = 0, h = 0, fmt = 0; getLvl(GL_TEXTURE_2D, 0, 0x1000, &w); getLvl(GL_TEXTURE_2D, 0, 0x1001, &h); getLvl(GL_TEXTURE_2D, 0, 0x1003, &fmt);
    zdk_log("capture: %s tex %u %dx%d internal 0x%X", label, tex, w, h, fmt);
    if (w > 0 && h > 0 && w <= 4096 && h <= 4096) {
        unsigned char* px = (unsigned char*)malloc((size_t)w * h * 4);
        ((void (APIENTRY *)(unsigned, int, unsigned, unsigned, void*))s_getTexImage)(GL_TEXTURE_2D, 0, GL_RGBA, GL_UNSIGNED_BYTE, px);
        char path[256]; snprintf(path, sizeof path, "captures/cap%02d_%s_tex%u.bmp", s_captureNo, label, tex);
        write_bmp(path, px, w, h);
        free(px);
    }
    X.BindTexture(GL_TEXTURE_2D, prev);
}
ZDK_EXPORT void ZDKShim_RequestCapture(void) { s_captureReq = 1; }

/* ---- F8 shader sweep: one 3D-target snapshot per hidden program, targets pre-cleared to magenta ---- */
int zdk_state_seen_count(void); unsigned zdk_state_seen(int i); void zdk_state_set_hide(unsigned p);
const char* zdk_program_name(unsigned prog);
static int s_sweep, s_sweepN; static unsigned s_sweepList[256];
ZDK_EXPORT void ZDKShim_RequestSweep(void) { if (!s_sweep) s_sweep = 1; }
static int tex_width(unsigned tex)
{
    void (APIENTRY *getLvl)(unsigned, int, unsigned, int*) = (void (APIENTRY *)(unsigned, int, unsigned, int*))s_getTexLevel;
    if (!tex || !getLvl) return 0;
    int prev = 0, w = 0; X.GetIntegerv(GL_TEXTURE_BINDING_2D, &prev);
    X.BindTexture(GL_TEXTURE_2D, tex); getLvl(GL_TEXTURE_2D, 0, 0x1000, &w); X.BindTexture(GL_TEXTURE_2D, prev);
    return w;
}
static int is_scene_target(unsigned v) { VFbo* f = &s_vfbo[v]; return f->used && !f->color.isRb && f->color.name && tex_width(f->color.name) >= 480; }
static void sweep_clear(void)
{
    int prevfb = 0; X.GetIntegerv(GL_FRAMEBUFFER_BINDING, &prevfb);
    float cc[4]; ((void (APIENTRY *)(unsigned, float*))g_gl.glGetFloatv)(0x0C22, cc);
    X.Disable(0x0C11 /* SCISSOR_TEST */); X.ColorMask(1, 1, 1, 1); X.ClearColor(1, 0, 1, 1);
    for (unsigned v = 1; v < MAX_VFBO; v++)
        if (is_scene_target(v) && s_vfbo[v].real[0]) { X.BindFramebuffer(GL_FRAMEBUFFER, s_vfbo[v].real[0]); X.Clear(GL_COLOR_BUFFER_BIT); }
    X.ClearColor(cc[0], cc[1], cc[2], cc[3]);
    X.BindFramebuffer(GL_FRAMEBUFFER, prevfb);
    g_epoch++;   /* replay tracked state (masks, scissor, bindings) on next call */
}
static void sweep_step(void)
{
    char lbl[96];
    if (s_sweep == 1) {
#ifdef _WIN32
        _mkdir("captures");
#else
        mkdir("captures", 0755);
#endif
        s_captureNo++;
        s_sweepN = zdk_state_seen_count(); if (s_sweepN > 256) s_sweepN = 256;
        for (int i = 0; i < s_sweepN; i++) s_sweepList[i] = zdk_state_seen(i);
        zdk_log("=== F8 sweep (capture %d): %d programs ===", s_captureNo, s_sweepN);
        zdk_state_set_hide(0); sweep_clear(); s_sweep = 2; return;
    }
    int k = s_sweep - 2;   /* frame just drawn had program k-1 hidden (k == 0: none) */
    unsigned hid = k == 0 ? 0 : s_sweepList[k - 1];
    for (unsigned v = 1; v < MAX_VFBO; v++) {
        if (!is_scene_target(v)) continue;
        if (k == 0) snprintf(lbl, sizeof lbl, "sweep00_all_fbo%u", v);
        else snprintf(lbl, sizeof lbl, "sweep%02d_no-%s_fbo%u", k, zdk_program_name(hid), v);
        dump_texture(s_vfbo[v].color.name, lbl);
    }
    if (k < s_sweepN) { zdk_state_set_hide(s_sweepList[k]); zdk_log("sweep %02d: hiding program %u (%s)", k + 1, s_sweepList[k], zdk_program_name(s_sweepList[k])); sweep_clear(); s_sweep++; }
    else { zdk_state_set_hide(0); s_sweep = 0; zdk_log("=== F8 sweep done ==="); }
}
static void do_capture(void)
{
#ifdef _WIN32
    _mkdir("captures");
#else
    mkdir("captures", 0755);
#endif
    s_captureNo++;
    zdk_log("=== capture %d (frame) ===", s_captureNo);
    char lbl[32];
    for (unsigned v = 1; v < MAX_VFBO; v++) {
        if (!s_vfbo[v].used) continue;
        VFbo* f = &s_vfbo[v];
        zdk_log("capture: vfbo %u color=%s%u depth=%s%u real[main]=%u", v, f->color.isRb ? "rb" : "tex", f->color.name, f->depth.isRb ? "rb" : "tex", f->depth.name, f->real[0]);
        if (f->real[0]) {
            int prevfb = 0; X.GetIntegerv(GL_FRAMEBUFFER_BINDING, &prevfb);
            X.BindFramebuffer(GL_FRAMEBUFFER, f->real[0]);
            unsigned st = ((unsigned (APIENTRY *)(unsigned))g_gl.glCheckFramebufferStatus)(GL_FRAMEBUFFER);
            zdk_log("capture: vfbo %u status 0x%X%s", v, st, st == 0x8CD5 ? " (complete)" : " (INCOMPLETE)");
            X.BindFramebuffer(GL_FRAMEBUFFER, prevfb);
        }
        if (!f->color.isRb && f->color.name) { snprintf(lbl, sizeof lbl, "fbo%u", v); dump_texture(f->color.name, lbl); }
    }
    dump_texture(s_fboTex, "screen");
    zdk_trace_next_frame();
}

/* ---------------- GL specials ---------------- */
ZDK_EXPORT void ZDKGL_glBindFramebuffer(unsigned target, unsigned fb)
{ if (g_zdk_trace) zdk_log("bindfb %u %u worker=%d", target, fb, t_zdk_worker); ZDK_CTX();
    zdk_state_vfbo(fb);
    X.BindFramebuffer(target, real_fbo(fb));
}

ZDK_EXPORT void ZDKGL_glViewport(int x, int y, int w, int h)
{ if (g_zdk_trace) zdk_log("viewport %d,%d %dx%d cur=%u", x, y, w, h, s_curFbo); ZDK_CTX();
    zdk_state_viewport(x, y, w, h);
    zdk_set_viewport_raw(x, y, w, h);
}
void zdk_set_viewport_raw(int x, int y, int w, int h)
{
    int k = s_curFbo == 0 ? s_scale : vfbo_scale(s_curFbo);
    if (k != 1) { x *= k; y *= k; w *= k; h *= k; }
    X.Viewport(x, y, w, h);
}
void zdk_set_scissor_raw(int x, int y, int w, int h)
{
    int k = s_curFbo == 0 ? s_scale : vfbo_scale(s_curFbo);
    if (k != 1) { x *= k; y *= k; w *= k; h *= k; }
    X.Scissor(x, y, w, h);
}
void zdk_virtual_bind_fbo(unsigned v) { X.BindFramebuffer(GL_FRAMEBUFFER, real_fbo(v)); }
void zdk_apply_program_blend(unsigned prog);

ZDK_EXPORT void ZDKGL_glScissor(int x, int y, int w, int h)
{ ZDK_CTX();
    zdk_state_scissor(x, y, w, h);
    zdk_set_scissor_raw(x, y, w, h);
}

/* reading from the scaled screen: downsample the region into a 1x temp fbo first */
static void bind_screen_readback(int x, int y, int w, int h);
static int cur_read_scale(void) { return s_curFbo == 0 ? s_scale : vfbo_scale(s_curFbo); }
static void bind_screen_readback(int x, int y, int w, int h)
{
    int k = cur_read_scale(); unsigned src = real_fbo(s_curFbo);
    if (!s_tmpFbo || s_tmpW < w || s_tmpH < h) {
        if (s_tmpFbo) { X.DeleteFramebuffers(1, &s_tmpFbo); X.DeleteTextures(1, &s_tmpTex); }
        s_tmpW = w > SCREEN_W ? w : SCREEN_W; s_tmpH = h > SCREEN_H ? h : SCREEN_H;
        X.GenTextures(1, &s_tmpTex); X.BindTexture(GL_TEXTURE_2D, s_tmpTex);
        X.TexImage2D(GL_TEXTURE_2D, 0, GL_RGBA, s_tmpW, s_tmpH, 0, GL_RGBA, GL_UNSIGNED_BYTE, NULL);
        X.GenFramebuffers(1, &s_tmpFbo); X.BindFramebuffer(GL_FRAMEBUFFER, s_tmpFbo);
        X.FramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, s_tmpTex, 0);
    }
    X.BindFramebuffer(GL_READ_FRAMEBUFFER, src);
    X.BindFramebuffer(GL_DRAW_FRAMEBUFFER, s_tmpFbo);
    X.BlitFramebuffer(x * k, y * k, (x + w) * k, (y + h) * k, x, y, x + w, y + h, GL_COLOR_BUFFER_BIT, GL_LINEAR);
    X.BindFramebuffer(GL_FRAMEBUFFER, s_tmpFbo);
}

ZDK_EXPORT void ZDKGL_glReadPixels(int x, int y, int w, int h, unsigned fmt, unsigned type, void* px)
{ if (g_zdk_trace) zdk_log("readpixels %d,%d %dx%d cur=%u", x, y, w, h, s_curFbo); ZDK_CTX();
    if (cur_read_scale() != 1) { unsigned _back = real_fbo(s_curFbo);
        bind_screen_readback(x, y, w, h);
        X.ReadPixels(x, y, w, h, fmt, type, px);
        X.BindFramebuffer(GL_FRAMEBUFFER, _back);
    } else X.ReadPixels(x, y, w, h, fmt, type, px);
}

ZDK_EXPORT void ZDKGL_glCopyTexImage2D(unsigned t, int lvl, unsigned ifmt, int x, int y, int w, int h, int border)
{ if (ifmt == 0x80E1) ifmt = 0x8058; if (g_zdk_trace) zdk_log("copyteximage lvl=%d fmt=%x %d,%d %dx%d cur=%u", lvl, ifmt, x, y, w, h, s_curFbo); ZDK_CTX();
    if (cur_read_scale() != 1) { unsigned _back = real_fbo(s_curFbo);
        int tb; X.GetIntegerv(GL_TEXTURE_BINDING_2D, &tb);
        bind_screen_readback(x, y, w, h); X.BindTexture(GL_TEXTURE_2D, tb);
        X.CopyTexImage2D(t, lvl, ifmt, x, y, w, h, border);
        X.BindFramebuffer(GL_FRAMEBUFFER, _back);
    } else X.CopyTexImage2D(t, lvl, ifmt, x, y, w, h, border);
}

ZDK_EXPORT void ZDKGL_glCopyTexSubImage2D(unsigned t, int lvl, int xo, int yo, int x, int y, int w, int h)
{ if (g_zdk_trace) zdk_log("copytexsub lvl=%d off=%d,%d src=%d,%d %dx%d cur=%u", lvl, xo, yo, x, y, w, h, s_curFbo); ZDK_CTX();
    if (cur_read_scale() != 1) { unsigned _back = real_fbo(s_curFbo);
        int tb; X.GetIntegerv(GL_TEXTURE_BINDING_2D, &tb);
        bind_screen_readback(x, y, w, h); X.BindTexture(GL_TEXTURE_2D, tb);
        X.CopyTexSubImage2D(t, lvl, xo, yo, x, y, w, h);
        X.BindFramebuffer(GL_FRAMEBUFFER, _back);
    } else X.CopyTexSubImage2D(t, lvl, xo, yo, x, y, w, h);
}


ZDK_EXPORT void ZDKGL_glGetString(unsigned name, int bufsize, int* length, char* str)
{ ZDK_CTX();
    const char* s;
    switch (name) {
    case GL_VERSION: s = "OpenGL ES 2.0 (PGR PC shim)"; break;
    case GL_SHADING_LANGUAGE_VERSION: s = "OpenGL ES GLSL ES 1.00"; break;
    case GL_EXTENSIONS: s = "GL_EXT_texture_compression_dxt1 GL_EXT_texture_compression_s3tc GL_OES_depth24 GL_OES_rgb8_rgba8 GL_OES_packed_depth_stencil GL_NV_platform_binary"; break;
    default: s = (const char*)X.GetString(name); if (!s) s = ""; break;
    }
    int n = (int)strlen(s);
    if (str && bufsize > 0) { int c = n < bufsize - 1 ? n : bufsize - 1; memcpy(str, s, c); str[c] = 0; if (length) *length = c; }
    else if (length) *length = n;
}

static int es_int_query(unsigned pname, int* out)
{
    int v;
    switch (pname) {
    case GL_MAX_VERTEX_UNIFORM_VECTORS: X.GetIntegerv(GL_MAX_VERTEX_UNIFORM_COMPONENTS, &v); *out = v / 4; return 1;
    case GL_MAX_FRAGMENT_UNIFORM_VECTORS: X.GetIntegerv(GL_MAX_FRAGMENT_UNIFORM_COMPONENTS, &v); *out = v / 4; return 1;
    case GL_MAX_VARYING_VECTORS: X.GetIntegerv(GL_MAX_VARYING_FLOATS, &v); *out = v / 4; return 1;
    case GL_SHADER_COMPILER: *out = 0; return 1;
    case GL_NUM_SHADER_BINARY_FORMATS: *out = 1; return 1;
    case GL_SHADER_BINARY_FORMATS: *out = GL_NVIDIA_PLATFORM_BINARY_NV; return 1;
    case GL_IMPLEMENTATION_COLOR_READ_TYPE: *out = GL_UNSIGNED_BYTE; return 1;
    case GL_IMPLEMENTATION_COLOR_READ_FORMAT: *out = GL_RGBA; return 1;
    case GL_FRAMEBUFFER_BINDING: *out = (int)s_curFbo; return 1;
    }
    return 0;
}

ZDK_EXPORT void ZDKGL_glGetIntegerv(unsigned pname, int* p)
{ ZDK_CTX();
    if (es_int_query(pname, p)) return;
    X.GetIntegerv(pname, p);
    if (s_curFbo == 0 && (pname == GL_VIEWPORT || pname == GL_SCISSOR_BOX))
        for (int i = 0; i < 4; i++) p[i] /= s_scale;
}

ZDK_EXPORT void ZDKGL_glGetFloatv(unsigned pname, float* p)
{ ZDK_CTX();
    int iv;
    if (es_int_query(pname, &iv)) { *p = (float)iv; return; }
    X.GetFloatv(pname, p);
    if (s_curFbo == 0 && (pname == GL_VIEWPORT || pname == GL_SCISSOR_BOX))
        for (int i = 0; i < 4; i++) p[i] /= s_scale;
}

ZDK_EXPORT void ZDKGL_glGetBooleanv(unsigned pname, unsigned char* p)
{ ZDK_CTX();
    int iv;
    if (es_int_query(pname, &iv)) { *p = iv != 0; return; }
    X.GetBooleanv(pname, p);
}

ZDK_EXPORT void ZDKGL_glGetShaderPrecisionFormat(unsigned st, unsigned pt, int* range, int* prec)
{ ZDK_CTX();
    if (X.GetShaderPrecisionFormat) { X.GetShaderPrecisionFormat(st, pt, range, prec); return; }
    if (pt >= 0x8DF3) { range[0] = range[1] = 31; *prec = 0; }      /* int types */
    else { range[0] = range[1] = 127; *prec = 23; }
}

typedef void (APIENTRY *PFN_u)(unsigned);
typedef void (APIENTRY *PFN_uu)(unsigned, unsigned);
typedef void (APIENTRY *PFN_uuuu)(unsigned, unsigned, unsigned, unsigned);

static void apply_blend(unsigned prog)
{
    if (prog >= MAX_GL_IDS || !s_progBlend[prog].set) return;
    const Blend* b = &s_progBlend[prog];
    int none = b->srcRGB == 1 && b->dstRGB == 0 && b->srcA == 1 && b->dstA == 0 && b->eqRGB == 0x8006 && b->eqA == 0x8006;
    if (none) { X.Disable(GL_BLEND); return; }
    X.Enable(GL_BLEND);
    ((PFN_uu)g_gl.glBlendEquationSeparate)(b->eqRGB, b->eqA);
    ((PFN_uuuu)g_gl.glBlendFuncSeparate)(b->srcRGB, b->dstRGB, b->srcA, b->dstA);
}

ZDK_EXPORT void ZDKGL_glAttachShader(unsigned prog, unsigned shader)
{
    ZDK_CTX();
    ((PFN_uu)g_gl.glAttachShader)(prog, shader);
    if (prog < MAX_GL_IDS && shader < MAX_GL_IDS && s_shaderBlend[shader].set) s_progBlend[prog] = s_shaderBlend[shader];
    if (prog < MAX_GL_IDS && shader < MAX_GL_IDS && s_shaderNm[shader]) snprintf(s_progNm[prog], sizeof s_progNm[prog], "%s", s_shaderNm[shader]);
}

ZDK_EXPORT void ZDKGL_glUseProgram(unsigned prog)
{
    ZDK_CTX();
    zdk_state_program(prog);
    ((PFN_u)g_gl.glUseProgram)(prog);
    apply_blend(prog);
}
void zdk_apply_program_blend(unsigned prog) { apply_blend(prog); }

ZDK_EXPORT void ZDKGL_glLinkProgram(unsigned prog)
{
    ZDK_CTX();
    X.LinkProgram(prog);
    ZDK_WORKER_FLUSH();
    if (g_zdk_trace) {
        int n = 0; X.GetProgramiv(prog, 0x8B89 /* ACTIVE_ATTRIBUTES */, &n);
        char line[1024]; int o = snprintf(line, sizeof line, "link prog %u:", prog);
        void (APIENTRY *gaa)(unsigned, unsigned, int, int*, int*, unsigned*, char*) = (void*)g_gl.glGetActiveAttrib;
        int (APIENTRY *gal)(unsigned, const char*) = (void*)g_gl.glGetAttribLocation;
        for (int i = 0; i < n && o < (int)sizeof line - 64; i++) {
            char nm[64]; int len, sz; unsigned ty; gaa(prog, i, sizeof nm, &len, &sz, &ty, nm);
            o += snprintf(line + o, sizeof line - o, " %s@%d", nm, gal(prog, nm));
        }
        zdk_log("%s", line);
    }
}

ZDK_EXPORT void ZDKGL_glDeleteShader(unsigned shader)
{
    ZDK_CTX();
    if (shader < MAX_GL_IDS) s_shaderBlend[shader].set = 0;
    ((PFN_u)g_gl.glDeleteShader)(shader);
}

ZDK_EXPORT void ZDKGL_glDeleteProgram(unsigned prog)
{
    ZDK_CTX();
    if (prog < MAX_GL_IDS) s_progBlend[prog].set = 0;
    ((PFN_u)g_gl.glDeleteProgram)(prog);
}

/* ---- ES-only internal formats -> desktop equivalents ----
 * GLES (EXT_texture_format_BGRA8888) allows GL_BGRA as an *internal* format; desktop GL does not (Mesa tolerates it,
 * NVIDIA/AMD/Intel reject it), which broke every PGR render target. Data layout is unchanged: format stays BGRA. */
static int zdk_bound_tex(void) { int t = 0; X.GetIntegerv(GL_TEXTURE_BINDING_2D, &t); return t; }
static unsigned desktop_ifmt(unsigned ifmt, unsigned type)
{
    switch (ifmt) {
    case 0x80E1: return 0x8058;                 /* BGRA -> RGBA8 */
    case 0x1908: return type == 0x1401 ? 0x8058 : ifmt;   /* RGBA/ubyte -> RGBA8 (explicit, avoids driver picking 16-bit) */
    case 0x1907: return type == 0x1401 ? 0x8051 : ifmt;   /* RGB/ubyte -> RGB8 */
    case 0x8D62: return 0x8D62;                 /* RGB565 is fine on GL 4.1+ */
    }
    return ifmt;
}

static int s_glErrReports;
static void report_gl_error(const char* where)
{
    unsigned e = X.GetError();
    if (e && s_glErrReports < 40) { s_glErrReports++; zdk_log("GL error 0x%X after %s", e, where); }
}

typedef void (APIENTRY *PFN_texImage)(unsigned, int, int, int, int, int, unsigned, unsigned, const void*);
float g_zdk_aniso = 1.0f;
#define s_aniso g_zdk_aniso
ZDK_EXPORT void ZDKShim_SetAnisotropy(int a)
{
    float mx = 1.0f; ((void (APIENTRY *)(unsigned, float*))g_gl.glGetFloatv)(0x84FF /* MAX_TEXTURE_MAX_ANISOTROPY */, &mx); X.GetError();
    s_aniso = a < 1 ? 1.0f : (float)a; if (s_aniso > mx) s_aniso = mx;
    zdk_log("anisotropic filtering: %g (max %g)", s_aniso, mx);
}
ZDK_EXPORT unsigned ZDKGL_glTexImage2D(unsigned target, int level, unsigned ifmt, int w, int h, int border, unsigned format, unsigned type, void* pixels)
{
    ZDK_CTX();
    X.GetError();
    unsigned dfmt = desktop_ifmt(ifmt, type);
    unsigned tb = zdk_bound_tex();
    if (level == 0 && target == GL_TEXTURE_2D) {
        if (!pixels && w == RT_W && h == RT_H && rt_scale() > 1) { list_add(s_scaledTex, &s_nScaledTex, tb); w *= rt_scale(); h *= rt_scale(); zdk_log("3D target texture %u allocated at %dx%d", tb, w, h); }
        else list_del(s_scaledTex, &s_nScaledTex, tb);
    }
    ((PFN_texImage)g_gl.glTexImage2D)(target, level, (int)dfmt, w, h, border, format, type, pixels);
    unsigned e = X.GetError();
    if (g_zdk_trace && !pixels) zdk_log("texalloc %dx%d ifmt=%x worker=%d tex=%d", w, h, ifmt, t_zdk_worker, zdk_bound_tex());
    if (e && s_glErrReports < 40) { s_glErrReports++; zdk_log("glTexImage2D %dx%d ifmt=0x%X(->0x%X) fmt=0x%X type=0x%X failed: 0x%X", w, h, ifmt, dfmt, format, type, e); }
    ZDK_WORKER_FLUSH();
    return e == GL_OUT_OF_MEMORY;
}

typedef void (APIENTRY *PFN_rbStorage)(unsigned, unsigned, int, int);
ZDK_EXPORT unsigned ZDKGL_glRenderbufferStorage(unsigned target, unsigned ifmt, int w, int h)
{
    ZDK_CTX();
    X.GetError();
    if (ifmt == 0x80E1 || ifmt == 0x1908) ifmt = 0x8058;
    else if (ifmt == 0x1907) ifmt = 0x8051;
    { int rb = 0; X.GetIntegerv(0x8CA7 /* RENDERBUFFER_BINDING */, &rb);
      if (w == RT_W && h == RT_H && rt_scale() > 1) { list_add(s_scaledRb, &s_nScaledRb, (unsigned)rb); w *= rt_scale(); h *= rt_scale(); }
      else list_del(s_scaledRb, &s_nScaledRb, (unsigned)rb); }
    ((PFN_rbStorage)g_gl.glRenderbufferStorage)(target, ifmt, w, h);
    report_gl_error("glRenderbufferStorage");
    return 0;
}

/* ---------------- ZDKGL lifecycle ---------------- */
ZDK_EXPORT unsigned ZDKGL_Initialize(void) { return 0; }
ZDK_EXPORT void ZDKGL_Cleanup(void) {}
ZDK_EXPORT unsigned ZDKGL_BeginDraw(void) { return 0; }
void zdk_frame_end(void);
ZDK_EXPORT unsigned ZDKGL_EndDraw(void) { report_gl_error("frame"); if (s_captureReq) { s_captureReq = 0; do_capture(); } present(); if (s_sweep) sweep_step(); zdk_frame_end(); return 0; }
