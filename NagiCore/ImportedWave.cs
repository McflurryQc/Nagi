using System;
using System.IO;
using System.Text;

namespace Nagi.Core
{
    internal static class ImportedWave
    {
        private const ushort Pcm = 1;
        private const ushort Float = 3;
        private const ushort Extensible = 0xfffe;
        private static readonly Guid PcmSubtype = new Guid("00000001-0000-0010-8000-00aa00389b71");
        private static readonly Guid FloatSubtype = new Guid("00000003-0000-0010-8000-00aa00389b71");

        public static byte[] Convert(Stream source, int seconds)
        {
            using (var reader = new BinaryReader(source, Encoding.ASCII, leaveOpen: true))
            {
                if (source.Length < 44 || Tag(reader) != "RIFF") return null;
                var end = 8L + reader.ReadUInt32();
                if (end > source.Length || Tag(reader) != "WAVE") return null;
                Format format = null;
                long dataStart = 0;
                uint dataSize = 0;

                while (source.Position + 8 <= end)
                {
                    var tag = Tag(reader);
                    var size = reader.ReadUInt32();
                    var next = source.Position + size + (size & 1);
                    if (next > end) return null;
                    if (tag == "fmt ") format = ReadFormat(reader, size);
                    if (tag == "data")
                    {
                        dataStart = source.Position;
                        dataSize = size;
                    }
                    if (format != null && dataSize > 0)
                    {
                        source.Position = dataStart;
                        return Decode(reader, format, dataSize, seconds);
                    }
                    source.Position = next;
                }
            }
            return null;
        }

        private static Format ReadFormat(BinaryReader reader, uint size)
        {
            if (size < 16) return null;
            var type = reader.ReadUInt16();
            var channels = reader.ReadUInt16();
            var rate = reader.ReadInt32();
            var byteRate = reader.ReadUInt32();
            var alignment = reader.ReadUInt16();
            var bits = reader.ReadUInt16();
            if (channels < 1 || channels > 2 || rate < 8000 || rate > 192000 ||
                alignment != channels * bits / 8 || byteRate != rate * alignment) return null;

            if (type == Extensible)
            {
                if (size < 40 || reader.ReadUInt16() < 22) return null;
                reader.ReadUInt16();
                reader.ReadUInt32();
                var subtype = new Guid(reader.ReadBytes(16));
                type = subtype == PcmSubtype ? Pcm : subtype == FloatSubtype ? Float : (ushort)0;
            }
            if (type == Float ? bits != 32 : type != Pcm || (bits != 8 && bits != 16 && bits != 24 && bits != 32)) return null;
            return new Format(type, channels, rate, bits, alignment);
        }

        private static byte[] Decode(BinaryReader reader, Format format, uint size, int seconds)
        {
            if (size % format.Alignment != 0) return null;
            var originalFrames = (int)(size / format.Alignment);
            var frames = Math.Min(originalFrames, format.Rate * seconds);
            var samples = new float[frames * format.Channels];
            for (var i = 0; i < samples.Length; i++) samples[i] = ReadSample(reader, format);

            var outputRate = format.Rate == 44100 ? 44100 : 48000;
            var outputFrames = (int)((long)frames * outputRate / format.Rate);
            if (outputFrames == 0) return null;
            var truncated = originalFrames > frames;
            var fadeFrames = Math.Min(outputFrames, outputRate / 50);
            using (var result = new MemoryStream())
            using (var writer = new BinaryWriter(result, Encoding.ASCII))
            {
                WriteHeader(writer, outputFrames, format.Channels, outputRate);
                var audible = false;
                for (var frame = 0; frame < outputFrames; frame++)
                {
                    var position = frame * (double)format.Rate / outputRate;
                    var left = (int)position;
                    var right = Math.Min(left + 1, frames - 1);
                    var blend = position - left;
                    var gain = truncated ? Math.Min(1, (outputFrames - frame - 1) / (double)fadeFrames) : 1;
                    for (var channel = 0; channel < format.Channels; channel++)
                    {
                        var first = samples[left * format.Channels + channel];
                        var second = samples[right * format.Channels + channel];
                        var amplitude = gain * (first + (second - first) * blend);
                        var sample = (short)Math.Round(Math.Max(-1, Math.Min(1, amplitude)) * 32767);
                        audible |= sample != 0;
                        writer.Write(sample);
                    }
                }
                return audible ? result.ToArray() : null;
            }
        }

        private static float ReadSample(BinaryReader reader, Format format)
        {
            if (format.Type == Float)
            {
                var value = reader.ReadSingle();
                return float.IsNaN(value) || float.IsInfinity(value) ? 0 : Math.Max(-1, Math.Min(1, value));
            }

            switch (format.Bits)
            {
                case 8: return (reader.ReadByte() - 128) / 128f;
                case 16: return reader.ReadInt16() / 32768f;
                case 24:
                    var sample = reader.ReadByte() | reader.ReadByte() << 8 | reader.ReadSByte() << 16;
                    return sample / 8388608f;
                default: return reader.ReadInt32() / 2147483648f;
            }
        }

        private static void WriteHeader(BinaryWriter writer, int frames, short channels, int rate)
        {
            var bytes = frames * channels * 2;
            writer.Write(new[] { 'R', 'I', 'F', 'F' });
            writer.Write(36 + bytes);
            writer.Write(new[] { 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ' });
            writer.Write(16);
            writer.Write(Pcm);
            writer.Write(channels);
            writer.Write(rate);
            writer.Write(rate * channels * 2);
            writer.Write((short)(channels * 2));
            writer.Write((short)16);
            writer.Write(new[] { 'd', 'a', 't', 'a' });
            writer.Write(bytes);
        }

        private static string Tag(BinaryReader reader) => new string(reader.ReadChars(4));

        private sealed class Format
        {
            public Format(ushort type, ushort channels, int rate, ushort bits, ushort alignment)
            {
                Type = type;
                Channels = (short)channels;
                Rate = rate;
                Bits = bits;
                Alignment = alignment;
            }

            public ushort Type { get; }
            public short Channels { get; }
            public int Rate { get; }
            public ushort Bits { get; }
            public ushort Alignment { get; }
        }
    }
}
