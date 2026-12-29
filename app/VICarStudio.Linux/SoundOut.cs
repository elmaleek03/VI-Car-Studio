using System.Runtime.InteropServices;

namespace GTA6TechStudio;

/// <summary>Plays sound as it is made: one channel of 16 bits, over PulseAudio (or PipeWire in its place), else ALSA.</summary>
internal static class SoundOut
{
    /// <summary>Why nothing can be heard, or null.</summary>
    public static string? Problem { get; private set; }
    /// <summary>For the checks: gets what is played.</summary>
    internal static Action<short[]>? Listen;

    /// <summary>Plays blocks until <paramref name="next"/> says it has no more. Without a sound device it takes them as fast as they would be played.</summary>
    /// <param name="ahead">how many samples may wait to be heard</param>
    public static void Play(int rate, int block, int ahead, Func<short[], bool> next)
    {
        var pcm = new short[block];
        var device = Open(rate, ahead);
        try
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (long done = 0; next(pcm);)
            {
                Listen?.Invoke(pcm);
                if (device != null && !device.Write(pcm)) { App.Log("sound: the device is gone"); device.Dispose(); device = null; clock.Restart(); done = 0; }
                done += block;
                if (device == null) Thread.Sleep((int)Math.Max(0, done * 1000 / rate - clock.ElapsedMilliseconds));
            }
        }
        finally { device?.Dispose(); }
    }

    private static Device? Open(int rate, int ahead)
    {
        var why = new List<string>();
        foreach (var open in new Func<int, int, Device>[] { (r, a) => new Pulse(r, a), (r, a) => new Alsa(r, a) })
            try { var d = open(rate, ahead); Problem = null; return d; }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or IOException) { why.Add(ex.Message.Split('\n')[0]); }
        if (Problem == null) App.Log($"sound: {string.Join("; ", why)}");
        Problem = "No sound device was found, so nothing can be heard.";
        return null;
    }

    private abstract class Device : IDisposable
    {
        public abstract bool Write(short[] pcm);
        public abstract void Dispose();
    }

    private sealed class Pulse : Device
    {
        [StructLayout(LayoutKind.Sequential)] private struct Spec { public int Format; public uint Rate; public byte Channels; }
        [StructLayout(LayoutKind.Sequential)] private struct Buffer { public uint Most, Target, Before, Least, Fragment; }
        [DllImport("libpulse-simple.so.0")] private static extern IntPtr pa_simple_new(IntPtr server, string name, int way, IntPtr device, string stream, ref Spec spec, IntPtr map, ref Buffer buffer, out int error);
        [DllImport("libpulse-simple.so.0")] private static extern int pa_simple_write(IntPtr s, short[] data, nuint bytes, out int error);
        [DllImport("libpulse-simple.so.0")] private static extern int pa_simple_flush(IntPtr s, out int error);
        [DllImport("libpulse-simple.so.0")] private static extern void pa_simple_free(IntPtr s);

        private readonly IntPtr _s;

        public Pulse(int rate, int ahead)
        {
            var spec = new Spec { Format = 3 /* S16LE */, Rate = (uint)rate, Channels = 1 };
            var buffer = new Buffer { Most = uint.MaxValue, Target = (uint)ahead * 2, Before = uint.MaxValue, Least = uint.MaxValue, Fragment = uint.MaxValue };
            _s = pa_simple_new(IntPtr.Zero, "VICS - VI Car Studio", 1 /* playback */, IntPtr.Zero, "Engine", ref spec, IntPtr.Zero, ref buffer, out int error);
            if (_s == IntPtr.Zero) throw new IOException($"PulseAudio: error {error}");
        }

        public override bool Write(short[] pcm) => pa_simple_write(_s, pcm, (nuint)pcm.Length * 2, out _) >= 0;
        public override void Dispose() { pa_simple_flush(_s, out _); pa_simple_free(_s); }
    }

    private sealed class Alsa : Device
    {
        [DllImport("libasound.so.2")] private static extern int snd_pcm_open(out IntPtr pcm, string name, int stream, int mode);
        [DllImport("libasound.so.2")] private static extern int snd_pcm_set_params(IntPtr pcm, int format, int access, uint channels, uint rate, int resample, uint latency);
        [DllImport("libasound.so.2")] private static extern nint snd_pcm_writei(IntPtr pcm, ref short data, nuint frames);
        [DllImport("libasound.so.2")] private static extern int snd_pcm_recover(IntPtr pcm, int error, int silent);
        [DllImport("libasound.so.2")] private static extern int snd_pcm_drop(IntPtr pcm);
        [DllImport("libasound.so.2")] private static extern int snd_pcm_close(IntPtr pcm);

        private readonly IntPtr _pcm;

        public Alsa(int rate, int ahead)
        {
            int error = snd_pcm_open(out _pcm, "default", 0 /* playback */, 0);
            if (error < 0) throw new IOException($"ALSA: error {error}");
            error = snd_pcm_set_params(_pcm, 2 /* S16_LE */, 3 /* interleaved */, 1, (uint)rate, 1, (uint)(ahead * 1_000_000L / rate));
            if (error >= 0) return;
            snd_pcm_close(_pcm);
            throw new IOException($"ALSA: error {error}");
        }

        public override bool Write(short[] pcm)
        {
            for (int at = 0; at < pcm.Length;)
            {
                nint n = snd_pcm_writei(_pcm, ref pcm[at], (nuint)(pcm.Length - at));
                if (n >= 0) at += (int)n;
                else if (snd_pcm_recover(_pcm, (int)n, 1) < 0) return false;
            }
            return true;
        }

        public override void Dispose() { snd_pcm_drop(_pcm); snd_pcm_close(_pcm); }
    }
}
