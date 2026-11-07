using System.Text;
using ZArchiveSharp.Zstd;

namespace ZArchiveSharp.Fuzz;

/// <summary>Deterministic, copyright-free ZAR archives used as mutation seeds.</summary>
internal static class Fixtures
{
    private const int BlockSize = ZArchiveCommon.CompressedBlockSize;

    /// <summary>
    /// Builds a mixed archive that crosses the 16-entry offset-record boundary:
    /// compressed text, incompressible raw blocks, nested directories, an empty
    /// file and an unaligned file start.
    /// </summary>
    public static byte[] BuildMixed(int seed)
    {
        var random = new Random(seed);
        using var stream = new MemoryStream();
        using (var writer = new ZArchiveWriter(stream))
        {
            writer.MakeDir("dir", recursive: true);
            writer.MakeDir("dir/deep", recursive: true);
            writer.StartNewFile("empty.bin");

            writer.StartNewFile("tiny.txt");
            writer.AppendData("fuzz"u8);

            writer.StartNewFile("dir/text.bin");
            writer.AppendData(PatternText((3 * BlockSize) + 17));

            writer.StartNewFile("dir/deep/random.bin");
            var raw = new byte[(17 * BlockSize) + 123];
            random.NextBytes(raw);
            writer.AppendData(raw);

            writer.Finalize();
        }

        return stream.ToArray();
    }

    /// <summary>Builds an archive with a compressed name table and a very long file name.</summary>
    public static byte[] BuildLongName(int seed)
    {
        using var stream = new MemoryStream();
        using (var writer = new ZArchiveWriter(stream))
        {
            writer.MakeDir("long", recursive: true);
            writer.StartNewFile("long/" + new string('a', 300) + ".bin");
            writer.AppendData(PatternText(BlockSize));
            writer.Finalize();
        }

        return stream.ToArray();
    }

    /// <summary>Builds a dictionary-compressed archive with checksummed frames.</summary>
    public static (byte[] Data, ZstdDictionary Dictionary) BuildDictionary(int seed)
    {
        ZstdDictionary dictionary = ZstdDictionary.FromRawPrefix(PatternText(8192));
        using var stream = new MemoryStream();
        using (var writer = new ZArchiveWriter(stream,
                   new ZstdCompressor(new ZstdCompressionOptions
                   {
                       Level = 6,
                       ChecksumFlag = true,
                       Dictionary = dictionary
                   })))
        {
            writer.StartNewFile("dict.txt");
            writer.AppendData(PatternText(200_000));
            writer.StartNewFile("empty.bin");
            writer.Finalize();
        }

        return (stream.ToArray(), dictionary);
    }

    /// <summary>Builds a small pattern-heavy archive for frequent extraction checks.</summary>
    public static byte[] BuildSmall(int seed)
    {
        using var stream = new MemoryStream();
        using (var writer = new ZArchiveWriter(stream))
        {
            writer.MakeDir("a", recursive: true);
            writer.StartNewFile("a/text.txt");
            writer.AppendData(PatternText(12_345));
            writer.StartNewFile("a/empty.bin");
            writer.Finalize();
        }

        return stream.ToArray();
    }

    private static byte[] PatternText(int length)
    {
        const string phrase = "The quick brown fox jumps over the lazy dog. 0123456789\n";
        var builder = new StringBuilder(length);
        while (builder.Length < length)
        {
            builder.Append(phrase);
        }

        return Encoding.ASCII.GetBytes(builder.ToString(0, length));
    }
}
