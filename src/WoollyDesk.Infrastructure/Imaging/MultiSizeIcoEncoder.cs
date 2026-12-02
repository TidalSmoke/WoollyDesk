using System.Buffers.Binary;
using WoollyDesk.Domain.Creator;
using WoollyDesk.Infrastructure.Themes;

namespace WoollyDesk.Infrastructure.Imaging;

/// <summary>
/// 生成 16/24/32/48/64/128/256 七层 PNG 压缩 ICO。
/// 256px 在目录字段中按规范写为 0，不伪造尺寸。
/// </summary>
public sealed class MultiSizeIcoEncoder
{
    public static IReadOnlyList<int> Sizes { get; } = [16, 24, 32, 48, 64, 128, 256];

    public IcoEncodeResult Encode(string normalizedPng, string destinationIco)
    {
        try
        {
            var source = ImageCodec.LoadBgra32(normalizedPng);
            var layers = new List<byte[]>(Sizes.Count);

            foreach (var size in Sizes)
            {
                var resized = source.Resize(size, size);
                layers.Add(ImageCodec.EncodePng(resized));
            }

            var headerSize = 6 + (layers.Count * 16);
            var offset = headerSize;
            var totalSize = headerSize + layers.Sum(static layer => layer.Length);
            var output = new byte[totalSize];

            BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(0, 2), 0);
            BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(2, 2), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(4, 2), (ushort)layers.Count);

            for (var index = 0; index < Sizes.Count; index++)
            {
                var size = Sizes[index];
                var entry = 6 + (index * 16);
                output[entry] = size == 256 ? (byte)0 : (byte)size;
                output[entry + 1] = size == 256 ? (byte)0 : (byte)size;
                output[entry + 2] = 0;
                output[entry + 3] = 0;
                BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(entry + 4, 2), 1);
                BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(entry + 6, 2), 32);
                BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(entry + 8, 4), (uint)layers[index].Length);
                BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(entry + 12, 4), (uint)offset);

                Buffer.BlockCopy(layers[index], 0, output, offset, layers[index].Length);
                offset += layers[index].Length;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destinationIco))!);
            File.WriteAllBytes(destinationIco, output);

            var validation = IcoValidator.Inspect(destinationIco);
            if (!validation.IsValid)
            {
                TryDelete(destinationIco);
                return new IcoEncodeResult(false, validation.Error ?? "ICO 结构校验失败。", []);
            }

            if (!validation.Sizes.SequenceEqual(Sizes))
            {
                TryDelete(destinationIco);
                return new IcoEncodeResult(false, "ICO 图层尺寸与预期不一致。", validation.Sizes);
            }

            return new IcoEncodeResult(true, null, validation.Sizes);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException)
        {
            TryDelete(destinationIco);
            return new IcoEncodeResult(false, ex.Message, []);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
            // 清理失败不影响调用方获得错误结果。
        }
    }
}