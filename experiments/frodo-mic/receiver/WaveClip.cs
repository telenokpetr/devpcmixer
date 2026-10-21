using System.Buffers.Binary;

namespace FrodoMic;

internal static class WaveClip
{
    internal const int MaxBytes = 16000 * 2 * 60 + 65536;

    internal static double Validate(ReadOnlySpan<byte> data)
    {
        if (data.Length < 44 || data.Length > MaxBytes || !data[..4].SequenceEqual("RIFF"u8) ||
            !data.Slice(8, 4).SequenceEqual("WAVE"u8) || BinaryPrimitives.ReadUInt32LittleEndian(data[4..]) != data.Length - 8)
            throw new InvalidDataException("Ожидается WAV: PCM 16 бит, 16 кГц, моно, до 60 секунд.");
        bool format = false, samples = false;
        uint sampleBytes = 0;
        for (int offset = 12; offset + 8 <= data.Length;)
        {
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(data[(offset + 4)..]);
            long end = (long)offset + 8 + length;
            if (end > data.Length) throw new InvalidDataException("Обрезанный WAV.");
            var chunk = data.Slice(offset + 8, (int)length);
            if (data.Slice(offset, 4).SequenceEqual("fmt "u8))
            {
                if (format || length < 16 || BinaryPrimitives.ReadUInt16LittleEndian(chunk) != 1 ||
                    BinaryPrimitives.ReadUInt16LittleEndian(chunk[2..]) != 1 ||
                    BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]) != 16000 ||
                    BinaryPrimitives.ReadUInt32LittleEndian(chunk[8..]) != 32000 ||
                    BinaryPrimitives.ReadUInt16LittleEndian(chunk[12..]) != 2 ||
                    BinaryPrimitives.ReadUInt16LittleEndian(chunk[14..]) != 16)
                    throw new InvalidDataException("Нужен PCM 16 бит, 16 кГц, моно.");
                format = true;
            }
            if (data.Slice(offset, 4).SequenceEqual("data"u8))
            {
                if (samples || length < 3200 || length > 1920000 || length % 2 != 0)
                    throw new InvalidDataException("Длительность записи должна быть от 0,1 до 60 секунд.");
                samples = true; sampleBytes = length;
            }
            offset = checked((int)(end + (length & 1)));
        }
        if (!format || !samples) throw new InvalidDataException("Нет звуковых данных WAV.");
        return sampleBytes / 32000.0;
    }
}
