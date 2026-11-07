using BenchmarkDotNet.Attributes;
using ZArchiveSharp.Pipeline;

namespace ZArchiveSharp.Benchmarks;

/// <summary>
/// Reader-side ZAR benchmarks: open cost, mount-style enumeration, random and
/// cross-block reads, entry streams, and sequential vs parallel disk extraction.
/// Fixtures are deterministic and cover the multi-offset-record path.
/// </summary>
[MemoryDiagnoser]
[MinIterationCount(5)]
[MaxIterationCount(20)]
public class ZarReaderBenchmarks
{
    private const int BlockSize = ZArchiveCommon.CompressedBlockSize;

    private string[] _names = null!;
    private string[] _paths = null!;
    private byte[] _archive = null!;
    private string _archivePath = null!;
    private string _extractRoot = null!;
    private int[] _randomOffsets = null!;

    /// <summary>Packs the mixed archive and writes one temp copy for the path-based APIs.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _names = ["text0.bin", "text1.bin", "random.bin", "hetero.bin", "multi.bin"];
        _paths = ["/dir/text0.bin", "/dir/text1.bin", "/dir/deep/random.bin", "/hetero.bin", "/multi.bin"];
        _archive = PackToArray();
        _archivePath = Path.Combine(Path.GetTempPath(), $"zarbench_{Guid.NewGuid():N}.zar");
        File.WriteAllBytes(_archivePath, _archive);
        _extractRoot = Path.Combine(Path.GetTempPath(), $"zarbench_out_{Guid.NewGuid():N}");

        var random = new Random(0x5EED2026);
        _randomOffsets = new int[64];
        for (var i = 0; i < _randomOffsets.Length; i++)
        {
            _randomOffsets[i] = random.Next(0, 2 * BlockSize);
        }
    }

    private byte[] PackToArray()
    {
        using var ms = new MemoryStream();
        using (var writer = new ZArchiveWriter(ms))
        {
            writer.MakeDir("dir", recursive: true);
            writer.MakeDir("dir/deep", recursive: true);

            writer.StartNewFile("dir/text0.bin");
            writer.AppendData(BenchmarkCorpus.CycleTextAt(BlockSize, 0));
            writer.StartNewFile("dir/text1.bin");
            writer.AppendData(BenchmarkCorpus.CycleTextAt(BlockSize, 37));
            writer.StartNewFile("dir/deep/random.bin");
            writer.AppendData(BenchmarkCorpus.Random(BlockSize * 2, 0xA41C));
            writer.StartNewFile("hetero.bin");
            writer.AppendData(BenchmarkCorpus.Hetero64());

            // 17 blocks: crosses the 16-entry CompressionOffsetRecord boundary.
            writer.StartNewFile("multi.bin");
            writer.AppendData(BenchmarkCorpus.CycleTextAt(17 * BlockSize, 11));
            writer.Finalize();
        }

        return ms.ToArray();
    }

    /// <summary>Opens the archive from a byte array.</summary>
    [Benchmark]
    public long Open_ByteArray()
    {
        using var reader = ZArchiveReader.TryOpen(_archive);
        return reader?.EntryCount ?? 0;
    }

    /// <summary>Opens the archive from a shareable memory stream.</summary>
    [Benchmark]
    public long Open_Stream()
    {
        using var stream = new MemoryStream(_archive, writable: false);
        using var reader = ZArchiveReader.TryOpen(stream, leaveOpen: true);
        return reader?.EntryCount ?? 0;
    }

    /// <summary>Opens the archive from disk.</summary>
    [Benchmark]
    public long Open_Path()
    {
        using var reader = ZArchiveReader.TryOpen(_archivePath);
        return reader?.EntryCount ?? 0;
    }

    /// <summary>Walks every mount-visible node with the node-handle API.</summary>
    [Benchmark]
    public long Enumerate_MountTree()
    {
        using var reader = ZArchiveReader.TryOpen(_archive)!;
        var visited = 0;
        var pending = new Stack<uint>();
        pending.Push(ZArchiveReader.RootNode);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            var count = reader.GetDirEntryCount(node);
            for (uint i = 0; i < count; i++)
            {
                if (!reader.TryGetDirEntry(node, i, out var child, out var entry)) continue;
                visited++;
                if (entry.IsDirectory) pending.Push(child);
            }
        }

        return visited;
    }

    /// <summary>Resolves every benchmark file path.</summary>
    [Benchmark]
    public long LookUp_All()
    {
        using var reader = ZArchiveReader.TryOpen(_archive)!;
        long total = 0;
        foreach (var path in _paths)
        {
            total += reader.LookUp(path);
        }

        return total;
    }

    /// <summary>Reads every file into memory.</summary>
    [Benchmark]
    public long ReadFile_All()
    {
        using var reader = ZArchiveReader.TryOpen(_archive)!;
        long total = 0;
        foreach (var path in _paths)
        {
            total += reader.ReadFile(reader.LookUp(path)).Length;
        }

        return total;
    }

    /// <summary>Reads 4 KiB at deterministic offsets in the shared text block.</summary>
    [Benchmark]
    public long ReadRandom_4K()
    {
        using var reader = ZArchiveReader.TryOpen(_archive)!;
        var node = reader.LookUp("/dir/text0.bin");
        var buffer = new byte[4096];
        long total = 0;
        foreach (var offset in _randomOffsets)
        {
            total += (long)reader.ReadFromFile(node, (ulong)(offset % BlockSize), buffer);
        }

        return total;
    }

    /// <summary>Reads 4 KiB spanning two 64 KiB blocks of a multi-block file.</summary>
    [Benchmark]
    public long ReadRandom_CrossBlock()
    {
        using var reader = ZArchiveReader.TryOpen(_archive)!;
        var node = reader.LookUp("/multi.bin");
        var buffer = new byte[4096];
        long total = 0;
        foreach (var offset in _randomOffsets)
        {
            var position = (ulong)(BlockSize - 2048 + (offset % 4096));
            total += (long)reader.ReadFromFile(node, position, buffer);
        }

        return total;
    }

    /// <summary>Reads a multi-offset-record file with a cold single-block cache.</summary>
    [Benchmark]
    public long ReadRandom_MultiRecord_ColdCache()
    {
        var options = new ZArchiveReaderOptions { CacheBlockCount = 1 };
        using var reader = ZArchiveReader.TryOpen(_archive, options)!;
        var node = reader.LookUp("/multi.bin");
        var buffer = new byte[4096];
        long total = 0;
        foreach (var offset in _randomOffsets)
        {
            var position = (ulong)((offset % 17) * BlockSize);
            total += (long)reader.ReadFromFile(node, position, buffer);
        }

        return total;
    }

    /// <summary>Reads the shared text file sequentially through an entry stream.</summary>
    [Benchmark]
    public long OpenRead_Sequential()
    {
        using var reader = ZArchiveReader.TryOpen(_archive)!;
        using var stream = reader.OpenRead(reader.LookUp("/dir/text0.bin"));
        var buffer = new byte[8192];
        long total = 0;
        int read;
        while ((read = stream.Read(buffer)) > 0)
        {
            total += read;
        }

        return total;
    }

    /// <summary>Performs random seeks and reads through an entry stream.</summary>
    [Benchmark]
    public long EntryStream_SeekRandom()
    {
        using var reader = ZArchiveReader.TryOpen(_archive)!;
        using var stream = reader.OpenRead(reader.LookUp("/dir/text0.bin"));
        var buffer = new byte[1024];
        long total = 0;
        foreach (var offset in _randomOffsets)
        {
            stream.Seek(offset % BlockSize, SeekOrigin.Begin);
            total += stream.Read(buffer);
        }

        return total;
    }

    /// <summary>Extracts the archive to disk with one worker.</summary>
    [Benchmark]
    public long Extract_Pipeline_Sequential()
    {
        var output = Path.Combine(_extractRoot, "seq");
        try
        {
            ZarPipeline.Extract(_archivePath, output, new ZarPipelineOptions { MaxDegreeOfParallelism = 1 });
            return Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        }
        finally
        {
            TryDelete(output);
        }
    }

    /// <summary>Extracts the archive to disk with four workers.</summary>
    [Benchmark]
    public long Extract_Pipeline_Parallel()
    {
        var output = Path.Combine(_extractRoot, "par");
        try
        {
            ZarPipeline.Extract(_archivePath, output, new ZarPipelineOptions { MaxDegreeOfParallelism = 4 });
            return Directory.EnumerateFiles(output, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
        }
        finally
        {
            TryDelete(output);
        }
    }

    /// <summary>Removes the temporary archive and extraction root.</summary>
    [GlobalCleanup]
    public void Cleanup()
    {
        TryDelete(_archivePath);
        TryDeleteDirectory(_extractRoot);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
            // Best-effort benchmark cleanup.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort benchmark cleanup.
        }
    }
}
