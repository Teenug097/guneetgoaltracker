using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Windows.Security.Credentials;
using Windows.Storage;

namespace ValuesWidget;

/// <summary>Reads and writes data.json in the private GitHub repo, same format as the web app.</summary>
internal static class TrackerStore
{
    public const string WebUrl = "https://teenug097.github.io/guneetgoaltracker/";
    public const string DefaultRepo = "Teenug097/guneetgoaltracker-data";
    private const string VaultResource = "ValuesTracker.GitHub";
    private const string VaultUser = "token";
    private const string RepoKey = "repo";

    private static readonly HttpClient Http = CreateClient();
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static JsonObject? cached;
    private static DateTime cachedAt = DateTime.MinValue;

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("ValuesTrackerWidget/1.0");
        c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        c.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        return c;
    }

    // ---------- settings ----------
    public static string? Token
    {
        get
        {
            try
            {
                var cred = new PasswordVault().Retrieve(VaultResource, VaultUser);
                cred.RetrievePassword();
                return string.IsNullOrWhiteSpace(cred.Password) ? null : cred.Password;
            }
            catch { return null; }
        }
    }

    public static string Repo
    {
        get => ApplicationData.Current.LocalSettings.Values[RepoKey] as string ?? DefaultRepo;
        private set => ApplicationData.Current.LocalSettings.Values[RepoKey] = value;
    }

    public static bool IsConnected => Token != null;

    /// <summary>Checks the token against the repo, then stores both. Returns an error message or null.</summary>
    public static async Task<string?> ConnectAsync(string token, string repo)
    {
        token = token.Trim();
        repo = string.IsNullOrWhiteSpace(repo) ? DefaultRepo : repo.Trim();
        if (token.Length == 0 && Token == null) return "Paste your token first.";
        if (!System.Text.RegularExpressions.Regex.IsMatch(repo, @"^[\w.-]+/[\w.-]+$")) return "Repo should look like owner/name.";
        var useToken = token.Length > 0 ? token : Token!;
        try
        {
            using var req = Request(HttpMethod.Get, repo, useToken);
            using var res = await Http.SendAsync(req);
            if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return "GitHub refused that token. It needs Contents read and write on " + repo + ".";
            if (!res.IsSuccessStatusCode && res.StatusCode != HttpStatusCode.NotFound)
                return "GitHub error " + (int)res.StatusCode + ".";
        }
        catch (Exception ex)
        {
            Log.Write("Connect failed: " + ex.Message);
            return "Can't reach GitHub right now.";
        }
        var vault = new PasswordVault();
        try { foreach (var c in vault.FindAllByResource(VaultResource)) vault.Remove(c); } catch { }
        vault.Add(new PasswordCredential(VaultResource, VaultUser, useToken));
        Repo = repo;
        cached = null;
        return null;
    }

    // ---------- reads ----------
    /// <summary>Latest data, from a short cache unless forced.</summary>
    public static async Task<JsonObject> GetAsync(bool force = false)
    {
        if (!force && cached != null && DateTime.UtcNow - cachedAt < TimeSpan.FromSeconds(30)) return cached;
        await Gate.WaitAsync();
        try
        {
            var (doc, _) = await FetchAsync();
            cached = doc; cachedAt = DateTime.UtcNow;
            return doc;
        }
        finally { Gate.Release(); }
    }

    // ---------- writes ----------
    /// <summary>Toggles today for one weekly goal, merging with any change made elsewhere.</summary>
    public static async Task ToggleTodayAsync(string goalId)
    {
        var today = DateTime.Today;
        var week = WeekKey(today);
        var day = (int)today.DayOfWeek; // Sunday = 0, same as the web app
        await Gate.WaitAsync();
        try
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                var (doc, sha) = await FetchAsync();
                var checks = doc["checks"] as JsonObject ?? new JsonObject();
                doc["checks"] = checks;
                var w = checks[week] as JsonObject ?? new JsonObject();
                checks[week] = w;
                var arr = w[goalId] as JsonArray ?? new JsonArray();
                w[goalId] = arr;
                var existing = arr.FirstOrDefault(n => n != null && n.GetValue<int>() == day);
                if (existing != null) arr.Remove(existing); else arr.Add(day);
                var newSha = await PutAsync(doc, sha, "Update from Windows widget");
                if (newSha != null) { cached = doc; cachedAt = DateTime.UtcNow; return; }
            }
            throw new InvalidOperationException("Data kept changing, try again.");
        }
        finally { Gate.Release(); }
    }

    // ---------- helpers ----------
    public static DateTime WeekStart(DateTime d) => d.Date.AddDays(-(int)d.DayOfWeek);
    public static string WeekKey(DateTime d) => WeekStart(d).ToString("yyyy-MM-dd");

    private static HttpRequestMessage Request(HttpMethod method, string repo, string token)
    {
        var url = $"https://api.github.com/repos/{repo}/contents/data.json";
        if (method == HttpMethod.Get) url += "?ref=main&t=" + DateTime.UtcNow.Ticks;
        var req = new HttpRequestMessage(method, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        return req;
    }

    private static async Task<(JsonObject doc, string? sha)> FetchAsync()
    {
        var token = Token ?? throw new UnauthorizedAccessException("Not connected");
        using var req = Request(HttpMethod.Get, Repo, token);
        using var res = await Http.SendAsync(req);
        if (res.StatusCode == HttpStatusCode.NotFound) return (Empty(), null);
        if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new UnauthorizedAccessException("Token refused");
        res.EnsureSuccessStatusCode();
        var body = JsonNode.Parse(await res.Content.ReadAsStringAsync())!.AsObject();
        var b64 = (body["content"]?.GetValue<string>() ?? "").Replace("\n", "").Replace("\r", "");
        var json = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
        var doc = JsonNode.Parse(json) as JsonObject ?? Empty();
        return (doc, body["sha"]?.GetValue<string>());
    }

    /// <summary>Returns the new sha, or null when the file changed underneath (caller retries).</summary>
    private static async Task<string?> PutAsync(JsonObject doc, string? sha, string message)
    {
        var token = Token ?? throw new UnauthorizedAccessException("Not connected");
        var text = doc.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n";
        var payload = new JsonObject
        {
            ["message"] = message,
            ["content"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(text)),
            ["branch"] = "main",
        };
        if (sha != null) payload["sha"] = sha;
        using var req = Request(HttpMethod.Put, Repo, token);
        req.Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");
        using var res = await Http.SendAsync(req);
        if (res.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity) return null;
        if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) throw new UnauthorizedAccessException("Token refused");
        res.EnsureSuccessStatusCode();
        var body = JsonNode.Parse(await res.Content.ReadAsStringAsync())!.AsObject();
        return body["content"]?["sha"]?.GetValue<string>() ?? "";
    }

    private static JsonObject Empty() => new()
    {
        ["v"] = 2,
        ["goals"] = new JsonArray(),
        ["checks"] = new JsonObject(),
        ["big"] = new JsonArray(),
    };
}

internal static class Log
{
    private static readonly object Lock = new();
    public static void Write(string line)
    {
        try
        {
            var path = Path.Combine(ApplicationData.Current.LocalFolder.Path, "widget.log");
            lock (Lock)
            {
                if (File.Exists(path) && new FileInfo(path).Length > 200_000) File.Delete(path);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
            }
        }
        catch { }
    }
}
