using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

public class GistService
{
    private readonly HttpClient _httpClient;
    public GistService(string personalAccessToken)
    {
        _httpClient = new HttpClient();
        _httpClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("MyGistApp", "1.0"));
        _httpClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", personalAccessToken);
    }
    public async Task<string> GetLatestRawUrlAsync(string gistId, string filename)
    {
        var response = await _httpClient.GetAsync($"https://api.github.com/gists/{gistId}");
        response.EnsureSuccessStatusCode();

        var json = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(json);

        var files = doc.RootElement.GetProperty("files");
        if (files.TryGetProperty(filename, out var fileElement))
        {
            return fileElement.GetProperty("raw_url").GetString();
        }

        throw new Exception($"在 Gist {gistId} 中未找到文件: {filename}");
    }
    public async Task<string> DownloadContentAsync(string rawUrl)
    {
        var cacheBusterUrl = $"{rawUrl}?_={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
        return await _httpClient.GetStringAsync(cacheBusterUrl);
    }
    public async Task UpdateGistAsync(string gistId, string filename, string newContent)
    {
        var payload = new
        {
            files = new Dictionary<string, object>
            {
                { filename, new { content = newContent } }
            }
        };

        var response = await _httpClient.PatchAsJsonAsync($"https://api.github.com/gists/{gistId}", payload);
        response.EnsureSuccessStatusCode();
    }
}