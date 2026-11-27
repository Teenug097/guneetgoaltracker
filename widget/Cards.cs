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
            list.Add(new Goal(id, o["t"]?.GetValue<string>() ?? "", Math.Max(1, target), o["d"]?.GetValue<string>(), hits.Count, hits.Contains(day)));
        }
        return list;
    }

    private static JsonObject Row(Goal g) => new()
    {
        ["type"] = "Container",
        ["spacing"] = "Small",
        ["selectAction"] = new JsonObject
        {
            ["type"] = "Action.Execute",
            ["verb"] = "tick",
            ["data"] = new JsonObject { ["goal"] = g.Id },
            ["tooltip"] = g.Today ? "Unmark today" : "Mark today",
        },
        ["items"] = new JsonArray(new JsonObject
        {
            ["type"] = "ColumnSet",
            ["columns"] = new JsonArray(
                new JsonObject { ["type"] = "Column", ["width"] = "auto", ["verticalContentAlignment"] = "Center", ["items"] = new JsonArray(Text(g.Today ? "●" : "○", color: AreaColor(g.Area), weight: "Bolder")) },
                new JsonObject { ["type"] = "Column", ["width"] = "stretch", ["verticalContentAlignment"] = "Center", ["items"] = new JsonArray(Text(g.Title)) },
                new JsonObject { ["type"] = "Column", ["width"] = "auto", ["verticalContentAlignment"] = "Center", ["items"] = new JsonArray(Text((g.Hits >= g.Target ? "✓ " : "") + $"{g.Hits}/{g.Target}", weight: "Bolder", color: g.Hits >= g.Target ? "Good" : null)) }
            ),
        }),
    };

    public static string Week(JsonObject doc, string size, string? message)
    {
        var today = DateTime.Today;
        var goals = ReadGoals(doc, today);
        int got = goals.Sum(g => Math.Min(g.Hits, g.Target)), need = goals.Sum(g => g.Target), met = goals.Count(g => g.Hits >= g.Target);
        var body = new JsonArray();

        if (size == "small")
        {
            body.Add(new JsonObject
            {
                ["type"] = "Container",
                ["selectAction"] = OpenApp(),
                ["items"] = new JsonArray(
                    Text($"{got}/{need}", size: "ExtraLarge", weight: "Bolder"),
                    Text("this week", subtle: true, spacing: "None"),
                    Text($"{met} of {goals.Count} goals met", wrap: true, spacing: "Medium")),
            });
            return Card(body).ToJsonString();
        }

        body.Add(new JsonObject
        {
            ["type"] = "ColumnSet",
            ["columns"] = new JsonArray(
                new JsonObject { ["type"] = "Column", ["width"] = "auto", ["items"] = new JsonArray(Text($"{got}/{need}", size: "Large", weight: "Bolder")) },
                new JsonObject { ["type"] = "Column", ["width"] = "stretch", ["verticalContentAlignment"] = "Center", ["items"] = new JsonArray(Text($"this week · {met} of {goals.Count} met", subtle: true)) }),
        });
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
            for (int i = 0; i < goals.Count; i++) (i < half ? left : right).Add(Row(goals[i]));
            body.Add(new JsonObject
            {
                ["type"] = "ColumnSet",
                ["spacing"] = "Medium",
                ["columns"] = new JsonArray(
                    new JsonObject { ["type"] = "Column", ["width"] = "stretch", ["items"] = left },
                    new JsonObject { ["type"] = "Column", ["width"] = "stretch", ["items"] = right }),
            });
            body.Add(Text("Tap a goal to mark today", subtle: true, size: "Small", spacing: "Medium"));
            return Card(body).ToJsonString();
        }

        // medium: what is still open this week, in your order
        const int max = 7;
        var open = goals.Where(g => g.Hits < g.Target).ToList();
        if (open.Count == 0)
        {
            body.Add(Text("Every weekly goal is done. Nice week.", wrap: true, weight: "Bolder", color: "Good", spacing: "Medium"));
            return Card(body, new JsonArray(OpenApp())).ToJsonString();
        }
        foreach (var g in open.Take(max)) body.Add(Row(g));
        var more = open.Count - max;
        body.Add(new JsonObject
        {
            ["type"] = "TextBlock",
            ["text"] = more > 0 ? $"+{more} more · tap a goal to mark today" : "Tap a goal to mark today",
            ["isSubtle"] = true,
            ["size"] = "Small",
            ["spacing"] = "Small",
        });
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
