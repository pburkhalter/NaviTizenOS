using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Navi.Preview;

// Quiet stand-ins for the TV's media framework: no sound, no picture, the same states, timing and errors where the app
// can see them (a player that is not in the right state throws, an AudioPlayback write blocks for the sound's length).
namespace Tizen.Multimedia
{
    public struct Size
    {
        public Size(int width, int height) { Width = width; Height = height; }
        public int Width { get; set; }
        public int Height { get; set; }
        public static bool operator ==(Size a, Size b) => a.Width == b.Width && a.Height == b.Height;
        public static bool operator !=(Size a, Size b) => !(a == b);
        public override bool Equals(object o) => o is Size s && s == this;
        public override int GetHashCode() => HashCode.Combine(Width, Height);
        public override string ToString() => $"Width={Width}, Height={Height}";
    }

    public enum ColorSpace
    {
        Y800 = 0, I420 = 1, NV12 = 2, NV16 = 3, NV21 = 4, NV61 = 5, YV12 = 6, Yuyv = 7, Yuv422 = 8, Yuv422P = 8, Uyvy = 9,
        Rgb565 = 10, Rgb888 = 11, Rgba8888 = 12, Argb8888 = 13, Bgra8888 = 14, Bgrx8888 = 15,
    }

    public enum AudioChannel { Mono = 128, Stereo = 129 }
    public enum AudioSampleType { U8 = 112, S16Le = 113, S24Le = 114, S24LePacked = 115 }

    /// <summary>PCM output: Write blocks for as long as the samples would play (the sounds thread relies on it).</summary>
    public class AudioPlayback : IDisposable
    {
        public static readonly int MinSampleRate = 8000, MaxSampleRate = 48000;
        bool prepared;

        public AudioPlayback(int sampleRate, AudioChannel channel, AudioSampleType sampleType)
        {
            if (sampleRate < MinSampleRate || sampleRate > MaxSampleRate) throw new ArgumentOutOfRangeException(nameof(sampleRate));
            SampleRate = sampleRate; Channel = channel; SampleType = sampleType;
        }

        public int SampleRate { get; }
        public AudioChannel Channel { get; }
        public AudioSampleType SampleType { get; }

        public void Prepare() => prepared = true;
        public void Unprepare() => prepared = false;
        public void Pause() { }
        public void Resume() { }
        public void Drain() { }
        public void Flush() { }
        public int GetBufferSize() => SampleRate / 10 * Bytes();

        int Bytes() => (Channel == AudioChannel.Stereo ? 2 : 1) * (SampleType == AudioSampleType.U8 ? 1 : SampleType == AudioSampleType.S16Le ? 2 : 3);

        public int Write(byte[] buffer)
        {
            if (!prepared) throw new InvalidOperationException("The AudioPlayback is not prepared");
            if (buffer == null) throw new ArgumentNullException(nameof(buffer));
            Thread.Sleep((int)(buffer.Length * 1000L / (SampleRate * Bytes())));
            return buffer.Length;
        }

        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
        protected virtual void Dispose(bool disposing) { prepared = false; }
    }

    /// <summary>Where a player shows video: here nowhere.</summary>
    public class Display
    {
        public Display(Tizen.NUI.Window window) { }
    }

    public abstract class MediaSource
    {
        internal MediaSource() { }
    }

    public sealed class MediaUriSource : MediaSource
    {
        public MediaUriSource(string uri) { Uri = uri ?? throw new ArgumentNullException(nameof(uri)); }
        public string Uri { get; }
    }

    public enum PlayerState { Idle = 1, Ready = 2, Playing = 3, Paused = 4, Preparing = 5 }
    public enum PlayerDisplayMode { LetterBox = 0, OriginalSize = 1, FullScreen = 2, CroppedFull = 3, OriginalOrFull = 4, Roi = 5 }
    public enum PlaybackInterruptionReason { ResourceConflict = 4 }

    public enum PlayerError
    {
        NoSuchFile = -2, InternalError = -38, NoSpaceOnDevice = -28, BufferSpace = -105, SeekFailed = -26476511,
        InvalidState = -26476510, NotSupportedFile = -26476509, InvalidUri = -26476508, ConnectionFailed = -26476506,
        DrmNotPermitted = -26476501, ServiceDisconnected = -26476499, AudioCodecNotSupported = -26476498,
        VideoCodecNotSupported = -26476497, SubtitleNotSupported = -26476496,
    }

    public class PlayerErrorOccurredEventArgs : EventArgs
    {
        public PlayerErrorOccurredEventArgs(PlayerError error) { Error = error; }
        public PlayerError Error { get; }
        public override string ToString() => "Error=" + Error;
    }

    public class PlaybackInterruptedEventArgs : EventArgs
    {
        public PlaybackInterruptedEventArgs(PlaybackInterruptionReason reason) { Reason = reason; }
        public PlaybackInterruptionReason Reason { get; }
        public override string ToString() => "Reason=" + Reason;
    }

    public class PlayerDisplaySettings
    {
        public PlayerDisplaySettings(Player player) { Player = player; }
        public Player Player { get; }
        public PlayerDisplayMode Mode { get; set; } = PlayerDisplayMode.LetterBox;
        public bool IsVisible { get; set; } = true;
    }

    public class BufferingProgressChangedEventArgs : EventArgs
    {
        public BufferingProgressChangedEventArgs(int percent) { Percent = percent; }
        public int Percent { get; }
        public override string ToString() => "Percent=" + Percent;
    }

    public class SubtitleUpdatedEventArgs : EventArgs
    {
        internal SubtitleUpdatedEventArgs(uint duration, string text) { Duration = duration; Text = text; }
        public uint Duration { get; }
        public string Text { get; }
        public override string ToString() => $"Duration={Duration}, Text={Text}";
    }

    public class VideoStreamChangedEventArgs : EventArgs
    {
        internal VideoStreamChangedEventArgs(int width, int height, int fps, int bitRate) { Size = new Size(width, height); Fps = fps; BitRate = bitRate; }
        public int BitRate { get; }
        public int Fps { get; }
        public Size Size { get; }
        public override string ToString() => $"Size=({Size}), Fps={Fps}, BitRate={BitRate}";
    }

    public struct VideoStreamProperties
    {
        public VideoStreamProperties(int fps, int bitRate, int width, int height) : this(fps, bitRate, new Size(width, height)) { }
        public VideoStreamProperties(int fps, int bitRate, Size size) { Fps = fps; BitRate = bitRate; Size = size; }
        public int Fps { get; set; }
        public int BitRate { get; set; }
        public Size Size { get; set; }
        public override string ToString() => $"Fps={Fps}, BitRate={BitRate}, Size=[{Size}]";
    }

    public struct AudioStreamProperties
    {
        public AudioStreamProperties(int sampleRate, int channels, int bitRate) { SampleRate = sampleRate; Channels = channels; BitRate = bitRate; }
        public int SampleRate { get; set; }
        public int Channels { get; set; }
        public int BitRate { get; set; }
        public override string ToString() => $"SampleRate={SampleRate}, Channels={Channels}, BitRate={BitRate}";
    }

    /// <summary>The tracks of one kind of a prepared player (its languages; Selected while Ready, Playing or Paused).</summary>
    public class PlayerTrackInfo
    {
        readonly Player player;
        readonly string[] languages;
        int selected;

        internal PlayerTrackInfo(Player player, string[] languages) { this.player = player; this.languages = languages; }

        public int GetCount() { player.NeedPrepared("GetCount"); return languages.Length; }

        public string GetLanguageCode(int index)
        {
            player.NeedPrepared("GetLanguageCode");
            if (index < 0 || index >= languages.Length) throw new ArgumentOutOfRangeException(nameof(index));
            return languages[index];
        }

        public int Selected
        {
            get { player.NeedPrepared("Selected"); return languages.Length == 0 ? -1 : selected; }
            set
            {
                player.NeedPrepared("Selected");
                if (value < 0 || value >= languages.Length) throw new ArgumentOutOfRangeException(nameof(value));
                selected = value;
            }
        }
    }

    /// <summary>What the prepared stream is (the fake media's facts; the codec names GStreamer-style like Tizen's open-source player).</summary>
    public class StreamInfo
    {
        internal StreamInfo(Player player) { Player = player; }

        public Player Player { get; }

        public int GetDuration() { Player.NeedPrepared("GetDuration"); return Player.Media.DurationMs; }

        public string GetVideoCodec() { Player.NeedPrepared("GetVideoCodec"); return Player.Media.Width > 0 ? "video/x-h264" : null; }

        public string GetAudioCodec() { Player.NeedPrepared("GetAudioCodec"); return Player.Media.Audio.Length > 0 ? "audio/mpeg" : null; }

        public VideoStreamProperties GetVideoProperties()
        {
            Player.NeedPrepared("GetVideoProperties");
            var m = Player.Media;
            return new VideoStreamProperties(m.Fps, 0, m.Width, m.Height);
        }

        public AudioStreamProperties GetAudioProperties()
        {
            Player.NeedPrepared("GetAudioProperties");
            return Player.Media.Audio.Length > 0 ? new AudioStreamProperties(48000, 2, 128_000) : new AudioStreamProperties(0, 0, 0);
        }
    }

    /// <summary>
    /// A player without media: the states of Tizen's player (Idle → Ready after PrepareAsync → Playing/Paused), a
    /// position that runs with the clock while playing, and the facts of what it "finds" at the address
    /// (<see cref="FakeMedia"/>): track lists, length and picture size, the end of the stream (PlaybackCompleted). An
    /// address it does not know never prepares, like a stream the TV's player cannot read (the app's own probe and stall
    /// watch tell why).
    /// </summary>
    public class Player : IDisposable
    {
        PlayerState state = PlayerState.Idle;
        MediaSource source;
        float volume = 1f;
        readonly Stopwatch clock = new Stopwatch();
        long offsetMs;
        bool disposed;
        /// <summary>The end of the stream while it plays (a pool timer; replaced on every start, pause and seek).</summary>
        Timer end;
        readonly TaskCompletionSource<bool> gone = new TaskCompletionSource<bool>();
        internal FakeMedia Media { get; private set; } = FakeMedia.None;

        public Player()
        {
            DisplaySettings = new PlayerDisplaySettings(this);
            StreamInfo = new StreamInfo(this);
        }

        public event EventHandler<PlayerErrorOccurredEventArgs> ErrorOccurred;
        public event EventHandler<EventArgs> PlaybackCompleted;
        public event EventHandler<PlaybackInterruptedEventArgs> PlaybackInterrupted;
        public event EventHandler<BufferingProgressChangedEventArgs> BufferingProgressChanged;
        public event EventHandler<SubtitleUpdatedEventArgs> SubtitleUpdated;
        public event EventHandler<VideoStreamChangedEventArgs> VideoStreamChanged;

        public PlayerState State { get { Alive(); return state; } }
        public bool HasSource => source != null;
        public Display Display { get; set; }
        public PlayerDisplaySettings DisplaySettings { get; }
        public StreamInfo StreamInfo { get; }
        public PlayerTrackInfo AudioTrackInfo { get { NeedPrepared("AudioTrackInfo"); return audioTracks; } }
        public PlayerTrackInfo SubtitleTrackInfo { get { NeedPrepared("SubtitleTrackInfo"); return textTracks; } }
        public bool IsLooping { get; set; }
        public bool Muted { get; set; }
        PlayerTrackInfo audioTracks, textTracks;

        internal void NeedPrepared(string what) => Need(what, PlayerState.Ready, PlayerState.Playing, PlayerState.Paused);

        public float Volume
        {
            get => volume;
            set { if (value < 0 || value > 1) throw new ArgumentOutOfRangeException(nameof(value), value, "Valid volume range is 0 <= value <= 1.0"); volume = value; }
        }

        void Alive() { if (disposed) throw new ObjectDisposedException(nameof(Player)); }

        void Need(string what, params PlayerState[] states)
        {
            Alive();
            if (Array.IndexOf(states, state) < 0) throw new InvalidOperationException($"The player is not in a valid state for {what}: {state}");
        }

        public void SetSource(MediaSource source)
        {
            Need("SetSource", PlayerState.Idle);
            this.source = source ?? throw new ArgumentNullException(nameof(source));
        }

        public virtual async Task PrepareAsync()
        {
            Need("PrepareAsync", PlayerState.Idle);
            if (source == null) throw new InvalidOperationException("No source is set");
            state = PlayerState.Preparing;
            var media = FakeMedia.At((source as MediaUriSource)?.Uri);
            // An address the fake does not know: no answer, until the player is unprepared or disposed.
            if (media == null) { await gone.Task.ConfigureAwait(false); throw new InvalidOperationException("The player was unprepared while preparing"); }
            await Task.Delay(50).ConfigureAwait(false); // the Q60R prepared the music in 170–310 ms
            if (disposed || state != PlayerState.Preparing) return;
            Media = media;
            audioTracks = new PlayerTrackInfo(this, media.Audio);
            textTracks = new PlayerTrackInfo(this, media.Text);
            state = PlayerState.Ready;
            Host.NoteOnce("player", "media player: prepared without media (no sound or picture in the preview)");
        }

        public virtual void Start()
        {
            Need("Start", PlayerState.Ready, PlayerState.Paused, PlayerState.Playing);
            state = PlayerState.Playing;
            clock.Start();
            ScheduleEnd();
        }

        public virtual void Pause()
        {
            Need("Pause", PlayerState.Playing, PlayerState.Paused);
            state = PlayerState.Paused;
            clock.Stop();
            ScheduleEnd();
        }

        public virtual void Stop()
        {
            Need("Stop", PlayerState.Playing, PlayerState.Paused);
            state = PlayerState.Ready;
            clock.Reset();
            offsetMs = 0;
            ScheduleEnd();
        }

        public virtual void Unprepare()
        {
            Alive();
            if (state == PlayerState.Idle) return;
            state = PlayerState.Idle;
            clock.Reset();
            offsetMs = 0;
            ScheduleEnd();
            gone.TrySetResult(true);
        }

        public int GetPlayPosition()
        {
            Need("GetPlayPosition", PlayerState.Ready, PlayerState.Playing, PlayerState.Paused);
            long p = offsetMs + clock.ElapsedMilliseconds;
            return (int)(Media.DurationMs > 0 ? Math.Min(p, Media.DurationMs) : p);
        }

        public Task SetPlayPositionAsync(int position, bool accurate)
        {
            Need("SetPlayPositionAsync", PlayerState.Ready, PlayerState.Playing, PlayerState.Paused);
            if (position < 0) throw new ArgumentOutOfRangeException(nameof(position));
            offsetMs = position;
            if (clock.IsRunning) clock.Restart(); else clock.Reset();
            ScheduleEnd();
            return Task.CompletedTask;
        }

        /// <summary>PlaybackCompleted when a playing stream of known length reaches its end (on a pool thread, like the TV's).</summary>
        void ScheduleEnd()
        {
            end?.Dispose();
            end = null;
            if (state != PlayerState.Playing || Media.DurationMs <= 0) return;
            long left = Math.Max(0, Media.DurationMs - (offsetMs + clock.ElapsedMilliseconds));
            end = new Timer(_ =>
            {
                if (disposed || state != PlayerState.Playing) return;
                clock.Stop();
                offsetMs = Media.DurationMs;
                clock.Reset();
                PlaybackCompleted?.Invoke(this, EventArgs.Empty);
            }, null, left, Timeout.Infinite);
        }

        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }

        protected virtual void Dispose(bool disposing)
        {
            disposed = true;
            clock.Stop();
            end?.Dispose();
            gone.TrySetResult(true);
        }
    }

    /// <summary>
    /// What the fake player finds at an address: the demo library's files (Navi.Core's DemoMedia, served by Android's
    /// tools/demo_media) with the facts the TV would report — length, picture, frame rate and the languages of the audio
    /// and text tracks; a local file (the background music) is sound alone. Any other address is unknown (null).
    /// </summary>
    sealed class FakeMedia
    {
        public readonly int DurationMs, Width, Height, Fps;
        public readonly string[] Audio, Text;

        FakeMedia(int durationMs, int width, int height, int fps, string[] audio, string[] text = null)
        {
            DurationMs = durationMs; Width = width; Height = height; Fps = fps; Audio = audio; Text = text ?? new string[0];
        }

        public static readonly FakeMedia None = new FakeMedia(0, 0, 0, 0, new string[0]);

        static readonly Dictionary<string, FakeMedia> Demo = new Dictionary<string, FakeMedia>
        {
            ["movie.mp4"] = new FakeMedia(300_100, 320, 240, 25, new[] { "en" }),
            ["e1.mp4"] = new FakeMedia(52_200, 854, 480, 24, new[] { "en" }),
            ["e2.mp4"] = new FakeMedia(33_000, 640, 360, 25, new[] { "en" }),
            ["hd.mp4"] = new FakeMedia(10_000, 1920, 1080, 30, new string[0]),
        };

        public static FakeMedia At(string uri)
        {
            if (string.IsNullOrEmpty(uri)) return null;
            if (!uri.StartsWith("http", StringComparison.Ordinal)) return new FakeMedia(0, 0, 0, 0, new[] { "und" });
            var path = uri.Split('?')[0];
            return Demo.TryGetValue(path.Substring(path.LastIndexOf('/') + 1), out var m) ? m : null;
        }
    }
}

namespace Tizen.Multimedia.Util
{
    public enum JpegDownscale { None = 0, OneHalf = 1, OneFourth = 2, OneEighth = 3 }

    public class BitmapFrame
    {
        internal BitmapFrame() { }
        public byte[] Buffer { get; internal set; }
        public Size Size { get; internal set; }
    }

    /// <summary>
    /// The TV's image decoder, here through macOS's ImageIO (in the process, no codec of our own): RGBA 8888 like the TV's
    /// with <see cref="ColorSpace.Rgba8888"/>, a JPEG scaled by <see cref="JpegDecoder.Downscale"/> (libjpeg's 1/2, 1/4,
    /// 1/8: the size rounded up) — what Fokus's colour field bakes from. There is no encoder (<see cref="ImageEncoder"/>),
    /// so ImageCache keeps a downloaded JPEG as it came.
    /// </summary>
    public abstract class ImageDecoder : IDisposable
    {
        internal ImageDecoder() { }

        public void SetColorSpace(ColorSpace colorSpace) { }

        public Task<IEnumerable<BitmapFrame>> DecodeAsync(byte[] inputBuffer)
        {
            try
            {
                int shift = this is JpegDecoder j ? (int)j.Downscale : 0;
                return Task.FromResult<IEnumerable<BitmapFrame>>(new[] { MacImage.Decode(inputBuffer, shift) });
            }
            catch (Exception e) { return Task.FromException<IEnumerable<BitmapFrame>>(e); }
        }

        public Task<IEnumerable<BitmapFrame>> DecodeAsync(string inputFilePath) =>
            File.Exists(inputFilePath) ? DecodeAsync(File.ReadAllBytes(inputFilePath)) : Task.FromException<IEnumerable<BitmapFrame>>(new FileNotFoundException(inputFilePath));

        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
        protected virtual void Dispose(bool disposing) { }
    }

    public class JpegDecoder : ImageDecoder
    {
        public static readonly JpegDownscale DefaultJpegDownscale = JpegDownscale.None;
        public JpegDecoder() { }
        public JpegDownscale Downscale { get; set; } = DefaultJpegDownscale;
    }

    public class PngDecoder : ImageDecoder
    {
        public PngDecoder() { }
    }

    /// <summary>macOS's ImageIO and CoreGraphics: a JPEG or PNG drawn into an RGBA buffer (premultiplied, as DALi's).</summary>
    static class MacImage
    {
        const string CF = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
        const string IIO = "/System/Library/Frameworks/ImageIO.framework/ImageIO";
        const string CG = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";

        [global::System.Runtime.InteropServices.DllImport(CF)] static extern IntPtr CFDataCreate(IntPtr allocator, byte[] bytes, nint length);
        [global::System.Runtime.InteropServices.DllImport(CF)] static extern void CFRelease(IntPtr cf);
        [global::System.Runtime.InteropServices.DllImport(IIO)] static extern IntPtr CGImageSourceCreateWithData(IntPtr data, IntPtr options);
        [global::System.Runtime.InteropServices.DllImport(IIO)] static extern IntPtr CGImageSourceCreateImageAtIndex(IntPtr source, nint index, IntPtr options);
        [global::System.Runtime.InteropServices.DllImport(CG)] static extern nuint CGImageGetWidth(IntPtr image);
        [global::System.Runtime.InteropServices.DllImport(CG)] static extern nuint CGImageGetHeight(IntPtr image);
        [global::System.Runtime.InteropServices.DllImport(CG)] static extern void CGImageRelease(IntPtr image);
        [global::System.Runtime.InteropServices.DllImport(CG)] static extern IntPtr CGColorSpaceCreateDeviceRGB();
        [global::System.Runtime.InteropServices.DllImport(CG)] static extern void CGColorSpaceRelease(IntPtr space);
        [global::System.Runtime.InteropServices.DllImport(CG)] static extern IntPtr CGBitmapContextCreate(IntPtr data, nuint width, nuint height, nuint bitsPerComponent, nuint bytesPerRow, IntPtr space, uint bitmapInfo);
        [global::System.Runtime.InteropServices.DllImport(CG)] static extern void CGContextSetInterpolationQuality(IntPtr c, int quality);
        [global::System.Runtime.InteropServices.DllImport(CG)] static extern void CGContextDrawImage(IntPtr c, CGRect rect, IntPtr image);
        [global::System.Runtime.InteropServices.DllImport(CG)] static extern void CGContextRelease(IntPtr c);

        struct CGRect { public double X, Y, W, H; }

        /// <summary>[bytes] (JPEG or PNG) at its size divided by 2^[shift] (rounded up), as RGBA 8888.</summary>
        public static BitmapFrame Decode(byte[] bytes, int shift)
        {
            if (!OperatingSystem.IsMacOS()) throw new NotSupportedException("no image decoder outside macOS");
            if (bytes == null || bytes.Length < 8) throw new InvalidOperationException("not an image");
            IntPtr data = CFDataCreate(IntPtr.Zero, bytes, bytes.Length), src = IntPtr.Zero, img = IntPtr.Zero, space = IntPtr.Zero, ctx = IntPtr.Zero;
            var pin = default(global::System.Runtime.InteropServices.GCHandle);
            try
            {
                src = CGImageSourceCreateWithData(data, IntPtr.Zero);
                if (src == IntPtr.Zero) throw new InvalidOperationException("not an image");
                img = CGImageSourceCreateImageAtIndex(src, 0, IntPtr.Zero);
                if (img == IntPtr.Zero) throw new InvalidOperationException("the image does not decode");
                int iw = (int)CGImageGetWidth(img), ih = (int)CGImageGetHeight(img);
                int w = Math.Max(1, (iw + (1 << shift) - 1) >> shift), h = Math.Max(1, (ih + (1 << shift) - 1) >> shift);
                var buf = new byte[w * h * 4];
                pin = global::System.Runtime.InteropServices.GCHandle.Alloc(buf, global::System.Runtime.InteropServices.GCHandleType.Pinned);
                space = CGColorSpaceCreateDeviceRGB();
                // 8 bits per channel, RGBA in memory: kCGImageAlphaPremultipliedLast (1), big-endian byte order (default).
                ctx = CGBitmapContextCreate(pin.AddrOfPinnedObject(), (nuint)w, (nuint)h, 8, (nuint)(w * 4), space, 1);
                if (ctx == IntPtr.Zero) throw new InvalidOperationException("no bitmap context");
                CGContextSetInterpolationQuality(ctx, 3);
                CGContextDrawImage(ctx, new CGRect { X = 0, Y = 0, W = w, H = h }, img);
                return new BitmapFrame { Buffer = buf, Size = new Size(w, h) };
            }
            finally
            {
                if (ctx != IntPtr.Zero) CGContextRelease(ctx);
                if (space != IntPtr.Zero) CGColorSpaceRelease(space);
                if (pin.IsAllocated) pin.Free();
                if (img != IntPtr.Zero) CGImageRelease(img);
                if (src != IntPtr.Zero) CFRelease(src);
                if (data != IntPtr.Zero) CFRelease(data);
            }
        }
    }

    public abstract class ImageEncoder : IDisposable
    {
        internal ImageEncoder() { }

        public void SetColorSpace(ColorSpace colorSpace) { }
        public void SetResolution(Size resolution) { }

        public Task EncodeAsync(byte[] inputBuffer, Stream outStream) => Task.FromException(new NotSupportedException("no JPEG encoder in the Mac preview"));

        public void Dispose() { Dispose(true); GC.SuppressFinalize(this); }
        protected virtual void Dispose(bool disposing) { }
    }

    public class JpegEncoder : ImageEncoder
    {
        public static readonly int DefaultQuality = 75;
        public JpegEncoder() : this(DefaultQuality) { }
        public JpegEncoder(int quality) { Quality = quality; }
        public int Quality { get; set; }
    }
}

namespace Tizen.System
{
    /// <summary>System settings: the language is the preview's (NAVI_PREVIEW_LOCALE, default de_DE like the owner's TVs).</summary>
    public static class SystemSettings
    {
        public static string LocaleLanguage { get => Host.Locale; set { } }
        public static string LocaleCountry { get => Host.Locale; set { } }
        public static bool LocaleTimeFormat24HourEnabled { get => true; set { } }
        public static string DeviceName => "Navi preview";
    }

    /// <summary>The platform's features: the preview stands in for the API 5 TVs (platform version "5.0"), nothing else.</summary>
    public static class Information
    {
        public static bool TryGetValue<T>(string key, out T value)
        {
            if (key == "http://tizen.org/feature/platform.version" && "5.0" is T v) { value = v; return true; }
            value = default(T);
            return false;
        }
    }
}

namespace Tizen
{
    /// <summary>dlog: the preview writes "I/NAVI: …" lines to its log (stdout).</summary>
    public class Log
    {
        public Log() { }

        public static void Verbose(string tag, string message, [global::System.Runtime.CompilerServices.CallerFilePath] string file = "", [global::System.Runtime.CompilerServices.CallerMemberName] string func = "", [global::System.Runtime.CompilerServices.CallerLineNumber] int line = 0) => Host.Log('V', tag, message);
        public static void Debug(string tag, string message, [global::System.Runtime.CompilerServices.CallerFilePath] string file = "", [global::System.Runtime.CompilerServices.CallerMemberName] string func = "", [global::System.Runtime.CompilerServices.CallerLineNumber] int line = 0) => Host.Log('D', tag, message);
        public static void Info(string tag, string message, [global::System.Runtime.CompilerServices.CallerFilePath] string file = "", [global::System.Runtime.CompilerServices.CallerMemberName] string func = "", [global::System.Runtime.CompilerServices.CallerLineNumber] int line = 0) => Host.Log('I', tag, message);
        public static void Warn(string tag, string message, [global::System.Runtime.CompilerServices.CallerFilePath] string file = "", [global::System.Runtime.CompilerServices.CallerMemberName] string func = "", [global::System.Runtime.CompilerServices.CallerLineNumber] int line = 0) => Host.Log('W', tag, message);
        public static void Error(string tag, string message, [global::System.Runtime.CompilerServices.CallerFilePath] string file = "", [global::System.Runtime.CompilerServices.CallerMemberName] string func = "", [global::System.Runtime.CompilerServices.CallerLineNumber] int line = 0) => Host.Log('E', tag, message);
        public static void Fatal(string tag, string message, [global::System.Runtime.CompilerServices.CallerFilePath] string file = "", [global::System.Runtime.CompilerServices.CallerMemberName] string func = "", [global::System.Runtime.CompilerServices.CallerLineNumber] int line = 0) => Host.Log('F', tag, message);
    }
}
