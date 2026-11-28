using System.Text.Json.Nodes;

namespace ValuesWidget;

/// <summary>Builds the Adaptive Cards the Widgets Board shows. Data is inlined, so the data payload is "{}".</summary>
internal static class Cards
{
    private static string AreaColor(string? area) => area switch
    {
        "kj" => "Attention",
        "fr" => "Warning",
        "wk" => "Good",
        _ => "Accent",
    };

    private static JsonObject Card(JsonArray body, JsonArray? actions = null)
    {
        var card = new JsonObject
        {
            ["type"] = "AdaptiveCard",
            ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
            ["version"] = "1.5",
            ["body"] = body,
        };
        if (actions != null) card["actions"] = actions;
        return card;
    }

    private static JsonObject Text(string text, string? size = null, string? weight = null, string? color = null, bool subtle = false, bool wrap = false, string? spacing = null)
    {
        var t = new JsonObject { ["type"] = "TextBlock", ["text"] = text, ["wrap"] = wrap };
        if (size != null) t["size"] = size;
        if (weight != null) t["weight"] = weight;
        if (color != null) t["color"] = color;
        if (subtle) t["isSubtle"] = true;
        if (spacing != null) t["spacing"] = spacing;
        return t;
    }

    private static JsonObject OpenApp() => new() { ["type"] = "Action.OpenUrl", ["url"] = TrackerStore.WebUrl, ["title"] = "Open tracker" };

    private record Goal(string Id, string Title, int Target, string? Area, int Hits, bool Today);

    private static List<Goal> ReadGoals(JsonObject doc, DateTime today)
    {
        var week = doc["checks"]?[TrackerStore.WeekKey(today)] as JsonObject;
        var day = (int)today.DayOfWeek;
        var list = new List<Goal>();
        foreach (var g in doc["goals"] as JsonArray ?? new JsonArray())
        {
            if (g is not JsonObject o) continue;
            var id = o["id"]?.GetValue<string>() ?? "";
            var hits = (week?[id] as JsonArray)?.Where(n => n != null).Select(n => n!.GetValue<int>()).ToList() ?? new List<int>();
            int target = 1;
            try { target = o["n"]?.GetValue<int>() ?? 1; } catch { }
            var label = o["s"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(label)) label = o["t"]?.GetValue<string>() ?? "";
            list.Add(new Goal(id, label, Math.Max(1, target), o["d"]?.GetValue<string>(), hits.Count, hits.Contains(day)));
        }
        return list;
    }

    private static string Dots(Goal g)
    {
        int filled = Math.Min(g.Hits, g.Target);
        var d = new string('●', filled) + new string('○', g.Target - filled);
        if (g.Hits > g.Target) d += $" +{g.Hits - g.Target}";
        return d;
    }

    private static JsonObject Col(string width, JsonNode item, string align = "Center") => new()
    {
        ["type"] = "Column",
        ["width"] = width,
        ["verticalContentAlignment"] = align,
        ["items"] = new JsonArray(item),
    };

    // One tappable row: today's box, the short name, this week's dots.
    private static JsonObject Row(Goal g, bool compact)
    {
        bool met = g.Hits >= g.Target;
        return new JsonObject
        {
            ["type"] = "Container",
            ["spacing"] = compact ? "None" : "Small",
            ["selectAction"] = new JsonObject
            {
                ["type"] = "Action.Execute",
                ["verb"] = "tick",
                ["data"] = new JsonObject { ["goal"] = g.Id },
                ["tooltip"] = g.Today ? "Unmark today" : "Done today",
            },
            ["items"] = new JsonArray(new JsonObject
            {
                ["type"] = "ColumnSet",
                ["columns"] = new JsonArray(
                    Col("auto", Text(g.Today ? "☑" : "☐", color: g.Today ? AreaColor(g.Area) : null, size: "Medium")),
                    Col("stretch", Text(g.Title, weight: g.Today ? "Bolder" : null)),
                    Col("auto", Text(met ? Dots(g) + " ✓" : Dots(g), color: AreaColor(g.Area), weight: met ? "Bolder" : null, subtle: !met && g.Hits == 0))),
            }),
        };
    }

    private static JsonObject Header(DateTime today, int got, int need, int doneToday)
    {
        return new JsonObject
        {
            ["type"] = "ColumnSet",
            ["columns"] = new JsonArray(
                new JsonObject
                {
                    ["type"] = "Column", ["width"] = "stretch",
                    ["items"] = new JsonArray(
                        Text(today.ToString("dddd"), size: "Medium", weight: "Bolder"),
                        Text(doneToday == 1 ? "1 done today" : $"{doneToday} done today", subtle: true, spacing: "None")),
                },
                new JsonObject
                {
                    ["type"] = "Column", ["width"] = "auto", ["horizontalAlignment"] = "Right",
                    ["items"] = new JsonArray(
                        new JsonObject { ["type"] = "TextBlock", ["text"] = $"{got}/{need}", ["size"] = "Medium", ["weight"] = "Bolder", ["horizontalAlignment"] = "Right" },
                        new JsonObject { ["type"] = "TextBlock", ["text"] = "this week", ["isSubtle"] = true, ["spacing"] = "None", ["horizontalAlignment"] = "Right" }),
                }),
        };
    }

    public static string Week(JsonObject doc, string size, string? message)
    {
        var today = DateTime.Today;
        var goals = ReadGoals(doc, today);
        int got = goals.Sum(g => Math.Min(g.Hits, g.Target)), need = goals.Sum(g => g.Target);
        int doneToday = goals.Count(g => g.Today), metWeek = goals.Count(g => g.Hits >= g.Target);
        var body = new JsonArray();

        if (size == "small")
        {
            body.Add(new JsonObject
            {
                ["type"] = "Container",
                ["selectAction"] = OpenApp(),
                ["items"] = new JsonArray(
                    Text(today.ToString("dddd"), weight: "Bolder"),
                    Text($"{doneToday} done today", size: "Large", weight: "Bolder", spacing: "Small"),
                    Text($"{got}/{need} this week", subtle: true, spacing: "None"),
                    Text($"{metWeek} of {goals.Count} goals met", subtle: true, spacing: "None")),
            });
            return Card(body).ToJsonString();
        }

        body.Add(Header(today, got, need, doneToday));
        if (message != null) body.Add(Text(message, color: "Attention", wrap: true, size: "Small"));
        if (goals.Count == 0)
        {
            body.Add(Text("No weekly goals yet. Add them in the tracker.", wrap: true));
            return Card(body, new JsonArray(OpenApp())).ToJsonString();
        }

        if (size == "large")
        {
            int half = (goals.Count + 1) / 2;
            var left = new JsonArray(); var right = new JsonArray();
            for (int i = 0; i < goals.Count; i++) (i < half ? left : right).Add(Row(goals[i], compact: false));
            body.Add(new JsonObject
            {
                ["type"] = "ColumnSet",
                ["spacing"] = "Medium",
                ["separator"] = true,
                ["columns"] = new JsonArray(
                    new JsonObject { ["type"] = "Column", ["width"] = "stretch", ["items"] = left },
                    new JsonObject { ["type"] = "Column", ["width"] = "stretch", ["items"] = right }),
            });
            body.Add(Text("Tap a goal to check off today", subtle: true, size: "Small", spacing: "Medium"));
            return Card(body).ToJsonString();
        }

        // medium: what still needs doing this week, plus anything already checked today
        const int max = 5;
        var show = goals.Where(g => g.Hits < g.Target || g.Today).ToList();
        if (show.Count == 0)
        {
            body.Add(Text("Every weekly goal is done. Nice week.", wrap: true, weight: "Bolder", color: "Good", spacing: "Medium"));
            return Card(body, new JsonArray(OpenApp())).ToJsonString();
        }
        var list = new JsonObject { ["type"] = "Container", ["spacing"] = "Medium", ["separator"] = true, ["items"] = new JsonArray() };
        foreach (var g in show.Take(max)) ((JsonArray)list["items"]!).Add(Row(g, compact: false));
        body.Add(list);
        var hidden = show.Count - max;
        var doneNames = goals.Where(g => g.Hits >= g.Target && !g.Today).Select(g => g.Title).ToList();
        string foot = hidden > 0 ? $"+{hidden} more" : "";
        if (doneNames.Count > 0) foot += (foot.Length > 0 ? " · " : "") + "Done: " + string.Join(", ", doneNames);
        if (foot.Length == 0) foot = "Tap a goal to check off today";
        body.Add(Text(foot, subtle: true, size: "Small", spacing: "Small"));
        return Card(body).ToJsonString();
    }

    public static string Setup(string? message, bool canCancel)
    {
        var body = new JsonArray(
            Text("Connect your data", size: "Medium", weight: "Bolder"),
            Text("Paste a GitHub fine-grained token with Contents read and write on your data repo.", wrap: true, subtle: true),
            new JsonObject { ["type"] = "Input.Text", ["id"] = "token", ["placeholder"] = "Token", ["style"] = "Password", ["label"] = "Token" },
            new JsonObject { ["type"] = "Input.Text", ["id"] = "repo", ["value"] = TrackerStore.Repo, ["label"] = "Data repo (owner/name)" });
        if (message != null) body.Add(Text(message, color: "Attention", wrap: true));
        var actions = new JsonArray(new JsonObject { ["type"] = "Action.Execute", ["verb"] = "connect", ["title"] = "Connect" });
        if (canCancel) actions.Add(new JsonObject { ["type"] = "Action.Execute", ["verb"] = "cancel", ["title"] = "Cancel" });
        return Card(body, actions).ToJsonString();
    }

    public static string Problem(string message) => Card(
        new JsonArray(Text("Values Tracker", weight: "Bolder"), Text(message, wrap: true, color: "Attention")),
        new JsonArray(new JsonObject { ["type"] = "Action.Execute", ["verb"] = "refresh", ["title"] = "Try again" }, OpenApp())).ToJsonString();
}
