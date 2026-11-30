using System;
using System.Threading.Tasks;
using Windows.Media.SpeechSynthesis;
using Windows.Storage.Streams;
using Windows.UI.Core;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace LumiaApp
{
    /// <summary>
    /// Procedural 16-bit PCM WAV synthesizer + offline SpeechSynthesizer voice guidance
    /// for Windows 10 Mobile 1511+ (10.0.10586.0). Zero external audio files required.
    /// </summary>
    public static class MetroAudio
    {
        private static MediaElement _chimePlayer;
        private static MediaElement _voicePlayer;
        private static SpeechSynthesizer _synth;
        public static bool IsMuted { get; set; } = false;

        /// <summary>Speaks turn-by-turn or UI instructions aloud using the phone's offline TTS voices.</summary>
        public static async Task SpeakAsync(string text)
        {
            if (IsMuted || string.IsNullOrWhiteSpace(text)) return;
            try
            {
                if (_synth == null) _synth = new SpeechSynthesizer();
                var speechStream = await _synth.SynthesizeTextToStreamAsync(text);
                var dispatcher = Windows.ApplicationModel.Core.CoreApplication.MainView.CoreWindow.Dispatcher;
                await dispatcher.RunAsync(CoreDispatcherPriority.Normal, () =>
                {
                    if (_voicePlayer == null)
                    {
                        _voicePlayer = new MediaElement
                        {
                            AutoPlay = true,
                            Volume = 0.90,
                            AudioCategory = AudioCategory.Media
                        };
                    }
                    _voicePlayer.SetSource(speechStream, speechStream.ContentType);
                    _voicePlayer.Play();
                });
            }
            catch
            {
                // Ignore if TTS voice pack is unavailable
            }
        }

        private static async Task PlayWavBytesAsync(byte[] wavBytes)
        {
            if (IsMuted) return;
            var dispatcher = Windows.ApplicationModel.Core.CoreApplication.MainView.CoreWindow.Dispatcher;
            await dispatcher.RunAsync(CoreDispatcherPriority.Normal, async () =>
            {
                if (_chimePlayer == null)
                {
                    _chimePlayer = new MediaElement
                    {
                        AutoPlay = true,
                        Volume = 0.45,
                        AudioCategory = AudioCategory.Media
                    };
                }
                var stream = new InMemoryRandomAccessStream();
                using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
                {
                    writer.WriteBytes(wavBytes);
                    await writer.StoreAsync();
                    await writer.FlushAsync();
                    writer.DetachStream();
                }
                stream.Seek(0);
                _chimePlayer.SetSource(stream, "audio/wav");
                _chimePlayer.Play();
            });
        }

        /// <summary>Uplifting, energetic ascending chime for app startup (e.g., Maps / Navigation).</summary>
        public static void PlayStartupChime(double[] freqs = null)
        {
            double[] notes = freqs ?? new double[] { 523.25, 659.25, 783.99, 1046.50 };
            var wav = SynthesizeArpeggio(notes, noteDurationSec: 0.11, tailSec: 0.35, gain: 0.25);
            var _ = PlayWavBytesAsync(wav);
        }

        /// <summary>Subtle, crisp Metro UI tap click.</summary>
        public static void PlayTap()
        {
            var wav = SynthesizeArpeggio(new double[] { 880.0 }, noteDurationSec: 0.025, tailSec: 0.04, gain: 0.14);
            var _ = PlayWavBytesAsync(wav);
        }

        /// <summary>Warm two-note confirmation chime.</summary>
        public static void PlaySuccess()
        {
            var wav = SynthesizeArpeggio(new double[] { 587.33, 880.0 }, noteDurationSec: 0.09, tailSec: 0.25, gain: 0.22);
            var _ = PlayWavBytesAsync(wav);
        }

        /// <summary>Gentle, non-harsh two-tone alert.</summary>
        public static void PlayAlert()
        {
            var wav = SynthesizeArpeggio(new double[] { 440.0, 349.23 }, noteDurationSec: 0.12, tailSec: 0.22, gain: 0.20);
            var _ = PlayWavBytesAsync(wav);
        }

        private static byte[] SynthesizeArpeggio(double[] freqs, double noteDurationSec, double tailSec, double gain)
        {
            const int sampleRate = 22050;
            int totalSamples = (int)((freqs.Length * noteDurationSec + tailSec) * sampleRate);
            short[] pcm = new short[totalSamples];

            for (int n = 0; n < freqs.Length; n++)
            {
                int startSample = (int)(n * noteDurationSec * sampleRate);
                double f = freqs[n];
                for (int i = startSample; i < totalSamples; i++)
                {
                    double t = (double)(i - startSample) / sampleRate;
                    double env = Math.Exp(-t * 7.5) * Math.Min(1.0, t / 0.006);
                    double sig = (Math.Sin(2.0 * Math.PI * f * t) * 0.78) + (Math.Sin(4.0 * Math.PI * f * t) * 0.22);
                    double mixed = pcm[i] / 32767.0 + sig * env * gain;
                    mixed = Math.Max(-0.98, Math.Min(0.98, mixed));
                    pcm[i] = (short)(mixed * 32767.0);
                }
            }

            int dataBytes = totalSamples * 2;
            byte[] wav = new byte[44 + dataBytes];
            WriteAscii(wav, 0, "RIFF");
            WriteInt32(wav, 4, 36 + dataBytes);
            WriteAscii(wav, 8, "WAVE");
            WriteAscii(wav, 12, "fmt ");
            WriteInt32(wav, 16, 16);
            WriteInt16(wav, 20, 1);
            WriteInt16(wav, 22, 1);
            WriteInt32(wav, 24, sampleRate);
            WriteInt32(wav, 28, sampleRate * 2);
            WriteInt16(wav, 32, 2);
            WriteInt16(wav, 34, 16);
            WriteAscii(wav, 36, "data");
            WriteInt32(wav, 40, dataBytes);

            for (int i = 0; i < totalSamples; i++)
            {
                WriteInt16(wav, 44 + i * 2, pcm[i]);
            }
            return wav;
        }

        private static void WriteAscii(byte[] buf, int offset, string text)
        {
            for (int i = 0; i < text.Length; i++) buf[offset + i] = (byte)text[i];
        }

        private static void WriteInt32(byte[] buf, int offset, int val)
        {
            buf[offset] = (byte)(val & 0xFF);
            buf[offset + 1] = (byte)((val >> 8) & 0xFF);
            buf[offset + 2] = (byte)((val >> 16) & 0xFF);
            buf[offset + 3] = (byte)((val >> 24) & 0xFF);
        }

        private static void WriteInt16(byte[] buf, int offset, short val)
        {
            buf[offset] = (byte)(val & 0xFF);
            buf[offset + 1] = (byte)((val >> 8) & 0xFF);
        }
    }
}
