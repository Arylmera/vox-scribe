using System.Buffers.Binary;
using System.Text;
using VoxScribe.Core;
using Shouldly;
using Xunit;

namespace VoxScribe.CoreTests;

/// <summary>Faster speech keeps its pitch: a shorter clip, the same frequency.</summary>
public sealed class WavTempoTests
{
    private const int Rate = 24000;

    private static byte[] Tone(double hertz, double seconds)
    {
        var n = (int)(Rate * seconds);
        var wav = new byte[44 + (n * 2)];
        var s = wav.AsSpan();
        Encoding.ASCII.GetBytes("RIFF").CopyTo(s);
        BinaryPrimitives.WriteInt32LittleEndian(s[4..], wav.Length - 8);
        Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(s[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(s[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(s[20..], 1);
        BinaryPrimitives.WriteInt16LittleEndian(s[22..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(s[24..], Rate);
        BinaryPrimitives.WriteInt32LittleEndian(s[28..], Rate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(s[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(s[34..], 16);
        Encoding.ASCII.GetBytes("data").CopyTo(s[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(s[40..], n * 2);
        for (var i = 0; i < n; i++)
            BinaryPrimitives.WriteInt16LittleEndian(s[(44 + (i * 2))..], (short)(12000 * Math.Sin(2 * Math.PI * hertz * i / Rate)));
        return wav;
    }

    private static double Seconds(byte[] wav) => (wav.Length - 44) / 2.0 / Rate;

    /// <summary>Upward zero crossings per second, away from the edges.</summary>
    private static double Pitch(byte[] wav)
    {
        var n = (wav.Length - 44) / 2;
        short At(int i) => BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(44 + (i * 2)));
        int from = n / 10, to = n * 9 / 10, crossings = 0;
        for (var i = from; i < to; i++)
            if (At(i) < 0 && At(i + 1) >= 0) crossings++;
        return crossings / ((to - from) / (double)Rate);
    }

    [Fact]
    public void Faster_is_shorter_at_the_same_pitch()
    {
        var clip = Tone(220, 2);

        var fast = WavTempo.Apply(clip, 1.1);

        Seconds(fast).ShouldBe(2 / 1.1, 0.01);
        Pitch(fast).ShouldBe(220, 3);
    }

    [Fact]
    public void Normal_speed_returns_the_clip_untouched()
    {
        var clip = Tone(220, 0.5);

        WavTempo.Apply(clip, 1).ShouldBeSameAs(clip);
    }

    [Fact]
    public void What_is_not_a_plain_wav_is_left_alone()
    {
        var junk = new byte[100];

        WavTempo.Apply(junk, 1.1).ShouldBeSameAs(junk);
    }

    [Fact]
    public void A_clip_too_short_to_stretch_still_plays()
    {
        Seconds(WavTempo.Apply(Tone(220, 0.02), 1.1)).ShouldBe(0.02, 0.001);
    }

    private static short[] Samples(byte[] wav)
    {
        var samples = new short[(wav.Length - 44) / 2];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(44 + (i * 2)));
        return samples;
    }

    private static double Peak(ReadOnlySpan<short> samples)
    {
        var peak = 0;
        foreach (var sample in samples) peak = Math.Max(peak, Math.Abs((int)sample));
        return peak;
    }

    /// <summary>Upward zero crossings per second across one stretch of the clip.</summary>
    private static double PitchOf(short[] samples, double from, double to)
    {
        int start = (int)(samples.Length * from), end = (int)(samples.Length * to), crossings = 0;
        for (var i = start; i < end; i++)
            if (samples[i] < 0 && samples[i + 1] >= 0) crossings++;
        return crossings / ((end - start) / (double)Rate);
    }

    private const int DefaultVolume = 50;

    public static TheoryData<byte[]> Cues => new() { WavTempo.RisingCue(DefaultVolume), WavTempo.FallingCue(DefaultVolume) };

    [Theory]
    [MemberData(nameof(Cues))]
    public void A_cue_is_short_and_fades_in_and_out_without_a_click(byte[] cue)
    {
        var samples = Samples(cue);
        var edge = samples.Length / 50;

        Seconds(cue).ShouldBeInRange(0.12, 0.18);
        Math.Abs((int)samples[0]).ShouldBeLessThanOrEqualTo(1);
        Math.Abs((int)samples[^1]).ShouldBeLessThanOrEqualTo(1);
        Peak(samples.AsSpan(0, edge)).ShouldBeLessThan(Peak(samples) / 20);
        Peak(samples.AsSpan(samples.Length - edge)).ShouldBeLessThan(Peak(samples) / 20);
    }

    [Theory]
    [MemberData(nameof(Cues))]
    public void A_cue_is_far_quieter_than_the_alert(byte[] cue)
    {
        Peak(Samples(cue)).ShouldBeInRange(2000, 3500);
        Peak(Samples(cue)).ShouldBeLessThan(Peak(Samples(WavTempo.FallingTone())) / 4);
    }

    [Fact]
    public void The_cues_stay_low_rising_at_the_start_and_falling_at_the_stop()
    {
        var rising = Samples(WavTempo.RisingCue(DefaultVolume));
        var falling = Samples(WavTempo.FallingCue(DefaultVolume));

        foreach (var cue in new[] { rising, falling })
        {
            PitchOf(cue, 0.1, 0.9).ShouldBe(275, 15);
            PitchOf(cue, 0.15, 0.5).ShouldBeInRange(220, 330);
            PitchOf(cue, 0.5, 0.85).ShouldBeInRange(220, 330);
        }

        PitchOf(rising, 0.15, 0.5).ShouldBeLessThan(PitchOf(rising, 0.5, 0.85));
        PitchOf(falling, 0.15, 0.5).ShouldBeGreaterThan(PitchOf(falling, 0.5, 0.85));
    }

    [Theory]
    [InlineData(10, 600)]
    [InlineData(50, 3000)]
    [InlineData(100, 6000)]
    public void A_cue_peaks_in_proportion_to_its_volume(int volume, double peak)
    {
        Peak(Samples(WavTempo.RisingCue(volume))).ShouldBe(peak, peak * 0.02);
        Peak(Samples(WavTempo.FallingCue(volume))).ShouldBe(peak, peak * 0.02);
    }

    [Fact]
    public void The_loudest_cue_stays_well_under_the_alert()
    {
        Peak(Samples(WavTempo.RisingCue(100))).ShouldBeLessThan(Peak(Samples(WavTempo.FallingTone())) / 2);
    }

    /// <summary>
    /// The numbers AGENTS.md quotes. Above the floor a captured cue reads as speech. The floor
    /// is the segmenter's own, so moving it or the volume scale turns this red.
    /// </summary>
    [Theory]
    [InlineData(10, 2.2)]
    [InlineData(50, 16.2)]
    [InlineData(100, 22.2)]
    public void The_start_cue_needs_this_much_loss_to_fall_under_the_silence_floor(int volume, double decibels)
    {
        var level = Samples(WavTempo.RisingCue(volume)).Select(s => s / 32768f).ToArray();
        float[] Heard(double loss) => [.. level.Select(s => s * (float)Math.Pow(10, -loss / 20))];

        StreamingSegmenter.HasSpeech(Heard(decibels - 0.5)).ShouldBeTrue();
        StreamingSegmenter.HasSpeech(Heard(decibels + 0.5)).ShouldBeFalse();
    }
}
