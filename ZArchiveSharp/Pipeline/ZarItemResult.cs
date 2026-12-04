using System.Diagnostics.CodeAnalysis;

namespace ZArchiveSharp.Pipeline;

/// <summary>Result of one batch item, including byte/file counts.</summary>
[SuppressMessage("ReSharper", "NotAccessedPositionalProperty.Global",
    Justification = "Public model properties are part of the documented API surface.")]
public sealed record ZarItemResult(
    string SourcePath,
    string? DestinationPath,
    ZarItemStatus Status,
    string? ErrorMessage = null,
    long FilesProcessed = 0,
    long BytesProcessed = 0);