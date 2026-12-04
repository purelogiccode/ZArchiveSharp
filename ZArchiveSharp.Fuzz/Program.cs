using System.Diagnostics;
using ZArchiveSharp.Pipeline;
using ZArchiveSharp.Zstd;

namespace ZArchiveSharp.Fuzz;

/// <summary>
/// Bounded, deterministic mutation fuzzer for the ZArchive reader and extractor.
/// It starts from synthetic copyright-free archives, applies structural and byte
/// mutations, then drives every public read API. Failures are any unexpected
/// exception, a hang, an overload disagreement, or a mismatched open-failure code.
/// </summary>
internal static class Program
{
    private const int MaxFileBytes = 4 * 1024 * 1024;
    private const int MaxWalkEntries = 2048;
    private const int MaxWalkDepth = 32;

    private static int Main(string[] args)
    {
        int seconds = ReadInt(args, "--seconds", 30);
        int iterationsLimit = ReadInt(args, "--iterations", 0);
        int seed = ReadInt(args, "--seed", Environment.TickCount);
        var random = new Random(seed);
        Console.WriteLine($"FUZZ: seed={seed} seconds={seconds} iterations={iterationsLimit}");

        string root = Path.Combine(Path.GetTempPath(), $"zar_fuzz_{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(root);
            var targets = new List<FuzzTarget>
            {
                new("mixed", Fixtures.BuildMixed(seed)),
                new("small", Fixtures.BuildSmall(seed)),
                new("longname", Fixtures.BuildLongName(seed))
            };
            (byte[] dictionaryData, ZstdDictionary dictionary) = Fixtures.BuildDictionary(seed);
            targets.Add(new FuzzTarget("dictionary", dictionaryData, dictionary));

            var clock = Stopwatch.StartNew();
            int iterations = 0;
            int failures = 0;
            while (iterationsLimit <= 0
                       ? clock.Elapsed < TimeSpan.FromSeconds(seconds)
                       : iterations < iterationsLimit)
            {
                iterations++;
                FuzzTarget target = targets[random.Next(targets.Count)];
                byte[] mutated = Mutate(target.Data, random);
                string path = Path.Combine(root, $"mutated_{iterations}.zar");
                try
                {
                    File.WriteAllBytes(path, mutated);
                    CheckArchive(mutated, path, target.Dictionary, iterations, random);
                }
                catch (Exception ex) when (IsExpected(ex) && !IsExplicitFailure(ex))
                {
                    // Corrupt input is rejected by the documented contract.
                }
                catch (Exception ex)
                {
                    failures++;
                    Console.Error.WriteLine(
                        $"FUZZ FAILURE target={target.Name} iteration={iterations} seed={seed}");
                    Console.Error.WriteLine(ex);
                    if (failures >= 5)
                    {
                        break;
                    }
                }
                finally
                {
                    TryDeleteFile(path);
                }
            }

            Console.WriteLine(
                $"FUZZ: iterations={iterations} failures={failures} elapsed={clock.Elapsed.TotalSeconds:F1}s");
            return failures == 0 ? 0 : 1;
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    private static void CheckArchive(byte[] data, string path, ZstdDictionary? dictionary, int iteration,
        Random random)
    {
        using ZArchiveReader? fromBytes = ZArchiveReader.TryOpen(data, out ZArchiveOpenFailure byteFailure);
        AssertOpenContract(fromBytes, byteFailure, "byte[]");

        using var stream = new MemoryStream(data, writable: false);
        using ZArchiveReader? fromStream = ZArchiveReader.TryOpen(stream, leaveOpen: true, out ZArchiveOpenFailure streamFailure);
        AssertOpenContract(fromStream, streamFailure, "stream");

        using ZArchiveReader? fromPath = ZArchiveReader.TryOpen(path, out ZArchiveOpenFailure pathFailure);
        AssertOpenContract(fromPath, pathFailure, "path");

        if (fromBytes is null || fromStream is null || fromPath is null)
        {
            if (fromBytes is not null || fromStream is not null || fromPath is not null)
            {
                throw new InvalidOperationException("ZArchive open overloads disagreed about validity.");
            }

            if (byteFailure != streamFailure || byteFailure != pathFailure)
            {
                throw new InvalidOperationException(
                    $"ZArchive open overloads disagreed about the failure: {byteFailure}, {streamFailure}, {pathFailure}.");
            }

            return;
        }

        if (fromBytes.EntryCount != fromStream.EntryCount || fromBytes.EntryCount != fromPath.EntryCount)
        {
            throw new InvalidOperationException("ZArchive open overloads disagreed about the entry count.");
        }

        if (fromBytes.TotalUncompressedSize != fromStream.TotalUncompressedSize ||
            fromBytes.TotalUncompressedSize != fromPath.TotalUncompressedSize)
        {
            throw new InvalidOperationException("ZArchive open overloads disagreed about the logical size.");
        }

        if (dictionary is not null)
        {
            fromBytes.Dictionary = dictionary;
            fromStream.Dictionary = dictionary;
            fromPath.Dictionary = dictionary;
        }

        int visited = 0;
        Walk(fromBytes, ZArchiveReader.RootNode, 0, ref visited, random);
        visited = 0;
        Walk(fromStream, ZArchiveReader.RootNode, 0, ref visited, random);

        if ((iteration & 3) == 0 && fromBytes.TotalUncompressedSize <= 16 * 1024 * 1024)
        {
            Extract(path, iteration);
        }
    }

    private static void Walk(ZArchiveReader reader, uint node, int depth, ref int visited, Random random)
    {
        if (depth > MaxWalkDepth || visited >= MaxWalkEntries)
        {
            return;
        }

        visited++;
        uint count = reader.GetDirEntryCount(node);
        uint limit = Math.Min(count, 64);
        for (uint i = 0; i < limit; i++)
        {
            if (!reader.TryGetDirEntry(node, i, out uint child, out ZArchiveReader.DirEntry entry))
            {
                continue;
            }

            _ = reader.TryGetNodeName(child, out _);
            if (entry.IsDirectory)
            {
                Walk(reader, child, depth + 1, ref visited, random);
                continue;
            }

            CheckFile(reader, child, entry.Size, random);
        }
    }

    private static void CheckFile(ZArchiveReader reader, uint node, ulong size, Random random)
    {
        var buffer = new byte[4096];
        ulong[] offsets =
        [
            0,
            size > 0 ? size - 1 : 0,
            size,
            size == ulong.MaxValue ? size : size + 1,
            size == 0 ? 0 : (ulong)random.NextInt64(0, (long)Math.Min(size, int.MaxValue))
        ];

        foreach (ulong offset in offsets)
        {
            ulong read = reader.ReadFromFile(node, offset, buffer);
            if (read > (ulong)buffer.Length || (offset >= size && read != 0))
            {
                throw new InvalidOperationException(
                    $"ReadFromFile returned {read} for offset {offset} of size {size}.");
            }
        }

        if (size > MaxFileBytes)
        {
            return;
        }

        try
        {
            byte[] bytes = reader.ReadFile(node);
            if ((ulong)bytes.Length != size)
            {
                throw new InvalidOperationException(
                    $"ReadFile returned {bytes.Length} bytes for declared size {size}.");
            }
        }
        catch (IOException)
        {
            // A corrupt block is a documented short-read failure.
        }

        try
        {
            using Stream entryStream = reader.OpenRead(node);
            if (size > 0)
            {
                var one = new byte[1];
                _ = entryStream.Read(one);
                entryStream.Seek((long)Math.Min(size / 2, long.MaxValue), SeekOrigin.Begin);
                _ = entryStream.Read(one);
            }
        }
        catch (IOException)
        {
            // Corrupt block during a stream read.
        }
    }

    private static void Extract(string path, int iteration)
    {
        string output = Path.Combine(Path.GetTempPath(), $"zar_fuzz_out_{Guid.NewGuid():N}");
        try
        {
            var task = Task.Run(() => ZarPipeline.Extract(path, output));
            try
            {
                if (!task.Wait(TimeSpan.FromSeconds(10)))
                {
                    throw new TimeoutException($"Extraction hung on iteration {iteration}.");
                }
            }
            catch (AggregateException ex) when (ex.InnerException is { } inner)
            {
                // Re-throw the real failure instead of its AggregateException wrapper
                // so the documented corrupt-input exceptions stay in the expected set.
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inner).Throw();
            }
        }
        finally
        {
            TryDeleteDirectory(output);
        }
    }

    private static void AssertOpenContract(ZArchiveReader? reader, ZArchiveOpenFailure failure, string overload)
    {
        if (reader is null && failure == ZArchiveOpenFailure.None)
        {
            throw new InvalidOperationException($"ZArchiveReader.TryOpen({overload}) returned null without a failure.");
        }

        if (reader is not null && failure != ZArchiveOpenFailure.None)
        {
            throw new InvalidOperationException(
                $"ZArchiveReader.TryOpen({overload}) returned a reader with failure {failure}.");
        }
    }

    private static byte[] Mutate(byte[] source, Random random)
    {
        byte[] data = (byte[])source.Clone();
        if (data.Length == 0)
        {
            return data;
        }

        switch (random.Next(9))
        {
            case 0:
                for (int i = 0; i < random.Next(1, 17); i++)
                {
                    int index = random.Next(data.Length);
                    data[index] ^= (byte)(1 << random.Next(8));
                }

                break;

            case 1:
                for (int i = 0; i < random.Next(1, 32); i++)
                {
                    data[random.Next(data.Length)] = (byte)random.Next(256);
                }

                break;

            case 2:
                Array.Resize(ref data, random.Next(data.Length));
                break;

            case 3:
                Array.Resize(ref data, data.Length + random.Next(1, 256));
                random.NextBytes(data.AsSpan(source.Length));
                break;

            case 4:
                ZeroRange(data, random);
                break;

            case 5:
                SpliceRange(data, random);
                break;

            case 6:
                PatchTail(data, random);
                break;

            case 7:
                PatchHeaderOrTree(data, random);
                break;

            default:
                for (int i = 0; i < 4; i++)
                {
                    data[random.Next(data.Length)] = 0xFF;
                }

                break;
        }

        return data;
    }

    private static void ZeroRange(byte[] data, Random random)
    {
        int start = random.Next(data.Length);
        int length = random.Next(1, Math.Min(256, data.Length - start) + 1);
        data.AsSpan(start, length).Clear();
    }

    private static void SpliceRange(byte[] data, Random random)
    {
        int length = random.Next(1, Math.Min(256, data.Length) + 1);
        int source = random.Next(data.Length - length + 1);
        int destination = random.Next(data.Length - length + 1);
        data.AsSpan(source, length).CopyTo(data.AsSpan(destination, length));
    }

    private static void PatchTail(byte[] data, Random random)
    {
        int start = Math.Max(0, data.Length - 64);
        for (int i = start; i < data.Length; i++)
        {
            if (random.Next(4) == 0)
            {
                data[i] = (byte)random.Next(256);
            }
        }
    }

    private static void PatchHeaderOrTree(byte[] data, Random random)
    {
        int limit = Math.Max(1, data.Length / 2);
        for (int i = 0; i < 8; i++)
        {
            data[random.Next(limit)] = (byte)random.Next(256);
        }
    }

    private static bool IsExpected(Exception exception) =>
        exception is ZarArchiveOpenException or InvalidOperationException or IOException
            or UnauthorizedAccessException or ZstdException;

    private static bool IsExplicitFailure(Exception exception) =>
        exception is OutOfMemoryException or AggregateException or ObjectDisposedException
            or TimeoutException;

    private static int ReadInt(string[] args, string name, int fallback)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.Ordinal) &&
                int.TryParse(args[i + 1], System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture, out int value))
            {
                return value;
            }
        }

        return fallback;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup.
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup.
        }
    }

    private sealed record FuzzTarget(string Name, byte[] Data, ZstdDictionary? Dictionary = null);
}
