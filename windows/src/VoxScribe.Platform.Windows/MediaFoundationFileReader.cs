using System.Runtime.InteropServices;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using VoxScribe.Abstractions;

namespace VoxScribe.Platform.Windows;

/// <summary>Decodes whatever Windows itself can play (wav, mp3, m4a, wma, flac, mp4…).</summary>
public sealed class MediaFoundationFileReader : IAudioFileReader
{
    /// <inheritdoc />
    public float[]? Read(string path, TimeSpan limit)
    {
        try
        {
            using var reader = new MediaFoundationReader(path);
            if (reader.TotalTime > limit) return null;

            var mono = new WdlResamplingSampleProvider(new Downmix(reader.ToSampleProvider()), AudioChunk.SampleRate);
            var samples = new List<float>((int)(reader.TotalTime.TotalSeconds * AudioChunk.SampleRate) + AudioChunk.SampleRate);
            var most = limit.TotalSeconds * AudioChunk.SampleRate;
            var buffer = new float[AudioChunk.SampleRate];
            for (int read; (read = mono.Read(buffer, 0, buffer.Length)) > 0;)
            {
                samples.AddRange(buffer.AsSpan(0, read));

                // A container can claim a shorter duration than it holds.
                if (samples.Count > most) return null;
            }

            return [.. samples];
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Averages every channel: NAudio's own mono converter takes stereo only.</summary>
    private sealed class Downmix(ISampleProvider source) : ISampleProvider
    {
        private readonly int _channels = source.WaveFormat.Channels;
        private float[] _frames = [];

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(source.WaveFormat.SampleRate, 1);

        public int Read(float[] buffer, int offset, int count)
        {
            if (_frames.Length < count * _channels) _frames = new float[count * _channels];
            var frames = source.Read(_frames, 0, count * _channels) / _channels;
            for (var i = 0; i < frames; i++)
            {
                var sum = 0f;
                for (var c = 0; c < _channels; c++) sum += _frames[(i * _channels) + c];
                buffer[offset + i] = sum / _channels;
            }

            return frames;
        }
    }
}
