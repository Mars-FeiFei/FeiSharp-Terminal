using ConsoleInk;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Spectre.Console;
using System.Text.RegularExpressions;

namespace FeiSharp8._5RuntimeSdk;

internal static class ChatCommand
{
    private const string DataFileName = "community.json";

    public static async Task RunAsync(string? username, GistService gist, string gistId, string token)
    {
        if (!Validate(username, gistId)) return;

        string mode = AnsiConsole.Prompt(
            new SelectionPrompt<string>()
                .Title("[cyan]FeiSharp Chat[/] - choose mode")
                .AddChoices("Browser", "Terminal"));
        if (mode == "Browser")
        {
            await RunBrowserAsync(username, gist, gistId, token);
            return;
        }

        JObject data = await LoadAsync(gist, gistId);
        JArray chats = GetChats(data);

        while (true)
        {
            AnsiConsole.WriteLine();
            string choice = AnsiConsole.Prompt(
                new SelectionPrompt<string>()
                    .Title("[cyan]FeiSharp Chat[/] - choose an action")
                    .AddChoices("Open chat", "New direct chat", "New group chat", "Refresh", "Exit"));
            switch (choice)
            {
                case "Open chat":
                    await OpenChatAsync(data, chats, username!, gist, gistId);
                    break;
                case "New direct chat":
                    await NewChatAsync(data, chats, username!, gist, gistId);
                    break;
                case "New group chat":
                    await NewGroupChatAsync(data, chats, username!, gist, gistId);
                    break;
                case "Refresh":
                    data = await LoadAsync(gist, gistId);
                    chats = GetChats(data);
                    AnsiConsole.MarkupLine("[green]Chat list refreshed[/]");
                    break;
                default:
                    return;
            }
        }
    }

    public static async Task RunBrowserAsync(string? username, GistService gist, string gistId, string token)
    {
        if (!Validate(username, gistId)) return;

        JObject data = await LoadAsync(gist, gistId);
        string templatePath = Path.Combine(AppContext.BaseDirectory, "chat.html");
        if (!File.Exists(templatePath))
            throw new FileNotFoundException("Chat HTML template was not found.", templatePath);

        string template = await File.ReadAllTextAsync(templatePath);
        if (!template.Contains("__CHAT_DATA__", StringComparison.Ordinal))
            throw new InvalidOperationException("Chat HTML template is missing the data placeholder.");

        string outputPath = Path.Combine(AppContext.BaseDirectory, "chat-view.html");
        string html = template.Replace("__CHAT_DATA__", ToScriptJson(BuildBrowserModel(data, username!, gistId, token)));
        await File.WriteAllTextAsync(outputPath, html);

        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = new Uri(outputPath).AbsoluteUri,
            UseShellExecute = true
        });
        AnsiConsole.MarkupLine($"[green]Opened chat view[/] [grey]({Markup.Escape(Path.GetFileName(outputPath))})[/]");
    }

    private static bool Validate(string? username, string gistId)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            AnsiConsole.MarkupLine("[red]Please sign in before using chat.[/]");
            return false;
        }
        if (string.IsNullOrWhiteSpace(gistId))
        {
            AnsiConsole.MarkupLine("[red]Community Gist ID is not configured.[/]");
            return false;
        }
        return true;
    }

    private static async Task<JObject> LoadAsync(GistService gist, string gistId)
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

    private static JObject NewData() => new() { ["posts"] = new JArray(), ["chats"] = new JArray() };

    private static async Task SaveAsync(JObject data, GistService gist, string gistId)
    {
        GetChats(data);
        await gist.UpdateGistAsync(gistId, DataFileName, data.ToString(Formatting.Indented));
    }

    private static JArray GetChats(JObject data)
    {
        if (data["chats"] is not JArray chats)
        {
            chats = new JArray();
            data["chats"] = chats;
        }
        return chats;
    }

    private static JArray GetMessages(JObject chat)
    {
        if (chat["messages"] is not JArray messages)
        {
            messages = new JArray();
            chat["messages"] = messages;
        }
        return messages;
    }

    private static bool HasUser(JObject chat, string user)
        => (chat["participants"] as JArray ?? new JArray())
            .Any(token => string.Equals(token.Value<string>(), user, StringComparison.OrdinalIgnoreCase));

    internal static bool IsGroup(JObject chat)
        => string.Equals(Value(chat, "type"), "group", StringComparison.OrdinalIgnoreCase);

    private static JObject? FindDirectChat(JArray chats, string user, string other)
        => chats.OfType<JObject>().FirstOrDefault(chat =>
            !IsGroup(chat) && HasUser(chat, user) && HasUser(chat, other)
            && (chat["participants"] as JArray ?? new JArray()).Count == 2);

    private static async Task OpenChatAsync(JObject data, JArray chats, string username, GistService gist, string gistId)
    {
        List<JObject> visible = chats.OfType<JObject>().Where(chat => HasUser(chat, username)).ToList();
        if (visible.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]No chats yet. Create one first.[/]");
            return;
        }

        List<string> choices = visible
            .Select((chat, index) => Markup.Escape($"{index + 1}. {ChatTitle(chat, username)} - {LastMessage(chat)}"))
            .ToList();
        string selected = AnsiConsole.Prompt(new SelectionPrompt<string>().Title("[cyan]Select a chat[/]").AddChoices(choices));
        int selectedIndex = choices.IndexOf(selected);
        if (selectedIndex < 0) return;
        JObject chat = visible[selectedIndex];

        while (true)
        {
            ShowMessages(chat, username);
            var actions = new List<string> { "Send message", "Recall message", "Refresh" };
            if (IsGroup(chat)) actions.Add("Group members");
            bool hasAttachment = GetMessages(chat).OfType<JObject>().Any(m => m["attachment"] is JObject);
            if (hasAttachment)
            {
                actions.Add("View .far source");
                actions.Add("Download .far");
            }
            actions.Add("Back");
            string action = AnsiConsole.Prompt(
                new SelectionPrompt<string>()
                    .Title("[cyan]Chat actions[/]")
                    .AddChoices(actions));
            if (action == "Back") return;
            if (action == "Recall message")
            {
                await RecallMessageAsync(chat, username, data, gist, gistId);
                continue;
            }
            if (action == "Group members")
            {
                await ManageGroupMembersAsync(chat, username, data, gist, gistId);
                continue;
            }
            if (action == "View .far source" || action == "Download .far")
            {
                await HandleAttachmentAsync(chat, action == "Download .far");
                continue;
            }
            if (action == "Refresh")
            {
                string chatId = Value(chat, "id");
                data = await LoadAsync(gist, gistId);
                chats = GetChats(data);
                JObject? refreshed = chats.OfType<JObject>()
                    .FirstOrDefault(c => string.Equals(Value(c, "id"), chatId, StringComparison.Ordinal));
                if (refreshed != null) chat = refreshed;
                continue;
            }

            string message = AnsiConsole.Ask<string>("[cyan]Message[/]: ");
            if (string.IsNullOrWhiteSpace(message))
            {
                AnsiConsole.MarkupLine("[yellow]Message cannot be empty.[/]");
                continue;
            }

            JObject? attachment = null;
            bool attach = AnsiConsole.Confirm("Attach a .far archive from the current directory?", defaultValue: false);
            if (attach) attachment = FarPackageCommand.PickLocalAttachment();

            var newMessage = new JObject
            {
                ["id"] = NewId(),
                ["sender"] = username,
                ["content"] = message,
                ["createdAt"] = DateTimeOffset.UtcNow.ToString("O")
            };
            if (attachment != null) newMessage["attachment"] = attachment.DeepClone();
            GetMessages(chat).Add(newMessage);
            await SaveAsync(data, gist, gistId);
            AnsiConsole.MarkupLine("[green]Message sent[/]");
        }
    }

    private static async Task HandleAttachmentAsync(JObject chat, bool download)
    {
        List<JObject> withAttachment = GetMessages(chat).OfType<JObject>()
            .Where(m => m["attachment"] is JObject).ToList();
        if (withAttachment.Count == 0) return;

        var labels = withAttachment
            .Select((m, i) => Markup.Escape($"{i + 1}. {Value((JObject)m["attachment"]!, "name")} - {Value(m, "sender")}"))
            .ToList();
        string selected = AnsiConsole.Prompt(
            new SelectionPrompt<string>().Title("[cyan]Select an archive[/]").AddChoices(labels));
        int index = labels.IndexOf(selected);
        if (index < 0 || index >= withAttachment.Count) return;

        JObject attachment = (JObject)withAttachment[index]["attachment"]!;
        if (download) await FarPackageCommand.SaveAttachmentAsync(attachment);
        else FarPackageCommand.InspectAttachment(attachment);
    }

    private static async Task ManageGroupMembersAsync(JObject chat, string username, JObject data, GistService gist, string gistId)
    {
        ShowGroupMembers(chat, username);
        string choice = AnsiConsole.Prompt(new SelectionPrompt<string>()
            .Title("[cyan]Group[/]").AddChoices("Add member", "Leave group", "Back"));
        if (choice == "Back") return;

        JArray participants = chat["participants"] as JArray ?? new JArray();
        if (choice == "Leave group")
        {
            if (!AnsiConsole.Confirm("Leave this group?")) return;
            JToken? self = participants.FirstOrDefault(t =>
                string.Equals(t.Value<string>(), username, StringComparison.OrdinalIgnoreCase));
            if (self != null) participants.Remove(self);
            await SaveAsync(data, gist, gistId);
            AnsiConsole.MarkupLine("[yellow]You left the group[/]");
            return;
        }

        string name = AnsiConsole.Ask<string>("[cyan]Username to add[/]: ").Trim();
        if (string.IsNullOrWhiteSpace(name)) return;
        if (HasUser(chat, name))
        {
            AnsiConsole.MarkupLine("[yellow]That user is already in the group.[/]");
            return;
        }
        participants.Add(name);
        await SaveAsync(data, gist, gistId);
        AnsiConsole.MarkupLine($"[green]{Markup.Escape(name)} added to the group[/]");
    }

    private static void ShowGroupMembers(JObject chat, string username)
    {
        var members = (chat["participants"] as JArray ?? new JArray())
            .Select(t => t.Value<string>() ?? string.Empty).Where(n => n.Length > 0).ToList();
        AnsiConsole.Write(new Rule($"[cyan]{Markup.Escape(ChatTitle(chat, username))}[/] [grey]{members.Count} members[/]").LeftJustified());
        foreach (string member in members)
        {
            string badge = string.Equals(member, Value(chat, "owner"), StringComparison.OrdinalIgnoreCase)
                ? " [yellow](owner)[/]" : string.Empty;
            string me = string.Equals(member, username, StringComparison.OrdinalIgnoreCase)
                ? " [grey](you)[/]" : string.Empty;
            AnsiConsole.MarkupLine($"  • {Markup.Escape(member)}{badge}{me}");
        }
    }

    private static async Task RecallMessageAsync(JObject chat, string username, JObject data, GistService gist, string gistId)
    {
        List<JObject> recallable = GetMessages(chat).OfType<JObject>()
            .Where(message => string.Equals(Value(message, "sender"), username, StringComparison.OrdinalIgnoreCase)
                && !IsRevoked(message))
            .ToList();
        if (recallable.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]You have no messages to recall.[/]");
            return;
        }

        List<string> choices = recallable
            .Select((message, index) => Markup.Escape($"{index + 1}. {Excerpt(Value(message, "content"), 48)}"))
            .ToList();
        string selected = AnsiConsole.Prompt(
            new SelectionPrompt<string>().Title("[cyan]Select a message to recall[/]").AddChoices(choices));
        int selectedIndex = choices.IndexOf(selected);
        if (selectedIndex < 0) return;

        JObject target = recallable[selectedIndex];
        target["revoked"] = true;
        target["revokedAt"] = DateTimeOffset.UtcNow.ToString("O");
        target["content"] = "消息已撤回";
        await SaveAsync(data, gist, gistId);
        AnsiConsole.MarkupLine("[green]Message recalled[/]");
    }

    private static async Task NewChatAsync(JObject data, JArray chats, string username, GistService gist, string gistId)
    {
        string other = AnsiConsole.Ask<string>("[cyan]Other username[/]: ").Trim();
        if (string.IsNullOrWhiteSpace(other))
        {
            AnsiConsole.MarkupLine("[red]Username cannot be empty.[/]");
            return;
        }
        if (string.Equals(other, username, StringComparison.OrdinalIgnoreCase))
        {
            AnsiConsole.MarkupLine("[red]Cannot chat with yourself.[/]");
            return;
        }

        JObject? existing = FindDirectChat(chats, username, other);
        if (existing == null)
        {
            existing = new JObject
            {
                ["id"] = NewId(),
                ["participants"] = new JArray(username, other),
                ["createdAt"] = DateTimeOffset.UtcNow.ToString("O"),
                ["messages"] = new JArray()
            };
            chats.Add(existing);
            await SaveAsync(data, gist, gistId);
            AnsiConsole.MarkupLine($"[green]Chat with {Markup.Escape(other)} created[/]");
        }
        else
        {
            AnsiConsole.MarkupLine("[yellow]Chat already exists[/]");
        }
        await OpenChatAsync(data, chats, username, gist, gistId);
    }

    private static async Task NewGroupChatAsync(JObject data, JArray chats, string username, GistService gist, string gistId)
    {
        string name = AnsiConsole.Ask<string>("[cyan]Group name[/]: ").Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            AnsiConsole.MarkupLine("[red]Group name cannot be empty.[/]");
            return;
        }

        string raw = AnsiConsole.Ask<string>("[cyan]Members[/] [grey](comma-separated usernames)[/]: ");
        var members = raw.Split(new[] { ',', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(n => !string.Equals(n, username, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (members.Count == 0)
        {
            AnsiConsole.MarkupLine("[red]A group needs at least one other member.[/]");
            return;
        }

        var participants = new JArray { username };
        foreach (string member in members) participants.Add(member);

        var group = new JObject
        {
            ["id"] = NewId(),
            ["type"] = "group",
            ["name"] = name,
            ["owner"] = username,
            ["participants"] = participants,
            ["createdAt"] = DateTimeOffset.UtcNow.ToString("O"),
            ["messages"] = new JArray()
        };
        chats.Add(group);
        await SaveAsync(data, gist, gistId);
        AnsiConsole.MarkupLine($"[green]Group '{Markup.Escape(name)}' created[/] [grey]({participants.Count} members)[/]");
        await OpenChatAsync(data, chats, username, gist, gistId);
    }

    private static void ShowMessages(JObject chat, string username)
    {
        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule($"[cyan]{Markup.Escape(ChatTitle(chat, username))}[/]").LeftJustified());
        JArray messages = GetMessages(chat);
        if (messages.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]No messages yet.[/]");
            return;
        }
        foreach (JObject message in messages.OfType<JObject>())
        {
            string sender = Value(message, "sender");
            bool mine = string.Equals(sender, username, StringComparison.OrdinalIgnoreCase);
            string color = mine ? "blue" : "grey";
            string displayName = mine ? "You" : sender;
            if (IsGroup(chat) && !mine) displayName = sender;
            AnsiConsole.MarkupLine($"[{color}]{Markup.Escape(displayName)}[/] [grey]{Markup.Escape(FormatTime(Value(message, "createdAt")))}[/]");
            if (IsRevoked(message))
            {
                AnsiConsole.Write(new Panel(new Markup("[grey]消息已撤回[/]"))
                    .Border(BoxBorder.Rounded)
                    .BorderColor(Color.Grey));
                continue;
            }
            AnsiConsole.Write(new Panel(new Text(RenderChatContent(Value(message, "content"))))
                .Border(BoxBorder.Rounded)
                .BorderColor(mine ? Color.Blue : Color.Grey));
            if (message["attachment"] is JObject attachment)
            {
                long.TryParse(Value(attachment, "size"), out long attachmentSize);
                AnsiConsole.MarkupLine(
                    $"  [yellow]Archive:[/] {Markup.Escape(Value(attachment, "name"))} " +
                    $"[grey]{Markup.Escape(Value(attachment, "fileCount"))} files · " +
                    $"{Markup.Escape(FarPackageCommand.FormatSize(attachmentSize))}[/]");
            }
        }
    }

    private static string ChatTitle(JObject chat, string username)
    {
        if (IsGroup(chat))
        {
            string name = Value(chat, "name");
            int members = (chat["participants"] as JArray ?? new JArray()).Count;
            return $"{name} ({members})";
        }
        var others = (chat["participants"] as JArray ?? new JArray())
            .Select(token => token.Value<string>() ?? string.Empty)
            .Where(name => !string.Equals(name, username, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return others.Count == 0 ? "Chat" : string.Join(", ", others);
    }

    private static string LastMessage(JObject chat)
    {
        JArray messages = GetMessages(chat);
        if (messages.Count == 0) return "(no messages)";
        JObject last = (JObject)messages[^1];
        return Value(last, "content");
    }

    private static bool IsRevoked(JObject message)
        => message["revoked"]?.Value<bool>() == true;

    private static string Excerpt(string text, int maxLength)
    {
        string oneLine = text.Replace("\r", " ").Replace("\n", " ").Trim();
        return oneLine.Length <= maxLength ? oneLine : oneLine[..maxLength] + "...";
    }

    private static string RenderChatContent(string content)
    {
        string linked = Regex.Replace(content, @"(https?://[^\s<>()]+)", match => $"[{match.Value}]({match.Value})");
        int width = 100;
        try { width = Math.Clamp(Console.WindowWidth, 40, 160); }
        catch { /* Redirected output has no console width. */ }
        var options = new MarkdownRenderOptions
        {
            ConsoleWidth = width,
            Theme = ConsoleTheme.Default,
            UseHyperlinks = true
        };
        return MarkdownConsole.Render(linked, options);
    }

    internal static JObject BuildBrowserModel(JObject data, string username, string gistId, string token)
        => new()
        {
            ["generatedAt"] = DateTimeOffset.UtcNow.ToString("O"),
            ["currentUser"] = username,
            ["gistId"] = gistId,
            ["token"] = token,
            ["posts"] = data["posts"] ?? new JArray(),
            ["chats"] = GetChats(data)
        };

    private static string ToScriptJson(JObject model)
        => model.ToString(Formatting.None)
            .Replace("<", "\\u003c")
            .Replace(">", "\\u003e")
            .Replace("&", "\\u0026")
            .Replace("\u2028", "\\u2028")
            .Replace("\u2029", "\\u2029");

    private static string NewId()
        => DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmssfff") + "-" + Guid.NewGuid().ToString("N")[..4];

    private static string FormatTime(string raw)
        => DateTimeOffset.TryParse(raw, out DateTimeOffset value)
            ? value.LocalDateTime.ToString("HH:mm")
            : raw;

    private static string Value(JObject obj, string key) => obj[key]?.ToString() ?? string.Empty;
}
