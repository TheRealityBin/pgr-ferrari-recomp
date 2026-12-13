// XNA 3.1 SoundEffect API on a small SDL software mixer. Handles PCM and MS-ADPCM XNB sound effects.
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.PcPort;

namespace Microsoft.Xna.Framework.Audio
{
    public enum SoundState { Playing, Paused, Stopped }

    public class InstancePlayLimitException : Exception { }
    public class NoAudioHardwareException : Exception { }

    public class AudioEmitter
    {
        public Vector3 Position { get; set; }
        public Vector3 Forward { get; set; } = Vector3.Forward;
        public Vector3 Up { get; set; } = Vector3.Up;
        public Vector3 Velocity { get; set; }
        public float DopplerScale { get; set; } = 1;
    }

    public class AudioListener
    {
        public Vector3 Position { get; set; }
        public Vector3 Forward { get; set; } = Vector3.Forward;
        public Vector3 Up { get; set; } = Vector3.Up;
        public Vector3 Velocity { get; set; }
    }

    public sealed class SoundEffect : IDisposable
    {
        internal short[] Pcm;          // interleaved 16-bit
        internal int Channels, Rate, LoopStart, LoopLength;
        public string Name { get; set; }
        public TimeSpan Duration { get; private set; }
        public bool IsDisposed { get; private set; }
        public static float MasterVolume { get; set; } = 1;
        public static float DistanceScale { get; set; } = 1;
        public static float DopplerScale { get; set; } = 1;
        public static float SpeedOfSound { get; set; } = 343.5f;

        internal SoundEffect(short[] pcm, int ch, int rate, int loopStart, int loopLen)
        {
            Pcm = pcm; Channels = ch; Rate = rate; LoopStart = loopStart; LoopLength = loopLen;
            Duration = TimeSpan.FromSeconds(pcm.Length / (double)Math.Max(1, ch) / Math.Max(1, rate));
        }

        public SoundEffectInstance CreateInstance() => new SoundEffectInstance(this);
        public bool Play() => Play(1, 0, 0);
        public bool Play(float volume, float pitch, float pan)
        {
            var i = new SoundEffectInstance(this) { Volume = volume, Pitch = pitch, Pan = pan, FireAndForget = true };
            i.Play(); return true;
        }
        public void Dispose() { IsDisposed = true; }

        /// Parse the XNB SoundEffect payload: WAVEFORMATEX, data, loop, duration.
        internal static SoundEffect FromXnb(BinaryReader r)
        {
            int fmtLen = r.ReadInt32();
            byte[] fmt = r.ReadBytes(fmtLen);
            int dataLen = r.ReadInt32();
            byte[] data = r.ReadBytes(dataLen);
            int loopStart = r.ReadInt32(), loopLen = r.ReadInt32();
            r.ReadInt32(); // duration ms
            ushort tag = BitConverter.ToUInt16(fmt, 0);
            int ch = BitConverter.ToUInt16(fmt, 2);
            int rate = BitConverter.ToInt32(fmt, 4);
            int block = BitConverter.ToUInt16(fmt, 12);
            int bits = BitConverter.ToUInt16(fmt, 14);
            short[] pcm;
            if (tag == 1 && bits == 16) { pcm = new short[data.Length / 2]; Buffer.BlockCopy(data, 0, pcm, 0, pcm.Length * 2); }
            else if (tag == 1 && bits == 8) { pcm = new short[data.Length]; for (int i = 0; i < data.Length; i++) pcm[i] = (short)((data[i] - 128) << 8); }
            else if (tag == 2) pcm = MsAdpcm.Decode(data, ch, block, fmt);
            else throw new NotSupportedException($"sound format 0x{tag:X}");
            return new SoundEffect(pcm, ch, rate, loopStart, loopLen);
        }
    }

    public sealed class SoundEffectInstance : IDisposable
    {
        internal readonly SoundEffect Fx;
        internal double Pos;               // in source frames
        internal bool FireAndForget;
        volatile SoundState _state = SoundState.Stopped;
        public SoundEffectInstance(SoundEffect fx) { Fx = fx; }
        public float Volume { get; set; } = 1;
        public float Pitch { get; set; }
        public float Pan { get; set; }
        public bool IsLooped { get; set; }
        public bool IsDisposed { get; private set; }
        public SoundState State => _state;
        internal void SetStopped() => _state = SoundState.Stopped;

        public void Play()
        {
            if (_state == SoundState.Playing) return;
            if (_state == SoundState.Stopped) Pos = 0;
            _state = SoundState.Playing;
            Mixer.Add(this);
        }
        public void Pause() { if (_state == SoundState.Playing) _state = SoundState.Paused; }
        public void Resume() { if (_state == SoundState.Paused) { _state = SoundState.Playing; Mixer.Add(this); } }
        public void Stop() { _state = SoundState.Stopped; Pos = 0; }
        public void Stop(bool immediate) => Stop();
        public void Apply3D(AudioListener l, AudioEmitter e)
        {
            var d = e.Position - l.Position; float dist = d.Length() * SoundEffect.DistanceScale;
            Volume = Math.Clamp(1f / Math.Max(1, dist), 0, 1);
        }
        public void Dispose() { Stop(); IsDisposed = true; }
    }

    static class MsAdpcm
    {
        static readonly int[] Adapt = { 230, 230, 230, 230, 307, 409, 512, 614, 768, 614, 512, 409, 307, 230, 230, 230 };
        static readonly short[,] DefCoef = { { 256, 0 }, { 512, -256 }, { 0, 0 }, { 192, 64 }, { 240, 0 }, { 460, -208 }, { 392, -232 } };

        public static short[] Decode(byte[] data, int ch, int block, byte[] fmt)
        {
            int spb = fmt.Length >= 20 ? BitConverter.ToUInt16(fmt, 18) : (block - 7 * ch) * 8 / (4 * ch) + 2;
            short[,] coef = DefCoef;
            if (fmt.Length >= 22)
            {
                int n = BitConverter.ToUInt16(fmt, 20);
                if (n > 0 && fmt.Length >= 22 + n * 4)
                {
                    coef = new short[n, 2];
                    for (int i = 0; i < n; i++) { coef[i, 0] = BitConverter.ToInt16(fmt, 22 + i * 4); coef[i, 1] = BitConverter.ToInt16(fmt, 24 + i * 4); }
                }
            }
            var outp = new List<short>(data.Length * 4);
            int nCoef = coef.GetLength(0);
            for (int off = 0; off + 7 * ch <= data.Length; off += block)
            {
                int end = Math.Min(off + block, data.Length);
                int p = off;
                var pred = new int[ch]; var delta = new int[ch]; var s1 = new int[ch]; var s2 = new int[ch];
                for (int c = 0; c < ch; c++) pred[c] = Math.Min(data[p++], nCoef - 1);
                for (int c = 0; c < ch; c++) { delta[c] = (short)(data[p] | data[p + 1] << 8); p += 2; }
                for (int c = 0; c < ch; c++) { s1[c] = (short)(data[p] | data[p + 1] << 8); p += 2; }
                for (int c = 0; c < ch; c++) { s2[c] = (short)(data[p] | data[p + 1] << 8); p += 2; }
                for (int c = 0; c < ch; c++) outp.Add((short)s2[c]);
                for (int c = 0; c < ch; c++) outp.Add((short)s1[c]);
                int produced = 2, ci = 0;
                while (p < end && produced < spb)
                {
                    byte b = data[p++];
                    for (int nib = 0; nib < 2; nib++)
                    {
                        int code = nib == 0 ? b >> 4 : b & 0xF;
                        int c = ci;
                        int signed = code >= 8 ? code - 16 : code;
                        int predicted = (s1[c] * coef[pred[c], 0] + s2[c] * coef[pred[c], 1]) >> 8;
                        int sample = Math.Clamp(predicted + signed * delta[c], -32768, 32767);
                        s2[c] = s1[c]; s1[c] = sample;
                        delta[c] = Math.Max(16, (Adapt[code] * delta[c]) >> 8);
                        outp.Add((short)sample);
                        ci = (ci + 1) % ch;
                        if (ci == 0) produced++;
                    }
                }
            }
            return outp.ToArray();
        }
    }

    /// Software mixer on an SDL float32 stereo device.
    public static unsafe class Mixer
    {
        static uint _dev;
        static int _rate = 44100;
        static readonly List<SoundEffectInstance> _voices = new();
        static readonly object _lock = new();
        static float[] _mix = Array.Empty<float>();

        public static void Init()
        {
            var want = new Sdl.AudioSpec { freq = 44100, format = Sdl.AUDIO_F32SYS, channels = 2, samples = 1024 };
            delegate* unmanaged<IntPtr, byte*, int, void> cb = &Callback;
            want.callback = (IntPtr)cb;
            _dev = Sdl.SDL_OpenAudioDevice(IntPtr.Zero, 0, ref want, out var got, 0);
            if (_dev == 0) { Pc.Log("audio: no device (" + Sdl.GetError() + ")"); return; }
            _rate = got.freq;
            Sdl.SDL_PauseAudioDevice(_dev, 0);
        }

        internal static void Add(SoundEffectInstance i) { lock (_lock) if (!_voices.Contains(i)) _voices.Add(i); }

        [UnmanagedCallersOnly]
        static void Callback(IntPtr ud, byte* stream, int len)
        {
            float* outp = (float*)stream;
            int frames = len / 8;
            new Span<float>(outp, frames * 2).Clear();
            float master = SoundEffect.MasterVolume * (Pc.Config.MasterVolume / 100f);
            if (!Pc.HasFocus) master *= 0.0f;
            lock (_lock)
            {
                for (int v = _voices.Count - 1; v >= 0; v--)
                {
                    var i = _voices[v];
                    if (i.State != SoundState.Playing) { _voices.RemoveAt(v); continue; }
                    var fx = i.Fx; var pcm = fx.Pcm; int ch = fx.Channels;
                    int total = pcm.Length / ch;
                    if (total < 2) { i.SetStopped(); _voices.RemoveAt(v); continue; }
                    double step = fx.Rate / (double)_rate * Math.Pow(2, Math.Clamp(i.Pitch, -1, 1));
                    float vol = Math.Clamp(i.Volume, 0, 1) * master;
                    float pan = Math.Clamp(i.Pan, -1, 1);
                    float lg = vol * (pan > 0 ? 1 - pan : 1), rg = vol * (pan < 0 ? 1 + pan : 1);
                    int loopEnd = fx.LoopLength > 0 ? Math.Min(total, fx.LoopStart + fx.LoopLength) : total;
                    int loopStart = fx.LoopLength > 0 ? fx.LoopStart : 0;
                    double pos = i.Pos;
                    for (int f = 0; f < frames; f++)
                    {
                        int ip = (int)pos;
                        if (ip >= (i.IsLooped ? loopEnd : total) - 1)
                        {
                            if (i.IsLooped) { pos = loopStart + (pos - (loopEnd - 1)); ip = (int)pos; if (ip >= total - 1) { pos = loopStart; ip = loopStart; } }
                            else { i.SetStopped(); break; }
                        }
                        float t = (float)(pos - ip);
                        float l, r;
                        if (ch == 1) { float s = pcm[ip] + (pcm[ip + 1] - pcm[ip]) * t; l = r = s; }
                        else { int a = ip * 2; l = pcm[a] + (pcm[a + 2] - pcm[a]) * t; r = pcm[a + 1] + (pcm[a + 3] - pcm[a + 1]) * t; }
                        outp[f * 2] += l * (1f / 32768f) * lg;
                        outp[f * 2 + 1] += r * (1f / 32768f) * rg;
                        pos += step;
                    }
                    i.Pos = pos;
                    if (i.State != SoundState.Playing) _voices.RemoveAt(v);
                }
            }
            for (int s = 0; s < frames * 2; s++) { float x = outp[s]; outp[s] = x > 1 ? 1 : x < -1 ? -1 : x; }
        }
    }
}
