using System.Runtime.CompilerServices;
using Microsoft.Extensions.Options;

namespace RagService.Core.Documents;

public sealed class DocumentSourceOptions
{
    public const string SectionName = "Documents";

    /// <summary>Folder to ingest. Relative paths are resolved against the current directory (the API resolves
    /// them against its content root instead).</summary>
    public string Path { get; set; } = "data/documents";

    public string[] SearchPatterns { get; set; } = ["*.md", "*.txt"];
}

/// <summary>
/// Loads UTF-8 text/markdown files under a folder (recursively). The source id is the path relative to that
/// folder with '/' separators, so it is stable across machines and operating systems.
/// </summary>
public sealed class FileSystemDocumentLoader(IOptions<DocumentSourceOptions> options) : IDocumentLoader
{
    public async IAsyncEnumerable<SourceDocument> LoadAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var root = System.IO.Path.GetFullPath(options.Value.Path);
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"Document folder not found: {root}");

        var files = options.Value.SearchPatterns
            .SelectMany(pattern => Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.Ordinal);

        foreach (var file in files)
        {
            var content = await File.ReadAllTextAsync(file, cancellationToken);
            var sourceId = System.IO.Path.GetRelativePath(root, file).Replace('\\', '/');
            yield return new SourceDocument(sourceId, ExtractTitle(content, file), content);
        }
    }

    /// <summary>First markdown H1 (<c># Title</c>) if present, otherwise the file name.</summary>
    internal static string ExtractTitle(string content, string filePath)
    {
        using var reader = new StringReader(content);
        while (reader.ReadLine() is { } line)
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
                continue;
            if (trimmed.StartsWith("# ", StringComparison.Ordinal))
                return trimmed[2..].Trim();
            break;
        }
        return System.IO.Path.GetFileNameWithoutExtension(filePath);
    }
}
