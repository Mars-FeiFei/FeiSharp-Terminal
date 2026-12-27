using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.IO.Compression;
using System.Text;

namespace FeiSharp8._5RuntimeSdk;

internal sealed class FarEntry
{
    public string Path { get; set; } = string.Empty;
    public long Size { get; set; }
    public string Content { get; set; } = string.Empty;
}

/// <summary>
/// FeiSharp Archive (.far): a JSON document whose source payload is a
/// gzip-compressed, base64-encoded JSON array. The outer object stays readable
/// so the browser can show metadata before decompressing anything.
/// </summary>
internal static class FarPackage
{
    public const string FormatName = "FeiSharpArchive";
    public const int FormatVersion = 1;
    public const string CompressionName = "gzip-base64";
    public const string FileExtension = ".far";

    // A shared archive is inlined in community.json, so keep it reasonably small.
    public const int MaxSharedChars = 600_000;
    private const long MaxSingleFileBytes = 512 * 1024;
    private const long MaxTotalBytes = 2 * 1024 * 1024;

    private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "out", "bin", "obj", ".git", ".svn", ".hg", ".vs", ".vscode", ".idea",
        "node_modules", ".workbuddy", "packages", "TestResults", "publish",
        "dist", "build", "__pycache__", ".pytest_cache", "coverage", "artifacts"
    };

    private static readonly HashSet<string> IgnoredExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".far", ".exe", ".dll", ".pdb", ".cache", ".log", ".user", ".suo",
        ".bin", ".zip", ".7z", ".rar", ".gz", ".png", ".jpg", ".jpeg", ".gif",
        ".bmp", ".ico", ".pdf", ".nupkg", ".snk", ".vsix", ".mp3", ".mp4",
        ".wav", ".ttf", ".otf", ".woff", ".woff2", ".db", ".sqlite", ".obj", ".lib"
    };

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".cs", ".fsc", ".fsc1", ".feiproj", ".feiform", ".csproj", ".fsproj", ".vbproj",
        ".sln", ".props", ".targets", ".json", ".md", ".txt", ".xml", ".config",
        ".manifest", ".resx", ".editorconfig", ".html", ".htm", ".css", ".js", ".ts",
        ".jsx", ".tsx", ".py", ".fs", ".fsx", ".vb", ".cpp", ".h", ".hpp", ".c",
        ".java", ".xaml", ".axaml", ".yml", ".yaml", ".toml", ".ini", ".sh", ".bat",
        ".ps1", ".sql", ".svg", ".razor", ".cshtml", ".gitignore", ".gitattributes",
        ".lock", ".csv", ".rtf", ".lua", ".go", ".rs", ".kt", ".swift", ".php", ".rb"
    };

    private static readonly HashSet<string> TextFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "dockerfile", "makefile", "license", "readme", "changelog", "notice",
        ".gitignore", ".gitattributes", ".editorconfig", "cmakelists.txt"
    };

    public static JObject CreateFromDirectory(string directory, string createdBy)
    {
        string root = Path.GetFullPath(directory);
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"Directory not found: {root}");

        var entries = new List<FarEntry>();
        long total = 0;
        foreach (string file in EnumerateFiles(root).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            var info = new FileInfo(file);
            if (info.Length > MaxSingleFileBytes) continue;

            byte[] bytes;
            try { bytes = File.ReadAllBytes(file); }
            catch { continue; }
            if (bytes.Length == 0 || Array.IndexOf(bytes, (byte)0) >= 0) continue;

            string content;
            try { content = Encoding.UTF8.GetString(bytes); }
            catch { continue; }

            total += info.Length;
            if (total > MaxTotalBytes) break;

            entries.Add(new FarEntry
            {
                Path = Path.GetRelativePath(root, file).Replace('\\', '/'),
                Size = info.Length,
                Content = content
            });
        }

        return Build(Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar)), createdBy, entries);
    }

    private static IEnumerable<string> EnumerateFiles(string root)
    {
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            string current = stack.Pop();
            string[] files;
            string[] dirs;
            try
            {
                files = Directory.GetFiles(current);
                dirs = Directory.GetDirectories(current);
            }
            catch { continue; }

            foreach (string file in files)
            {
                if (IsIncluded(file)) yield return file;
            }
            foreach (string dir in dirs)
            {
                string name = Path.GetFileName(dir);
                if (!IgnoredDirectories.Contains(name)) stack.Push(dir);
            }
        }
    }

    private static bool IsIncluded(string file)
    {
        string name = Path.GetFileName(file);
        string ext = Path.GetExtension(file);
        if (IgnoredExtensions.Contains(ext)) return false;
        if (TextFileNames.Contains(name)) return true;
        if (ext.Length == 0) return false;
        return TextExtensions.Contains(ext);
    }

    public static JObject Build(string name, string createdBy, List<FarEntry> entries)
    {
        var payloadArray = new JArray();
        foreach (FarEntry entry in entries)
        {
            payloadArray.Add(new JObject
            {
                ["path"] = entry.Path,
                ["size"] = entry.Size,
                ["content"] = entry.Content
            });
        }

        long totalSize = entries.Sum(e => e.Size);
        return new JObject
        {
            ["format"] = FormatName,
            ["version"] = FormatVersion,
            ["name"] = string.IsNullOrWhiteSpace(name) ? "FeiSharpProject" : name,
            ["createdBy"] = createdBy,
            ["createdAt"] = DateTimeOffset.UtcNow.ToString("O"),
            ["compression"] = CompressionName,
            ["fileCount"] = entries.Count,
            ["totalSize"] = totalSize,
            ["payload"] = Compress(payloadArray.ToString(Formatting.None))
        };
    }

    public static string ToText(JObject archive) => archive.ToString(Formatting.Indented);

    public static bool TryRead(string text, out JObject header, out List<FarEntry> files, out string error)
    {
        header = new JObject();
        files = new List<FarEntry>();
        error = string.Empty;
        try
        {
            JObject doc = JObject.Parse(text);
            header = doc;
            if (doc.Value<string>("format") != FormatName)
            {
                error = "Not a FeiSharp .far archive.";
                return false;
            }

            if (doc["payload"] != null)
            {
                string raw = Decompress(doc.Value<string>("payload") ?? string.Empty);
                JArray array = JArray.Parse(raw);
                foreach (JObject item in array.OfType<JObject>())
                {
                    files.Add(new FarEntry
                    {
                        Path = item.Value<string>("path") ?? string.Empty,
                        Size = item.Value<long>("size"),
                        Content = item.Value<string>("content") ?? string.Empty
                    });
                }
            }
            else if (doc["files"] is JArray plain)
            {
                foreach (JObject item in plain.OfType<JObject>())
                {
                    files.Add(new FarEntry
                    {
                        Path = item.Value<string>("path") ?? string.Empty,
                        Size = item.Value<long>("size"),
                        Content = item.Value<string>("content") ?? string.Empty
                    });
                }
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
    /// <summary>Writes all entries under <paramref name="targetDirectory"/> (created if missing).</summary>
    /// <returns>The directory path written to.</returns>
    public static string ExtractToDirectory(List<FarEntry> files, string targetDirectory)
    {
        if (files == null || files.Count == 0)
            throw new InvalidOperationException("Archive contains no files.");

        string root = Path.GetFullPath(targetDirectory);
        Directory.CreateDirectory(root);

        foreach (FarEntry entry in files)
        {
            // Guard against path traversal (e.g. "../evil.txt") and absolute paths.
            string relative = (entry.Path ?? string.Empty)
                .Replace('\\', '/')
                .TrimStart('/');

            if (relative.Length == 0) continue;
            if (relative.Split('/').Any(p => p == ".."))
                throw new InvalidOperationException(
                    $"Unsafe path in archive: {entry.Path}");

            string dest = Path.GetFullPath(Path.Combine(root, relative));
            if (!dest.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
                !string.Equals(dest, root, StringComparison.Ordinal))
                throw new InvalidOperationException(
                    $"Path escapes target directory: {entry.Path}");

            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            File.WriteAllText(dest, entry.Content ?? string.Empty, new UTF8Encoding(false));
        }

        return root;
    }

    /// <summary>Reads a .far file and extracts it to a folder named after the archive.</summary>
    public static string ExtractToDirectory(string farPath)
    {
        string text = File.ReadAllText(farPath);
        if (!TryRead(text, out JObject header, out List<FarEntry> files, out string error))
            throw new InvalidOperationException($"Invalid archive: {error}");

        string baseName = Path.GetFileNameWithoutExtension(farPath);
        if (string.IsNullOrWhiteSpace(baseName)) baseName = "FeiSharpProject";

        string outputDir = Path.Combine(
            Path.GetDirectoryName(Path.GetFullPath(farPath)) ?? Directory.GetCurrentDirectory(),
            SanitizeFolderName(baseName));

        return ExtractToDirectory(files, outputDir);
    }

    private static string SanitizeFolderName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "FeiSharpProject" : name.Trim();
    }
    public static JObject CreateAttachment(string farText, string name)
    {
        TryRead(farText, out JObject header, out List<FarEntry> files, out _);
        return new JObject
        {
            ["name"] = name,
            ["size"] = farText.Length,
            ["fileCount"] = files.Count,
            ["archiveName"] = header.Value<string>("name") ?? name,
            ["createdAt"] = DateTimeOffset.UtcNow.ToString("O"),
            ["far"] = farText
        };
    }

    public static string Compress(string text)
    {
        byte[] raw = Encoding.UTF8.GetBytes(text);
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            gzip.Write(raw, 0, raw.Length);
        }
        return Convert.ToBase64String(output.ToArray());
    }

    public static string Decompress(string base64)
    {
        byte[] compressed = Convert.FromBase64String(base64);
        using var input = new MemoryStream(compressed);
        using var gzip = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gzip.CopyTo(output);
        return Encoding.UTF8.GetString(output.ToArray());
    }
}
