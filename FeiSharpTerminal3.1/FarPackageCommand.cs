using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Spectre.Console;
using System.Text;

namespace FeiSharp8._5RuntimeSdk;

/// <summary>
/// /farpkg - package a FeiSharp project into a compressed .far JSON archive,
/// inspect it, download shared archives, and publish them to the community or chat.
/// </summary>
internal static class FarPackageCommand
{
    private const string DataFileName = "community.json";
    internal static Task ExtractMenuAsync()
    {
        string? farPath = PickLocalFar("[cyan]Select a .far to extract[/]");
        if (farPath == null) return Task.CompletedTask;

        string outputDir;
        try
        {
            outputDir = FarPackage.ExtractToDirectory(farPath);
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]Extract failed:[/] {Markup.Escape(ex.Message)}");
            return Task.CompletedTask;
        }

        int count = Directory.GetFiles(outputDir, "*", SearchOption.AllDirectories).Length;
        AnsiConsole.MarkupLine(
            $"[green]Extracted[/] {Markup.Escape(Path.GetFileName(farPath))} " +
            $"[grey]→[/] {Markup.Escape(outputDir)} [grey]({count} files)[/]");
        return Task.CompletedTask;
    }
    public static async Task RunAsync(string? username, GistService gist, string gistId, string token, string[] args)
    {
        if (args.Length > 1)
        {
            string directPath = string.Join(' ', args.Skip(1)).Trim().Trim('"');
            await PackageAndOfferAsync(directPath, username, gist, gistId);
            return;
        }

        while (true)
        {
            AnsiConsole.WriteLine();
            string choice = AnsiConsole.Prompt(
                new SelectionPrompt<string>()
                    .Title("[cyan]FeiSharp Archive (.far)[/] - choose an action")
                    .AddChoices(
                        "Package current directory",
                        "Package a directory...",
                        "Inspect a .far file",
                        "Extract a .far to folder",
                        "Download a shared .far",
                        "Send a .far to community",
                        "Send a .far to chat",
                        "Exit"));

            switch (choice)
            {
                case "Package current directory":
                    await PackageAndOfferAsync(Directory.GetCurrentDirectory(), username, gist, gistId);
                    break;
                case "Package a directory...":
                {
                    string path = AnsiConsole.Ask<string>("[cyan]Directory path[/]: ").Trim().Trim('"');
                    await PackageAndOfferAsync(path, username, gist, gistId);
                    break;
                }
                case "Inspect a .far file":
                    InspectMenu(PickLocalFar());
                    break;
                case "Extract a .far to folder":
                    await ExtractMenuAsync();
                    break;
                case "Download a shared .far":
                    await DownloadSharedAsync(username, gist, gistId);
                    break;
                case "Send a .far to community":
                    await SendToCommunityAsync(username, gist, gistId);
                    break;
                case "Send a .far to chat":
                    await SendToChatAsync(username, gist, gistId);
                    break;
                default:
                    return;
            }
        }
    }

    // ---------------------------------------------------------------- packaging

    private static async Task PackageAndOfferAsync(string path, string? username, GistService gist, string gistId)
    {
        string? farPath;
        try
        {
            farPath = Package(path, username);
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]Packaging failed:[/] {Markup.Escape(ex.Message)}");
            return;
        }
        if (farPath == null) return;

        while (true)
        {
            string next = AnsiConsole.Prompt(
                new SelectionPrompt<string>()
                    .Title("[cyan]Archive created[/] - what next?")
                    .AddChoices("Inspect contents", "Send to community", "Send to chat", "Done"));
            switch (next)
            {
                case "Inspect contents":
                    InspectMenu(farPath);
                    break;
                case "Send to community":
                    await PublishAsync(farPath, username, gist, gistId, "community");
                    break;
                case "Send to chat":
                    await PublishAsync(farPath, username, gist, gistId, "chat");
                    break;
                default:
                    return;
            }
        }
    }

    /// <summary>Builds a .far file on disk and returns its path.</summary>
    internal static string? Package(string path, string? username)
    {
        string full = Path.GetFullPath(string.IsNullOrWhiteSpace(path) ? Directory.GetCurrentDirectory() : path);
        if (!Directory.Exists(full))
        {
            AnsiConsole.MarkupLine($"[red]Directory not found:[/] {Markup.Escape(full)}");
            return null;
        }

        JObject archive = FarPackage.CreateFromDirectory(full, username ?? "anonymous");
        string text = FarPackage.ToText(archive);
        string name = SanitizeFileName(archive.Value<string>("name") ?? "FeiSharpProject");
        string outputPath = Path.Combine(Directory.GetCurrentDirectory(), name + FarPackage.FileExtension);

        File.WriteAllText(outputPath, text, new UTF8Encoding(false));

        var files = archive["payload"] != null ? archive.Value<int>("fileCount") : 0;
        var table = new Table().Border(TableBorder.Rounded);
        table.AddColumn("Property");
        table.AddColumn("Value");
        table.AddRow("Archive", Markup.Escape(Path.GetFileName(outputPath)));
        table.AddRow("Project", Markup.Escape(archive.Value<string>("name") ?? name));
        table.AddRow("Files", files.ToString());
        table.AddRow("Original size", FormatSize(archive.Value<long>("totalSize")));
        table.AddRow("Packed size", FormatSize(new FileInfo(outputPath).Length));
        table.AddRow("Compression", FarPackage.CompressionName + " (gzip)");
        table.AddRow("Ignored", "out/, bin/, obj/, .git/, .vs/, node_modules/ ...");
        AnsiConsole.Write(table);
        AnsiConsole.MarkupLine($"[green]Saved[/] {Markup.Escape(outputPath)}");
        return outputPath;
    }

    // ---------------------------------------------------------------- inspection

    internal static string? PickLocalFar(string? title = null)
    {
        List<string> files = Directory.GetFiles(Directory.GetCurrentDirectory(), "*" + FarPackage.FileExtension)
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase).ToList();
        if (files.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]No .far files in the current directory.[/]");
            return null;
        }
        string selected = AnsiConsole.Prompt(
            new SelectionPrompt<string>().Title(title ?? "[cyan]Select a .far file[/]")
                .AddChoices(files.Select(f => Markup.Escape(Path.GetFileName(f))).ToList()));
        int index = files.FindIndex(f => Markup.Escape(Path.GetFileName(f)) == selected);
        return index >= 0 ? files[index] : null;
    }

    /// <summary>Lets the user pick a local .far file and builds an inline attachment.</summary>
    internal static JObject? PickLocalAttachment()
    {
        string? farPath = PickLocalFar("[cyan]Select a .far to attach[/]");
        if (farPath == null) return null;

        string farText = File.ReadAllText(farPath);
        if (farText.Length > FarPackage.MaxSharedChars)
        {
            AnsiConsole.MarkupLine($"[red]Archive too large to share[/] [grey]({FormatSize(farText.Length)})[/]");
            return null;
        }
        if (!FarPackage.TryRead(farText, out _, out _, out string error))
        {
            AnsiConsole.MarkupLine($"[red]Invalid archive:[/] {Markup.Escape(error)}");
            return null;
        }
        return FarPackage.CreateAttachment(farText, Path.GetFileName(farPath));
    }

    internal static void InspectMenu(string? farPath)
    {
        if (farPath == null || !File.Exists(farPath)) return;
        InspectText(File.ReadAllText(farPath));
    }

    internal static void InspectAttachment(JObject attachment)
    {
        string farText = Value(attachment, "far");
        if (string.IsNullOrWhiteSpace(farText))
        {
            AnsiConsole.MarkupLine("[red]This attachment has no archive data.[/]");
            return;
        }
        InspectText(farText);
    }

    internal static void InspectText(string farText)
    {
        if (!FarPackage.TryRead(farText, out JObject header, out List<FarEntry> files, out string error))
        {
            AnsiConsole.MarkupLine($"[red]Invalid archive:[/] {Markup.Escape(error)}");
            return;
        }

        while (true)
        {
            AnsiConsole.Write(new Rule($"[cyan]{Markup.Escape(header.Value<string>("name") ?? "Archive")}[/] " +
                $"[grey]{files.Count} files · {FormatSize(files.Sum(f => f.Size))}[/]").LeftJustified());

            var choices = files.Select((f, i) => Markup.Escape($"{i + 1}. {f.Path}  ({FormatSize(f.Size)})")).ToList();
            choices.Add("Back");
            string selected = AnsiConsole.Prompt(
                new SelectionPrompt<string>().Title("[cyan]Select a file to view its source[/]").AddChoices(choices));
            if (selected == "Back") return;
            int index = choices.IndexOf(selected);
            if (index < 0 || index >= files.Count) return;

            ShowSource(files[index]);
        }
    }

    private static void ShowSource(FarEntry entry)
    {
        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule($"[cyan]{Markup.Escape(entry.Path)}[/]").LeftJustified());
        string[] lines = entry.Content.Replace("\r\n", "\n").Split('\n');
        const int maxLines = 80;
        string shown = string.Join('\n', lines.Take(maxLines));
        if (lines.Length > maxLines) shown += $"\n\n... ({lines.Length - maxLines} more lines)";
        AnsiConsole.Write(new Panel(new Markup(Markup.Escape(shown)))
            .Header($" [grey]{Markup.Escape(entry.Path)}[/] ")
            .Border(BoxBorder.Rounded)
            .BorderColor(Color.Grey));
    }

    // ---------------------------------------------------------------- publishing

    private static async Task PublishAsync(string farPath, string? username, GistService gist, string gistId, string target)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            AnsiConsole.MarkupLine("[red]Please sign in before publishing an archive.[/]");
            return;
        }
        if (string.IsNullOrWhiteSpace(gistId))
        {
            AnsiConsole.MarkupLine("[red]Community Gist ID is not configured.[/]");
            return;
        }

        string farText = File.ReadAllText(farPath);
        if (farText.Length > FarPackage.MaxSharedChars)
        {
            AnsiConsole.MarkupLine($"[red]Archive too large to share[/] [grey]({FormatSize(farText.Length)} > {FormatSize(FarPackage.MaxSharedChars)}). " +
                "Package a smaller sub-directory instead.");
            return;
        }

        if (!FarPackage.TryRead(farText, out JObject header, out List<FarEntry> files, out string error))
        {
            AnsiConsole.MarkupLine($"[red]Invalid archive:[/] {Markup.Escape(error)}");
            return;
        }

        string name = Path.GetFileName(farPath);
        JObject attachment = FarPackage.CreateAttachment(farText, name);
        string note = BuildArchiveNote(header, files);

        try
        {
            JObject data = await LoadAsync(gist, gistId);
            if (target == "community")
            {
                string title = AnsiConsole.Ask<string>("[cyan]Post title[/]: ", defaultValue: $"[FAR] {header.Value<string>("name")}");
                if (data["posts"] is not JArray posts) { posts = new JArray(); data["posts"] = posts; }
                posts.Add(new JObject
                {
                    ["id"] = NewId(),
                    ["author"] = username,
                    ["title"] = title.Trim(),
                    ["content"] = note,
                    ["createdAt"] = DateTimeOffset.UtcNow.ToString("O"),
                    ["replies"] = new JArray(),
                    ["attachment"] = attachment
                });
            }
            else
            {
                JObject? chat = PickChat(data, username);
                if (chat == null) return;
                if (chat["messages"] is not JArray messages) { messages = new JArray(); chat["messages"] = messages; }
                messages.Add(new JObject
                {
                    ["id"] = NewId(),
                    ["sender"] = username,
                    ["content"] = note,
                    ["createdAt"] = DateTimeOffset.UtcNow.ToString("O"),
                    ["attachment"] = attachment
                });
            }
            await SaveAsync(data, gist, gistId);
            AnsiConsole.MarkupLine($"[green]Archive published to {target}[/] [grey]({Markup.Escape(name)})[/]");
        }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]Publish failed:[/] {Markup.Escape(ex.Message)}");
        }
    }

    private static async Task SendToCommunityAsync(string? username, GistService gist, string gistId)
    {
        string? farPath = PickLocalFar();
        if (farPath != null) await PublishAsync(farPath, username, gist, gistId, "community");
    }

    private static async Task SendToChatAsync(string? username, GistService gist, string gistId)
    {
        string? farPath = PickLocalFar();
        if (farPath != null) await PublishAsync(farPath, username, gist, gistId, "chat");
    }

    // ---------------------------------------------------------------- downloading

    private static async Task DownloadSharedAsync(string? username, GistService gist, string gistId)
    {
        if (string.IsNullOrWhiteSpace(gistId))
        {
            AnsiConsole.MarkupLine("[red]Community Gist ID is not configured.[/]");
            return;
        }

        JObject data;
        try { data = await LoadAsync(gist, gistId); }
        catch (Exception ex)
        {
            AnsiConsole.MarkupLine($"[red]Load failed:[/] {Markup.Escape(ex.Message)}");
            return;
        }

        var items = new List<(string Label, JObject Attachment)>();
        if (data["posts"] is JArray posts)
        {
            foreach (JObject post in posts.OfType<JObject>())
            {
                if (post["attachment"] is JObject att)
                    items.Add(($"Post: {Value(post, "title")}  ·  {Value(att, "name")}", att));
            }
        }
        if (data["chats"] is JArray chats)
        {
            foreach (JObject chat in chats.OfType<JObject>())
            {
                string chatName = chat.Value<string>("name") ?? ChatName(chat, username ?? string.Empty);
                if (chat["messages"] is not JArray messages) continue;
                foreach (JObject message in messages.OfType<JObject>())
                {
                    if (message["attachment"] is JObject att)
                        items.Add(($"Chat: {chatName}  ·  {Value(att, "name")}", att));
                }
            }
        }

        if (items.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]No shared .far archives found.[/]");
            return;
        }

        var labels = items.Select((item, i) => Markup.Escape($"{i + 1}. {item.Label}")).ToList();
        labels.Add("Back");
        string selected = AnsiConsole.Prompt(
            new SelectionPrompt<string>().Title("[cyan]Select an archive to download[/]").AddChoices(labels));
        int index = labels.IndexOf(selected);
        if (index < 0 || index >= items.Count) return;

        JObject attachment = items[index].Attachment;
        string? outputPath = await SaveAttachmentAsync(attachment);
        if (outputPath == null) return;

        string next = AnsiConsole.Prompt(new SelectionPrompt<string>()
            .Title("[cyan]Inspect downloaded archive?[/]").AddChoices("Yes", "No"));
        if (next == "Yes") InspectMenu(outputPath);
    }

    /// <summary>Writes an attachment's .far payload to the current directory.</summary>
    internal static async Task<string?> SaveAttachmentAsync(JObject attachment)
    {
        string farText = Value(attachment, "far");
        if (string.IsNullOrWhiteSpace(farText))
        {
            AnsiConsole.MarkupLine("[red]This attachment has no archive data.[/]");
            return null;
        }

        string targetName = SanitizeFileName(Value(attachment, "name"));
        if (!targetName.EndsWith(FarPackage.FileExtension, StringComparison.OrdinalIgnoreCase))
            targetName += FarPackage.FileExtension;
        string outputPath = Path.Combine(Directory.GetCurrentDirectory(), targetName);
        await File.WriteAllTextAsync(outputPath, farText, new UTF8Encoding(false));
        AnsiConsole.MarkupLine($"[green]Downloaded[/] {Markup.Escape(outputPath)} [grey]({FormatSize(farText.Length)})[/]");
        return outputPath;
    }

    // ---------------------------------------------------------------- helpers

    internal static async Task<JObject> LoadAsync(GistService gist, string gistId)
    {
        try
        {
            string rawUrl = await gist.GetLatestRawUrlAsync(gistId, DataFileName);
            string content = await gist.DownloadContentAsync(rawUrl);
            return string.IsNullOrWhiteSpace(content) ? NewData() : JObject.Parse(content);
        }
        catch (Exception ex) when (ex.Message.Contains("未找到文件", StringComparison.Ordinal))
        {
            return NewData();
        }
    }

    internal static async Task SaveAsync(JObject data, GistService gist, string gistId)
    {
        if (data["posts"] is not JArray) data["posts"] = new JArray();
        if (data["chats"] is not JArray) data["chats"] = new JArray();
        await gist.UpdateGistAsync(gistId, DataFileName, data.ToString(Formatting.Indented));
    }

    internal static JObject NewData() => new() { ["posts"] = new JArray(), ["chats"] = new JArray() };

    internal static JObject? PickChat(JObject data, string username)
    {
        if (data["chats"] is not JArray chats || chats.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]No chats yet. Create one in /chat first.[/]");
            return null;
        }
        List<JObject> visible = chats.OfType<JObject>()
            .Where(chat => (chat["participants"] as JArray ?? new JArray())
                .Any(t => string.Equals(t.Value<string>(), username, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (visible.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]You are not a member of any chat.[/]");
            return null;
        }
        var labels = visible.Select((chat, i) =>
            Markup.Escape($"{i + 1}. {ChatName(chat, username)}")).ToList();
        string selected = AnsiConsole.Prompt(
            new SelectionPrompt<string>().Title("[cyan]Select a chat[/]").AddChoices(labels));
        int index = labels.IndexOf(selected);
        return index >= 0 ? visible[index] : null;
    }

    internal static string ChatName(JObject chat, string username)
    {
        bool group = string.Equals(chat.Value<string>("type"), "group", StringComparison.OrdinalIgnoreCase);
        if (group) return chat.Value<string>("name") ?? "Group";
        var others = (chat["participants"] as JArray ?? new JArray())
            .Select(t => t.Value<string>() ?? string.Empty)
            .Where(n => !string.Equals(n, username, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return others.Count == 0 ? "Chat" : string.Join(", ", others);
    }

    internal static string BuildArchiveNote(JObject header, List<FarEntry> files)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"### {header.Value<string>("name") ?? "FeiSharp archive"}");
        sb.AppendLine();
        sb.AppendLine($"> Shared with `/farpkg` · {files.Count} files · {FormatSize(files.Sum(f => f.Size))} source · gzip compressed.");
        sb.AppendLine();
        sb.AppendLine("**Files in this archive:**");
        sb.AppendLine();
        int limit = Math.Min(files.Count, 40);
        for (int i = 0; i < limit; i++)
            sb.AppendLine($"- `{files[i].Path}` ({FormatSize(files[i].Size)})");
        if (files.Count > limit) sb.AppendLine($"- ... and {files.Count - limit} more files");
        sb.AppendLine();
        sb.AppendLine("Open **View source** in the browser (or `/farpkg` in the terminal) to read the code and `.feiproj` files, or use **Download .far**.");
        return sb.ToString();
    }

    internal static string SanitizeFileName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "FeiSharpProject" : name.Trim();
    }

    internal static string FormatSize(long bytes)
        => bytes < 1024 ? $"{bytes} B"
         : bytes < 1024 * 1024 ? $"{bytes / 1024.0:F1} KB"
         : $"{bytes / (1024.0 * 1024.0):F1} MB";

    internal static string NewId()
        => DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmssfff") + "-" + Guid.NewGuid().ToString("N")[..4];

    private static string Value(JObject obj, string key) => obj[key]?.ToString() ?? string.Empty;
}
