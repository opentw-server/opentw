using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OpenTW.Core;

namespace OpenTW.Data;

public sealed record ClientMapArtifact(
    string GameKey,
    Guid UniverseId,
    string TopologyHash,
    int SectorCount,
    string Path,
    long CompressedLength,
    string ContentDigest,
    DateTimeOffset GeneratedAtUtc);

public static class ClientMapArtifactBuilder
{
    public const string Schema = "https://opentw.org/schemas/topology/v1";
    public const int DefaultChunkSize = 4096;

    public static async Task<ClientMapArtifact> BuildAsync(
        OpenTwGame game,
        string artifactDirectory,
        TimeProvider? timeProvider = null,
        int chunkSize = DefaultChunkSize,
        CancellationToken cancellationToken = default,
        OpenTwTopologySnapshot? topology = null)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentException.ThrowIfNullOrWhiteSpace(artifactDirectory);
        if (chunkSize is < 1 or > 65536)
        {
            throw new ArgumentOutOfRangeException(nameof(chunkSize));
        }

        Directory.CreateDirectory(artifactDirectory);
        topology ??= game.CaptureTopology();
        var topologyHash = ComputeTopologyHash(topology.Rows);
        var generatedAtUtc = (timeProvider ?? TimeProvider.System).GetUtcNow();
        var fileName = GetFileName(game.Key, game.UniverseId, topology.Revision, topologyHash);
        var finalPath = System.IO.Path.Combine(artifactDirectory, fileName);
        var temporaryPath = finalPath + $".{Guid.NewGuid():N}.tmp";

        try
        {
            await using (var file = new FileStream(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                1024 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await using (var gzip = new GZipStream(file, CompressionLevel.SmallestSize, leaveOpen: true))
                {
                    await WriteRecordAsync(gzip, new
                    {
                        type = "manifest",
                        schema = Schema,
                        gameKey = game.Key,
                        universeId = game.UniverseId,
                        topologyHash,
                        sectorCount = game.SectorCount,
                        directed = true,
                        maximumWarpsPerSector = 6,
                        chunkSize,
                        generatedAtUtc
                    }, cancellationToken);

                    var rows = new List<long[]>(chunkSize);
                    long firstSector = 1;
                    foreach (var row in topology.Rows)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (rows.Count == 0)
                        {
                            firstSector = row.SectorId;
                        }

                        rows.Add(row.Warps.ToArray());
                        if (rows.Count < chunkSize)
                        {
                            continue;
                        }

                        await WriteRecordAsync(gzip, new
                        {
                            type = "warps",
                            firstSector,
                            rows
                        }, cancellationToken);
                        rows = new List<long[]>(chunkSize);
                    }

                    if (rows.Count > 0)
                    {
                        await WriteRecordAsync(gzip, new
                        {
                            type = "warps",
                            firstSector,
                            rows
                        }, cancellationToken);
                    }
                }

                await file.FlushAsync(cancellationToken);
                file.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, finalPath, overwrite: true);
            byte[] digestBytes;
            await using (var digestStream = new FileStream(
                finalPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                1024 * 1024,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                digestBytes = await SHA256.HashDataAsync(digestStream, cancellationToken);
            }
            var info = new FileInfo(finalPath);
            return new ClientMapArtifact(
                game.Key,
                game.UniverseId,
                topologyHash,
                game.SectorCount,
                finalPath,
                info.Length,
                $"sha-256=:{Convert.ToBase64String(digestBytes)}:",
                generatedAtUtc);
        }
        catch
        {
            File.Delete(temporaryPath);
            throw;
        }
    }

    public static string ComputeTopologyHash(OpenTwGame game)
    {
        ArgumentNullException.ThrowIfNull(game);
        return ComputeTopologyHash(game.CaptureTopology().Rows);
    }

    public static string GetFileName(string gameKey, Guid universeId, long revision, string topologyHash)
    {
        var suffix = revision == 0 ? "" : topologyHash[7..19];
        return $"{GetFileNamePrefix(gameKey, universeId, revision)}{suffix}.jsonseq.gz";
    }

    public static string GetFileNamePrefix(string gameKey, Guid universeId, long revision) =>
        $"{SanitizeFileName(gameKey)}-{universeId:N}" + (revision == 0 ? "" : $"-r{revision}-");

    public static string ComputeTopologyHash(IEnumerable<OpenTwTopologyRow> rows)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var row in rows)
        {
            byte[] canonical = JsonSerializer.SerializeToUtf8Bytes(
                new object[] { row.SectorId, row.Warps });
            hash.AppendData(canonical);
            hash.AppendData("\n"u8);
        }

        return $"sha256:{Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant()}";
    }

    private static async Task WriteRecordAsync<T>(
        Stream stream,
        T value,
        CancellationToken cancellationToken)
    {
        await stream.WriteAsync(new byte[] { 0x1e }, cancellationToken);
        await JsonSerializer.SerializeAsync(stream, value, cancellationToken: cancellationToken);
        await stream.WriteAsync("\n"u8.ToArray(), cancellationToken);
    }

    private static string SanitizeFileName(string value)
    {
        var invalid = System.IO.Path.GetInvalidFileNameChars().ToHashSet();
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
        {
            builder.Append(invalid.Contains(character) ? '_' : character);
        }

        return builder.ToString();
    }
}
