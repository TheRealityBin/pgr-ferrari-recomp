// Behavioural shims for Compact Framework 3.5 differences, targeted by the launcher's load-time patches.
namespace Microsoft.Xna.Framework.PcPort
{
    public static class Compat
    {
        static int _reported;
        /// Wraps every game thread so its shared GL context returns to the pool when the thread ends.
        public static System.Threading.ThreadStart WrapThreadStart(System.Threading.ThreadStart body) =>
            () => { try { body(); } finally { Pc.ReleaseThreadGl(); } };
        /// Filter for CameraActor.TiltValue: the Zune rolled the camera against the device tilt; on a fixed screen that just rolls the horizon.
        public static float CameraTilt(float v) => Pc.Config.CameraTilt ? v : 0f;
        /// CF's Char.ToUpper/ToLower never left Latin-1 for Latin-1 input (e.g. 'µ' stayed 'µ'); PGR's font tables rely on that.
        public static char ToUpper(char c) { char u = char.ToUpper(c); return c < 256 && u >= 256 ? c : u; }
        public static char ToLower(char c) { char l = char.ToLower(c); return c < 256 && l >= 256 ? c : l; }

        /// CF's Buffer.BlockCopy on overlapping byte ranges behaved like a forward memcpy (repeating data);
        /// .NET copies as if through a temporary buffer. Byte arrays only (what PGR's decoders use).
        public static void BlockCopyForward(System.Array src, int srcOffset, System.Array dst, int dstOffset, int count)
        {
            if (src is byte[] s && dst is byte[] d && ReferenceEquals(s, d) && dstOffset > srcOffset && dstOffset < srcOffset + count)
            {
                for (int i = 0; i < count; i++) d[dstOffset + i] = s[srcOffset + i];
                if (_reported < 5 && System.Environment.GetEnvironmentVariable("PGR_CFCOPY_LOG") == "1")
                {
                    _reported++;
                    Pc.Log($"overlapping BlockCopy src={srcOffset} dst={dstOffset} n={count} len={s.Length}\n" + new System.Diagnostics.StackTrace(1, false).ToString());
                }
                return;
            }
            System.Buffer.BlockCopy(src, srcOffset, dst, dstOffset, count);
        }
    }
}
