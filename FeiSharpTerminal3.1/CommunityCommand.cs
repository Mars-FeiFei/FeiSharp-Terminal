using ConsoleInk;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Spectre.Console;

namespace FeiSharp8._5RuntimeSdk;

internal static class CommunityCommand
{
    private const string DataFileName = "community.json";
    private const string LikesFileName = "community-likes.json";
    private const int PageSize = 5;

    public static async Task RunAsync(string? username, GistService gist, string gistId, string token)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            AnsiConsole.MarkupLine("[red]Please sign in before using the community.[/]");
            return;
        }
        if (string.IsNullOrWhiteSpace(gistId))
        {
            AnsiConsole.MarkupLine("[red]Community Gist ID is not configured.[/]");
            return;
        }

        JObject data = await LoadAsync(gist, gistId, DataFileName, NewData);
        JObject likes = await LoadAsync(gist, gistId, LikesFileName, NewLikesData);

        string mode = AnsiConsole.Prompt(
            new SelectionPrompt<string>()
                .Title("[cyan]FeiSharp Community[/] - choose mode")
                .AddChoices("Browser", "Terminal"));
        if (mode == "Browser")
        {
            await OpenInBrowserAsync(data, likes, username, gistId, token);
            return;
        }

        while (true)
        {
            AnsiConsole.WriteLine();
            string choice = AnsiConsole.Prompt(
                new SelectionPrompt<string>()
                    .Title("[cyan]FeiSharp Community[/] - choose an action")
                    .AddChoices("Browse posts", "Read a post", "New post", "Open in browser", "Exit"));

            switch (choice)
            {
                case "Browse posts":
                    await BrowsePostsAsync(data, likes, username, gist, gistId);
                    break;
                case "Read a post":
                    await OpenPostAsync(data, likes, username, gist, gistId);
                    break;
                case "New post":
                    await CreatePostAsync(data, gist, gistId, username);
                    break;
                case "Open in browser":
                    await OpenInBrowserAsync(data, likes, username, gistId, token);
                    break;
                default:
                    return;
            }
        }
    }

    public static async Task RunBrowserAsync(string? username, GistService gist, string gistId, string token)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            AnsiConsole.MarkupLine("[red]Please sign in before using the community.[/]");
            return;
        }
        if (string.IsNullOrWhiteSpace(gistId))
        {
            AnsiConsole.MarkupLine("[red]Community Gist ID is not configured.[/]");
            return;
        }

        JObject data = await LoadAsync(gist, gistId, DataFileName, NewData);
        JObject likes = await LoadAsync(gist, gistId, LikesFileName, NewLikesData);
        await OpenInBrowserAsync(data, likes, username, gistId, token);
    }

    private static async Task OpenInBrowserAsync(JObject data, JObject likes, string username, string gistId, string token)
    {
        string templatePath = Path.Combine(AppContext.BaseDirectory, "community.html");
        if (!File.Exists(templatePath))
            throw new FileNotFoundException("Community HTML template was not found.", templatePath);

        string template = await File.ReadAllTextAsync(templatePath);
        if (!template.Contains("__COMMUNITY_DATA__", StringComparison.Ordinal))
            throw new InvalidOperationException("Community HTML template is missing the data placeholder.");

        string outputPath = Path.Combine(AppContext.BaseDirectory, "community-view.html");
        string html = template.Replace("__COMMUNITY_DATA__", ToScriptJson(BuildBrowserModel(data, likes, username, gistId, token)));
        await File.WriteAllTextAsync(outputPath, html);

        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
        {
            FileName = new Uri(outputPath).AbsoluteUri,
            UseShellExecute = true
        });
        AnsiConsole.MarkupLine($"[green]Opened community view[/] [grey]({Markup.Escape(Path.GetFileName(outputPath))})[/]");
    }

    private static JObject BuildBrowserModel(JObject data, JObject likes, string username, string gistId, string token)
    {
        var posts = new JArray();
        int totalReplies = 0;
        int totalLikes = 0;

        foreach (JObject post in GetPosts(data).OfType<JObject>())
        {
            string postId = Value(post, "id");
            int postLikes = LikeCount(likes, PostLikeKey(postId));
            totalLikes += postLikes;

            var replies = new JArray();
            foreach (JObject reply in GetReplies(post).OfType<JObject>())
            {
                string replyId = Value(reply, "id");
                int replyLikes = LikeCount(likes, ReplyLikeKey(replyId));
                totalLikes += replyLikes;
                replies.Add(new JObject
                {
                    ["author"] = Value(reply, "author"),
                    ["content"] = Value(reply, "content"),
                    ["createdAt"] = Value(reply, "createdAt"),
                    ["likeCount"] = replyLikes,
                    ["likedByMe"] = HasLiked(likes, ReplyLikeKey(replyId), username)
                });
            }
            totalReplies += replies.Count;

            var postModel = new JObject
            {
                ["id"] = postId,
                ["author"] = Value(post, "author"),
                ["title"] = Value(post, "title"),
                ["content"] = Value(post, "content"),
                ["createdAt"] = Value(post, "createdAt"),
                ["likeCount"] = postLikes,
                ["likedByMe"] = HasLiked(likes, PostLikeKey(postId), username),
                ["replies"] = replies
            };
            if (post["attachment"] is JObject attachment)
                postModel["attachment"] = attachment.DeepClone();
            posts.Add(postModel);
        }

        return new JObject
        {
            ["generatedAt"] = DateTimeOffset.UtcNow.ToString("O"),
            ["currentUser"] = username,
            ["gistId"] = gistId,
            ["token"] = token,
            ["likes"] = likes["likes"] ?? new JObject(),
            ["posts"] = posts,
            ["chats"] = data["chats"] ?? new JArray(),
            ["totalPosts"] = posts.Count,
            ["totalReplies"] = totalReplies,
            ["totalLikes"] = totalLikes
        };
    }

    private static string ToScriptJson(JObject model)
        => model.ToString(Formatting.None)
            .Replace("<", "\\u003c")
            .Replace(">", "\\u003e")
            .Replace("&", "\\u0026")
            .Replace("\u2028", "\\u2028")
            .Replace("\u2029", "\\u2029");

    private static async Task BrowsePostsAsync(JObject data, JObject likes, string username, GistService gist, string gistId)
    {
        List<JObject> posts = GetPosts(data).OfType<JObject>().ToList();
        if (posts.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]No posts yet. Be the first to post.[/]");
            return;
        }

        int page = 0;
        int totalPages = (posts.Count + PageSize - 1) / PageSize;
        while (true)
        {
            List<JObject> visible = posts.Skip(page * PageSize).Take(PageSize).ToList();
            ShowPostCards(visible, likes, username, page + 1, totalPages, posts.Count);

            var postChoices = new Dictionary<string, JObject>(StringComparer.Ordinal);
            for (int i = 0; i < visible.Count; i++)
            {
                JObject post = visible[i];
                string label = Markup.Escape(
                    $"{i + 1}. [{ShortId(Value(post, "id"))}] {Value(post, "title")} - {Value(post, "author")}");
                postChoices[label] = post;
            }

            var menuItems = new List<string>(postChoices.Keys);
            if (page > 0) menuItems.Add("Previous page");
            if (page < totalPages - 1) menuItems.Add("Next page");
            menuItems.Add("New post");
            menuItems.Add("Back");

            string selection = AnsiConsole.Prompt(
                new SelectionPrompt<string>().Title("[cyan]Browse[/] - select a post").AddChoices(menuItems));
            if (postChoices.TryGetValue(selection, out JObject? selectedPost))
            {
                await OpenPostViewAsync(selectedPost, data, likes, username, gist, gistId);
                continue;
            }

            switch (selection)
            {
                case "Next page":
                    page++;
                    break;
                case "Previous page":
                    page--;
                    break;
                case "New post":
                    await CreatePostAsync(data, gist, gistId, username);
                    break;
                default:
                    return;
            }
        }
    }

    private static async Task OpenPostAsync(JObject data, JObject likes, string username, GistService gist, string gistId)
    {
        JObject? post = SelectPost(data, "[cyan]Select a post to read[/]");
        if (post != null) await OpenPostViewAsync(post, data, likes, username, gist, gistId);
    }

    private static async Task OpenPostViewAsync(JObject post, JObject data, JObject likes, string username, GistService gist, string gistId)
    {
        while (true)
        {
            ShowPostDetail(post, likes, username);

            var actions = new List<string> { "Like / unlike post", "Reply to post" };
            if (post["attachment"] is JObject)
            {
                actions.Add("View .far source");
                actions.Add("Download .far");
            }
            if (string.Equals(Value(post, "author"), username, StringComparison.OrdinalIgnoreCase))
                actions.Add("Edit post");
            if (GetReplies(post).OfType<JObject>().Any(reply =>
                    string.Equals(Value(reply, "author"), username, StringComparison.OrdinalIgnoreCase)))
                actions.Add("Edit my reply");
            actions.Add("Like / unlike a reply");
            actions.Add("Back");

            string action = AnsiConsole.Prompt(
                new SelectionPrompt<string>().Title("[cyan]Post actions[/]").AddChoices(actions));
            switch (action)
            {
                case "Like / unlike post":
                    await TogglePostLikeAsync(post, likes, username, gist, gistId);
                    break;
                case "Reply to post":
                    await AddReplyInteractivelyAsync(post, data, gist, gistId, username);
                    break;
                case "View .far source":
                    if (post["attachment"] is JObject viewAttachment)
                        FarPackageCommand.InspectAttachment(viewAttachment);
                    break;
                case "Download .far":
                    if (post["attachment"] is JObject downloadAttachment)
                        await FarPackageCommand.SaveAttachmentAsync(downloadAttachment);
                    break;
                case "Edit post":
                {
                    string? content = PromptTextEditor("Edit post", Value(post, "content"));
                    if (content != null)
                    {
                        post["content"] = content;
                        await SaveDataAsync(data, gist, gistId);
                        AnsiConsole.MarkupLine("[green]Post updated[/]");
                    }
                    break;
                }
                case "Edit my reply":
                    await EditReplyInteractivelyAsync(post, data, gist, gistId, username);
                    break;
                case "Like / unlike a reply":
                {
                    JObject? reply = SelectReply(post, "[cyan]Select a reply to like[/]");
                    if (reply == null) break;
                    string key = ReplyLikeKey(Value(reply, "id"));
                    bool liked = ToggleLike(likes, key, username);
                    await SaveLikesAsync(likes, gist, gistId);
                    AnsiConsole.MarkupLine(liked ? "[green]Reply liked[/]" : "[yellow]Reply like removed[/]");
                    break;
                }
                default:
                    return;
            }
        }
    }

    private static async Task TogglePostLikeAsync(JObject post, JObject likes, string username, GistService gist, string gistId)
    {
        bool liked = ToggleLike(likes, PostLikeKey(Value(post, "id")), username);
        await SaveLikesAsync(likes, gist, gistId);
        AnsiConsole.MarkupLine(liked ? "[green]Post liked[/]" : "[yellow]Post like removed[/]");
    }

    private static async Task AddReplyInteractivelyAsync(JObject post, JObject data, GistService gist, string gistId, string username)
    {
        string? content = PromptTextEditor("Reply");
        if (content == null) return;
        AddReply(data, Value(post, "id"), username, content);
        await SaveDataAsync(data, gist, gistId);
        AnsiConsole.MarkupLine("[green]Reply added[/]");
    }

    private static async Task EditReplyInteractivelyAsync(JObject post, JObject data, GistService gist, string gistId, string username)
    {
        JObject? reply = SelectReply(post, "[cyan]Select your reply to edit[/]", username);
        if (reply == null) return;
        string? content = PromptTextEditor("Edit reply", Value(reply, "content"));
        if (content == null) return;
        reply["content"] = content;
        await SaveDataAsync(data, gist, gistId);
        AnsiConsole.MarkupLine("[green]Reply updated[/]");
    }

    private static async Task<JObject> LoadAsync(GistService gist, string gistId, string fileName, Func<JObject> emptyFactory)
    {
        try
        {
            string rawUrl = await gist.GetLatestRawUrlAsync(gistId, fileName);
            string content = await gist.DownloadContentAsync(rawUrl);
            return string.IsNullOrWhiteSpace(content) ? emptyFactory() : JObject.Parse(content);
        }
        catch (Exception ex) when (ex.Message.Contains("未找到文件", StringComparison.Ordinal))
        {
            return emptyFactory();
        }
    }

    private static JObject NewData() => new() { ["posts"] = new JArray(), ["chats"] = new JArray() };

    private static JObject NewLikesData() => new() { ["likes"] = new JObject() };

    private static async Task SaveDataAsync(JObject data, GistService gist, string gistId)
    {
        GetPosts(data);
        await gist.UpdateGistAsync(gistId, DataFileName, data.ToString(Formatting.Indented));
    }

    private static async Task SaveLikesAsync(JObject likes, GistService gist, string gistId)
    {
        GetLikesMap(likes);
        await gist.UpdateGistAsync(gistId, LikesFileName, likes.ToString(Formatting.Indented));
    }

    private static JArray GetPosts(JObject data)
    {
        if (data["posts"] is not JArray posts)
        {
            posts = new JArray();
            data["posts"] = posts;
        }
        return posts;
    }

    private static JArray GetReplies(JObject post)
    {
        if (post["replies"] is not JArray replies)
        {
            replies = new JArray();
            post["replies"] = replies;
        }
        return replies;
    }

    internal static JObject GetLikesMap(JObject likes)
    {
        if (likes["likes"] is not JObject map)
        {
            map = new JObject();
            likes["likes"] = map;
        }
        return map;
    }

    private static JArray GetLikers(JObject likes, string key)
    {
        JObject map = GetLikesMap(likes);
        if (map[key] is not JArray likers)
        {
            likers = new JArray();
            map[key] = likers;
        }
        return likers;
    }

    internal static string PostLikeKey(string postId) => $"post:{postId}";

    internal static string ReplyLikeKey(string replyId) => $"reply:{replyId}";

    internal static bool ToggleLike(JObject likes, string key, string username)
    {
        JArray likers = GetLikers(likes, key);
        JToken? existing = likers.FirstOrDefault(token =>
            string.Equals(token.Value<string>(), username, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            likers.Remove(existing);
            return false;
        }
        likers.Add(username);
        return true;
    }

    internal static int LikeCount(JObject likes, string key) => GetLikers(likes, key).Count;

    internal static bool HasLiked(JObject likes, string key, string username)
        => GetLikers(likes, key).Any(token =>
            string.Equals(token.Value<string>(), username, StringComparison.OrdinalIgnoreCase));

    private static void ShowPostCards(List<JObject> posts, JObject likes, string username, int page, int totalPages, int totalPosts)
    {
        AnsiConsole.Write(new Rule($"[cyan]Posts[/] [grey]page {page}/{totalPages} · {totalPosts} posts[/]").LeftJustified());
        foreach (JObject post in posts)
        {
            string key = PostLikeKey(Value(post, "id"));
            string meta = $"[grey]{Markup.Escape(Value(post, "author"))} · {Markup.Escape(FormatDate(Value(post, "createdAt")))}[/]";
            string stats = $"[grey]Likes: {LikeCount(likes, key)}{(HasLiked(likes, key, username) ? " (liked)" : string.Empty)}  |  Replies: {GetReplies(post).Count}[/]";
            AnsiConsole.Write(new Panel(new Markup($"{meta}\n\n{stats}"))
                .Header($" [cyan]{Markup.Escape(Value(post, "title"))}[/] ")
                .Border(BoxBorder.Rounded));
            WriteMarkdown(ExcerptLines(Value(post, "content"), 240));
            AnsiConsole.WriteLine();
        }
    }

    private static void ShowPostDetail(JObject post, JObject likes, string username)
    {
        AnsiConsole.WriteLine();
        AnsiConsole.Write(new Rule($"[cyan]{Markup.Escape(Value(post, "title"))}[/]").LeftJustified());
        string key = PostLikeKey(Value(post, "id"));
        AnsiConsole.MarkupLine(
            $"[grey]by {Markup.Escape(Value(post, "author"))} · {Markup.Escape(FormatDate(Value(post, "createdAt")))}[/]  " +
            $"[grey]Likes: {LikeCount(likes, key)}{(HasLiked(likes, key, username) ? " (liked)" : string.Empty)}  |  Replies: {GetReplies(post).Count}[/]");
        AnsiConsole.WriteLine();
        WriteMarkdown(Value(post, "content"));
        AnsiConsole.WriteLine();

        if (post["attachment"] is JObject attachment)
        {
            long.TryParse(Value(attachment, "size"), out long attachmentSize);
            AnsiConsole.MarkupLine(
                $"[yellow]Archive:[/] {Markup.Escape(Value(attachment, "name"))} " +
                $"[grey]{Markup.Escape(Value(attachment, "fileCount"))} files · " +
                $"{Markup.Escape(FarPackageCommand.FormatSize(attachmentSize))}[/]");
            AnsiConsole.WriteLine();
        }

        JArray replies = GetReplies(post);
        if (replies.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]No replies yet.[/]");
            return;
        }

        AnsiConsole.Write(new Rule("[cyan]Replies[/]").LeftJustified());
        foreach (JObject reply in replies.OfType<JObject>())
        {
            string replyKey = ReplyLikeKey(Value(reply, "id"));
            AnsiConsole.MarkupLine(
                $"[grey]{Markup.Escape(Value(reply, "author"))} · {Markup.Escape(FormatDate(Value(reply, "createdAt")))}[/]  " +
                $"[grey]Likes: {LikeCount(likes, replyKey)}{(HasLiked(likes, replyKey, username) ? " (liked)" : string.Empty)}[/]");
            WriteMarkdown(Value(reply, "content"));
            AnsiConsole.WriteLine();
        }
    }

    private static MarkdownRenderOptions MarkdownOptions
    {
        get
        {
            int width = 100;
            try { width = Math.Clamp(Console.WindowWidth, 40, 160); }
            catch { /* Redirected output has no console width. */ }
            return new MarkdownRenderOptions
            {
                ConsoleWidth = width,
                Theme = ConsoleTheme.Default,
                UseHyperlinks = true
            };
        }
    }

    private static void WriteMarkdown(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            AnsiConsole.MarkupLine("[grey](empty)[/]");
            return;
        }
        string rendered = MarkdownConsole.Render(content, MarkdownOptions);
        AnsiConsole.Write(new Text(rendered));
    }

    private static string? PromptTextEditor(string label, string initialText = "")
    {
        var lines = string.IsNullOrEmpty(initialText)
            ? new List<string>()
            : initialText.Replace("\r\n", "\n").Split('\n').ToList();

        AnsiConsole.MarkupLine($"[cyan]{Markup.Escape(label)}[/] [grey]- multi-line text box[/]");
        AnsiConsole.MarkupLine("[grey]Commands: /done submit  /cancel discard  /clear reset[/]");
        while (true)
        {
            ShowEditorPreview(lines);
            string raw = AnsiConsole.Prompt(new TextPrompt<string>("[grey]> [/]").AllowEmpty());
            string command = raw.Trim();
            if (command == "/done")
            {
                string content = string.Join('\n', lines).TrimEnd();
                if (string.IsNullOrWhiteSpace(content))
                {
                    AnsiConsole.MarkupLine("[red]Content cannot be empty.[/]");
                    continue;
                }
                return content;
            }
            if (command == "/cancel") return null;
            if (command == "/clear")
            {
                lines.Clear();
                continue;
            }
            lines.Add(raw);
        }
    }

    private static void ShowEditorPreview(List<string> lines)
    {
        AnsiConsole.Write(new Rule("[cyan]Markdown preview[/]").LeftJustified());
        WriteMarkdown(string.Join('\n', lines));
        AnsiConsole.Write(new Rule());
    }

    internal static string CreatePost(JObject data, string author, string title, string content, JObject? attachment = null)
    {
        string id = NewId();
        var post = new JObject
        {
            ["id"] = id,
            ["author"] = author,
            ["title"] = title,
            ["content"] = content,
            ["createdAt"] = DateTimeOffset.UtcNow.ToString("O"),
            ["replies"] = new JArray()
        };
        if (attachment != null) post["attachment"] = attachment.DeepClone();
        GetPosts(data).Add(post);
        return id;
    }

    internal static JObject? FindPost(JObject data, string postId)
        => GetPosts(data).OfType<JObject>()
            .FirstOrDefault(post => string.Equals(Value(post, "id"), postId, StringComparison.OrdinalIgnoreCase));

    internal static string AddReply(JObject data, string postId, string author, string content)
    {
        JObject post = FindPost(data, postId)
            ?? throw new InvalidOperationException($"Post {postId} was not found.");
        string id = NewId();
        GetReplies(post).Add(new JObject
        {
            ["id"] = id,
            ["author"] = author,
            ["content"] = content,
            ["createdAt"] = DateTimeOffset.UtcNow.ToString("O")
        });
        return id;
    }

    private static async Task CreatePostAsync(JObject data, GistService gist, string gistId, string username)
    {
        string title = PromptRequired("Title");
        string? content = PromptTextEditor("Post content");
        if (content == null) return;

        JObject? attachment = null;
        bool attach = AnsiConsole.Confirm("Attach a .far archive from the current directory?", defaultValue: false);
        if (attach) attachment = FarPackageCommand.PickLocalAttachment();

        string id = CreatePost(data, username, title, content, attachment);
        await SaveDataAsync(data, gist, gistId);
        AnsiConsole.MarkupLine($"[green]Post created[/] [grey]({ShortId(id)})[/]");
    }

    private static JObject? SelectPost(JObject data, string title)
        => SelectPostFrom(GetPosts(data).OfType<JObject>().ToList(), title);

    private static JObject? SelectPostFrom(List<JObject> posts, string title)
    {
        if (posts.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]No posts yet.[/]");
            return null;
        }

        List<string> choices = posts
            .Select((post, index) => Markup.Escape($"{index + 1}. [{ShortId(Value(post, "id"))}] {Value(post, "title")} - {Value(post, "author")}"))
            .ToList();
        string selected = AnsiConsole.Prompt(new SelectionPrompt<string>().Title(title).AddChoices(choices));
        int selectedIndex = choices.IndexOf(selected);
        return selectedIndex >= 0 ? posts[selectedIndex] : null;
    }

    private static JObject? SelectReply(JObject post, string title, string? authorOnly = null)
    {
        List<JObject> replies = GetReplies(post).OfType<JObject>()
            .Where(reply => authorOnly == null
                || string.Equals(Value(reply, "author"), authorOnly, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (replies.Count == 0)
        {
            AnsiConsole.MarkupLine("[yellow]No matching replies.[/]");
            return null;
        }

        List<string> choices = replies
            .Select((reply, index) => Markup.Escape($"{index + 1}. {Value(reply, "author")}: {Excerpt(Value(reply, "content"), 60)}"))
            .ToList();
        string selected = AnsiConsole.Prompt(new SelectionPrompt<string>().Title(title).AddChoices(choices));
        int selectedIndex = choices.IndexOf(selected);
        return selectedIndex >= 0 ? replies[selectedIndex] : null;
    }

    private static string PromptRequired(string label)
        => AnsiConsole.Prompt(new TextPrompt<string>($"{label}: ")
            .Validate(value => string.IsNullOrWhiteSpace(value)
                ? ValidationResult.Error($"{label} cannot be empty.")
                : ValidationResult.Success()));

    private static string NewId()
        => DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmssfff") + "-" + Guid.NewGuid().ToString("N")[..4];

    private static string ShortId(string id) => id.Length <= 8 ? id : id[..8];

    private static string Excerpt(string content, int maxLength)
    {
        string oneLine = content.Replace("\r", " ").Replace("\n", " ").Trim();
        return oneLine.Length <= maxLength ? oneLine : oneLine[..maxLength] + "...";
    }

    private static string ExcerptLines(string content, int maxLength)
    {
        string text = content.Replace("\r\n", "\n").Trim();
        return text.Length <= maxLength ? text : text[..maxLength] + "\n...";
    }

    private static string FormatDate(string raw)
        => DateTimeOffset.TryParse(raw, out DateTimeOffset value)
            ? value.LocalDateTime.ToString("yyyy-MM-dd HH:mm")
            : raw;

    private static string Value(JObject obj, string key) => obj[key]?.ToString() ?? string.Empty;
}
