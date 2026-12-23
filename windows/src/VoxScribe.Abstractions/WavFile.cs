using System.Buffers.Binary;

namespace VoxScribe.Abstractions;

/// <summary>16 kHz mono 16-bit WAV, the one audio format the app writes and reads back.</summary>
public static class WavFile
{
    private const int HeaderSize = 44;

    /// <summary>Encodes <paramref name="samples"/>.</summary>
    public static byte[] Encode(ReadOnlySpan<float> samples)
    {
        var data = new byte[HeaderSize + samples.Length * 2];
        var span = data.AsSpan();

        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], data.Length - 8);
        "WAVEfmt "u8.CopyTo(span[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], 16);            // fmt chunk size
        BinaryPrimitives.WriteInt16LittleEndian(span[20..], 1);             // PCM
        BinaryPrimitives.WriteInt16LittleEndian(span[22..], 1);             // mono
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], AudioChunk.SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], AudioChunk.SampleRate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[32..], 2);             // block align
        BinaryPrimitives.WriteInt16LittleEndian(span[34..], 16);            // bits per sample
        "data"u8.CopyTo(span[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[40..], samples.Length * 2);

        for (var i = 0; i < samples.Length; i++)
        {
            var clamped = Math.Clamp(samples[i], -1f, 1f);
            BinaryPrimitives.WriteInt16LittleEndian(
                span[(HeaderSize + i * 2)..], (short)(clamped * short.MaxValue));
        }

        return data;
    }

    /// <summary>Decodes what <see cref="Encode"/> wrote; null for anything else.</summary>
    public static float[]? Decode(ReadOnlySpan<byte> file)
    {
        if (file.Length <= HeaderSize || !file.StartsWith("RIFF"u8) || !file[36..].StartsWith("data"u8)) return null;
        if (BinaryPrimitives.ReadInt32LittleEndian(file[40..]) != file.Length - HeaderSize) return null;

        var samples = new float[(file.Length - HeaderSize) / 2];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (float)BinaryPrimitives.ReadInt16LittleEndian(file[(HeaderSize + i * 2)..]) / short.MaxValue;
        }

        return samples;
    }
}
