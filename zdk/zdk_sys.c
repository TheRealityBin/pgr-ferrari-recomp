/* ZDK system / cloud / media / font / image / input services.
 * PGR only needs orientation, user-activity and time services; the rest report "not available". */
#include "zdk.h"
#include <string.h>
#include <time.h>

#define S_OK 0u
#define S_FALSE 1u
#define E_NOTIMPL 0x80004001u
#define E_FAIL 0x80004005u

static unsigned s_orient;
unsigned zdk_orientation(void) { return s_orient; }

ZDK_EXPORT unsigned ZDKSystem_SignalUserActivity(void) { return S_OK; }
ZDK_EXPORT unsigned ZDKSystem_SignalUserActivityEx(unsigned f) { (void)f; return S_OK; }
ZDK_EXPORT unsigned ZDKSystem_SetOrientation(unsigned o) { s_orient = o; zdk_log("SetOrientation(%u)", o); return S_OK; }
ZDK_EXPORT unsigned ZDKSystem_ShowKeyboard(const char* a, const char* b, unsigned f) { (void)a; (void)b; (void)f; return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKSystem_GetKeyboardState(void) { return 0; }
ZDK_EXPORT unsigned ZDKSystem_SetKeyboardSuggestions(void* s, int c, unsigned n) { (void)s; (void)c; (void)n; return S_OK; }
ZDK_EXPORT unsigned ZDKSystem_GetKeyboardBufferText(void* buf, unsigned cch, unsigned* need) { if (buf && cch) ((char*)buf)[0] = 0; if (need) *need = 0; return S_OK; }
ZDK_EXPORT unsigned ZDKSystem_SetKeyboardBufferText(const char* b) { (void)b; return S_OK; }
ZDK_EXPORT unsigned ZDKSystem_CloseKeyboard(void) { return S_OK; }
ZDK_EXPORT unsigned ZDKSystem_GetUnlockChallenge(void* b, unsigned n) { (void)b; (void)n; return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKSystem_SetUnlockResponse(void* b, unsigned n) { (void)b; (void)n; return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKSystem_GetDeviceId(unsigned char* guid)
{
    static const unsigned char id[16] = { 'P','G','R','-','P','C','-','S','H','I','M',0,0,0,0,1 };
    memcpy(guid, id, 16); return S_OK;
}
ZDK_EXPORT unsigned ZDKSystem_ShowMessageBox(const char* t, unsigned ty) { zdk_log("MessageBox: %s", t ? t : ""); (void)ty; return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKSystem_GetMessageBoxState(void) { return 0; }
ZDK_EXPORT unsigned ZDKSystem_CloseMessageBox(void) { return S_OK; }
ZDK_EXPORT unsigned ZDKSystem_LaunchBrowser(const char* u) { (void)u; return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKSystem_OpenHash(unsigned t, void** h) { (void)t; if (h) *h = 0; return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKSystem_UpdateHash(void* h, void* d, unsigned n) { (void)h; (void)d; (void)n; return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKSystem_CloseHash(void* h, void* o, unsigned n, unsigned* a) { (void)h; (void)o; (void)n; if (a) *a = 0; return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKSystem_GetLocalTimeOffset(int* minutes)
{
    time_t now = time(NULL); struct tm lt, gt;
#ifdef _WIN32
    localtime_s(&lt, &now); gmtime_s(&gt, &now);
#else
    localtime_r(&now, &lt); gmtime_r(&now, &gt);
#endif
    lt.tm_isdst = 0; gt.tm_isdst = 0;
    *minutes = (int)(difftime(mktime(&lt), mktime(&gt)) / 60);
    return S_OK;
}

/* cloud (Wi-Fi marketplace / web) */
ZDK_EXPORT unsigned ZDKCloud_Connect(void) { return E_FAIL; }
ZDK_EXPORT void ZDKCloud_Disconnect(void) {}
ZDK_EXPORT unsigned ZDKCloud_ShowConnectivityWizard(void) { return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKCloud_IsConnected(unsigned* c) { if (c) *c = 0; return S_OK; }
ZDK_EXPORT unsigned ZDKCloud_GetConnectionState(unsigned* s) { if (s) *s = 0; return S_OK; }
ZDK_EXPORT unsigned ZDKCloud_CreateJob(unsigned f, unsigned* j) { (void)f; if (j) *j = 0; return E_FAIL; }
ZDK_EXPORT unsigned ZDKCloud_ScheduleJob(unsigned p, unsigned j) { (void)p; (void)j; return E_FAIL; }
ZDK_EXPORT unsigned ZDKCloud_CreateSemaphore(unsigned o, void** s) { (void)o; if (s) *s = 0; return E_FAIL; }
ZDK_EXPORT unsigned ZDKCloud_WaitSemaphore(void* s, unsigned t) { (void)s; (void)t; return E_FAIL; }
ZDK_EXPORT unsigned ZDKCloud_CloseSemaphore(void* s) { (void)s; return S_OK; }
ZDK_EXPORT unsigned ZDKCloud_CreateWebRequestTask(unsigned j, void* i, unsigned f, unsigned p, void* b, unsigned n, unsigned* t) { (void)j; (void)i; (void)f; (void)p; (void)b; (void)n; if (t) *t = 0; return E_FAIL; }
ZDK_EXPORT unsigned ZDKCloud_CreateWebDownloadTask(unsigned j, void* i, unsigned f, unsigned p, unsigned* t) { (void)j; (void)i; (void)f; (void)p; if (t) *t = 0; return E_FAIL; }
ZDK_EXPORT unsigned ZDKCloud_GetTaskResults(unsigned t, void* b, unsigned n, unsigned* need) { (void)t; (void)b; (void)n; if (need) *need = 0; return E_FAIL; }
ZDK_EXPORT unsigned ZDKCloud_GetTaskExecutionState(unsigned o, unsigned* s, unsigned* hr) { (void)o; if (s) *s = 0; if (hr) *hr = E_FAIL; return E_FAIL; }
ZDK_EXPORT unsigned ZDKCloud_CancelObjectAsync(unsigned o) { (void)o; return S_OK; }
ZDK_EXPORT unsigned ZDKCloud_CloseObject(unsigned o) { (void)o; return S_OK; }
ZDK_EXPORT unsigned ZDKCloud_GetNearbyNetworks(void* b, unsigned n, unsigned* c) { (void)b; (void)n; if (c) *c = 0; return S_OK; }

/* image decode (unused by PGR) */
ZDK_EXPORT unsigned ZDKImage_CreateImageFromFile(const char* f, void** h) { zdk_log("ZDKImage_CreateImageFromFile(%s) unsupported", f ? f : ""); if (h) *h = 0; return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKImage_CreateImageFromBuffer(void* b, unsigned n, void** h) { (void)b; (void)n; if (h) *h = 0; return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKImage_GetImageSize(void* h, unsigned* x, unsigned* y) { (void)h; if (x) *x = 0; if (y) *y = 0; return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKImage_GetImageData(void* h, void* b, unsigned n) { (void)h; (void)b; (void)n; return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKImage_ReleaseImage(void* h) { (void)h; return S_OK; }

/* media / radio / video (unused by PGR) */
ZDK_EXPORT unsigned ZDKMedia_Queue_StartSongAnalysis(unsigned s, unsigned i, unsigned m) { (void)s; (void)i; (void)m; return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKMedia_Queue_GetSongAnalysisData(void* b, unsigned n, unsigned* f) { (void)b; (void)n; if (f) *f = 0; return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKMedia_Queue_StopSongAnalysis(void) { return S_OK; }
ZDK_EXPORT unsigned ZDKMedia_Queue_Lock(int l) { (void)l; return S_OK; }
ZDK_EXPORT unsigned ZDKMedia_Queue_SetPlayPosition(unsigned ms) { (void)ms; return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKMedia_Item_GetMediaId(unsigned h, void* g) { (void)h; if (g) memset(g, 0, 16); return E_NOTIMPL; }
ZDK_EXPORT unsigned Media_Item_GetHashCode(unsigned h, unsigned* c) { if (c) *c = h; return S_OK; }
ZDK_EXPORT unsigned ZDKMedia_Video_PlayVideoFromFile(const char* n, const char* p) { (void)n; (void)p; return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKMedia_Video_SetPlayState(unsigned s) { (void)s; return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKMedia_Video_GetPlayState(unsigned* s) { if (s) *s = 0; return S_OK; }
ZDK_EXPORT unsigned ZDKMedia_Video_SetPlayPosition(unsigned ms) { (void)ms; return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKMedia_Video_GetPlayPosition(unsigned* ms) { if (ms) *ms = 0; return S_OK; }
ZDK_EXPORT unsigned ZDKMedia_Radio_Play(int k, int s) { (void)k; (void)s; return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKMedia_Radio_SetPreset(void* p, int s) { (void)p; (void)s; return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKMedia_Radio_GetPresetCount(int* c) { if (c) *c = 0; return S_OK; }
ZDK_EXPORT unsigned ZDKMedia_Radio_GetPreset(int i, void* p) { (void)i; (void)p; return E_NOTIMPL; }

/* fonts (PGR ships its own bitmap fonts) */
ZDK_EXPORT unsigned ZDKFont_Create(const char* face, float pt, unsigned style, void** h) { zdk_log("ZDKFont_Create(%s, %.1f) unsupported", face ? face : "", pt); (void)style; if (h) *h = 0; return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKFont_Destroy(void* h) { (void)h; return S_OK; }
ZDK_EXPORT unsigned ZDKFont_GetFontMetrics(void* h, void* m) { (void)h; if (m) memset(m, 0, 24); return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKFont_GetCharMetrics(void* h, char c, void* m) { (void)h; (void)c; if (m) memset(m, 0, 28); return E_NOTIMPL; }
ZDK_EXPORT unsigned ZDKFont_DrawCharToBuffer(void* h, char c, void* b, int n, int p, int w, int hh, int x, int y) { (void)h; (void)c; (void)b; (void)n; (void)p; (void)w; (void)hh; (void)x; (void)y; return E_NOTIMPL; }

/* gesture input (PGR uses XNA TouchPanel instead) */
ZDK_EXPORT unsigned ZDKInput_EnableInputMessages(int e) { (void)e; return S_OK; }
ZDK_EXPORT unsigned ZDKInput_GetNextInputMessage(void* msg) { if (msg) memset(msg, 0, 28); return S_FALSE; }
