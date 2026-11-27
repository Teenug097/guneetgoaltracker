using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Microsoft.Windows.Widgets;
using Microsoft.Windows.Widgets.Providers;

namespace ValuesWidget;

[ComVisible(true)]
[ComDefaultInterface(typeof(IWidgetProvider))]
[Guid("2F7C1E64-7E52-4C8B-9C9F-6B1E1D3A8A51")]
public sealed class WidgetProvider : IWidgetProvider, IWidgetProvider2
{
    public static readonly ManualResetEvent EmptyWidgetListEvent = new(false);

    private sealed class State
    {
        public required string Id;
        public string Size = "medium";
        public bool Active;
        public bool Customizing;
        public string? Message;
        public bool Busy;
    }

    private static readonly Dictionary<string, State> Widgets = new();
    private static readonly object Lock = new();
    private static Timer? refreshTimer;

    public WidgetProvider()
    {
        // Pick up widgets that were already pinned before this process started.
        try
        {
            foreach (var info in WidgetManager.GetDefault().GetWidgetInfos())
            {
                var ctx = info.WidgetContext;
                lock (Lock)
                {
                    if (!Widgets.ContainsKey(ctx.Id))
                        Widgets[ctx.Id] = new State { Id = ctx.Id, Size = SizeName(ctx.Size), Active = ctx.IsActive };
                }
                _ = UpdateAsync(ctx.Id, force: false);
            }
        }
        catch (Exception ex) { Log.Write("Recover widgets failed: " + ex.Message); }
        refreshTimer ??= new Timer(_ => RefreshActive(), null, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(5));
    }

    private static string SizeName(WidgetSize s) => s switch
    {
        WidgetSize.Small => "small",
        WidgetSize.Large => "large",
        _ => "medium",
    };

    // ---------- IWidgetProvider ----------
    public void CreateWidget(WidgetContext widgetContext)
    {
        lock (Lock) Widgets[widgetContext.Id] = new State { Id = widgetContext.Id, Size = SizeName(widgetContext.Size), Active = true };
        Log.Write("CreateWidget " + widgetContext.Id);
        _ = UpdateAsync(widgetContext.Id, force: true);
    }

    public void DeleteWidget(string widgetId, string customState)
    {
        lock (Lock)
        {
            Widgets.Remove(widgetId);
            if (Widgets.Count == 0) EmptyWidgetListEvent.Set();
        }
        Log.Write("DeleteWidget " + widgetId);
    }

    public void OnActionInvoked(WidgetActionInvokedArgs actionInvokedArgs)
    {
        var id = actionInvokedArgs.WidgetContext.Id;
        var verb = actionInvokedArgs.Verb;
        var data = actionInvokedArgs.Data;
        _ = HandleActionAsync(id, verb, data);
    }

    public void OnWidgetContextChanged(WidgetContextChangedArgs contextChangedArgs)
    {
        var ctx = contextChangedArgs.WidgetContext;
        lock (Lock) { if (Widgets.TryGetValue(ctx.Id, out var s)) s.Size = SizeName(ctx.Size); }
        _ = UpdateAsync(ctx.Id, force: false);
    }

    public void Activate(WidgetContext widgetContext)
    {
        lock (Lock)
        {
            if (!Widgets.TryGetValue(widgetContext.Id, out var s))
                Widgets[widgetContext.Id] = s = new State { Id = widgetContext.Id };
            s.Active = true;
            s.Size = SizeName(widgetContext.Size);
        }
        _ = UpdateAsync(widgetContext.Id, force: true);
    }

    public void Deactivate(string widgetId)
    {
        lock (Lock) { if (Widgets.TryGetValue(widgetId, out var s)) s.Active = false; }
    }

    // ---------- IWidgetProvider2 ----------
    public void OnCustomizationRequested(WidgetCustomizationRequestedArgs customizationRequestedArgs)
    {
        var id = customizationRequestedArgs.WidgetContext.Id;
        lock (Lock) { if (Widgets.TryGetValue(id, out var s)) { s.Customizing = true; s.Message = null; } }
        _ = UpdateAsync(id, force: false);
    }

    // ---------- work ----------
    private static async Task HandleActionAsync(string id, string verb, string data)
    {
        State? s;
        lock (Lock) Widgets.TryGetValue(id, out s);
        if (s == null) return;
        try
        {
            JsonObject? d = null;
            try { d = string.IsNullOrWhiteSpace(data) ? null : JsonNode.Parse(data) as JsonObject; } catch { }
            switch (verb)
            {
                case "tick":
                    var goal = d?["goal"]?.GetValue<string>();
                    if (goal == null || s.Busy) return;
                    s.Busy = true;
                    try { await TrackerStore.ToggleTodayAsync(goal); s.Message = null; }
                    finally { s.Busy = false; }
                    break;
                case "connect":
                    var err = await TrackerStore.ConnectAsync(d?["token"]?.GetValue<string>() ?? "", d?["repo"]?.GetValue<string>() ?? "");
                    s.Message = err;
                    if (err == null) s.Customizing = false;
                    break;
                case "cancel":
                    s.Customizing = false; s.Message = null;
                    break;
                case "refresh":
                    s.Message = null;
                    break;
            }
        }
        catch (UnauthorizedAccessException) { s.Message = "GitHub refused the token. Use Customize to paste a new one."; }
        catch (HttpRequestException) { s.Message = "Can't reach GitHub. Your tap wasn't saved."; }
        catch (Exception ex) { Log.Write($"Action {verb} failed: {ex}"); s.Message = "That didn't save: " + ex.Message; }
        await UpdateAsync(id, force: verb is "refresh" or "connect");
    }

    private static void RefreshActive()
    {
        List<string> ids;
        lock (Lock) ids = Widgets.Values.Where(w => w.Active).Select(w => w.Id).ToList();
        foreach (var id in ids) _ = UpdateAsync(id, force: true);
    }

    private static async Task UpdateAsync(string id, bool force)
    {
        State? s;
        lock (Lock) Widgets.TryGetValue(id, out s);
        if (s == null) return;
        string template;
        try
        {
            if (!TrackerStore.IsConnected || s.Customizing)
                template = Cards.Setup(s.Message, canCancel: TrackerStore.IsConnected);
            else
            {
                var doc = await TrackerStore.GetAsync(force);
                template = Cards.Week(doc, s.Size, s.Message);
            }
        }
        catch (UnauthorizedAccessException) { template = Cards.Setup("GitHub refused the saved token. Paste a new one.", canCancel: false); }
        catch (Exception ex)
        {
            Log.Write("Update failed: " + ex);
            template = Cards.Problem("Can't load your goals right now. " + ex.Message);
        }
        try
        {
            WidgetManager.GetDefault().UpdateWidget(new WidgetUpdateRequestOptions(id) { Template = template, Data = "{}" });
        }
        catch (Exception ex) { Log.Write("UpdateWidget failed: " + ex); }
    }
}
