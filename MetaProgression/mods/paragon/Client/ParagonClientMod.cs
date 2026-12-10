using System.Globalization;
using LocalExile.Client.Sdk;
using LocalExile.Client.Sdk.Engine;
using ParagonShared;

namespace Paragon.Client;

/// <summary>
/// The Paragon panel: an LECE overlay window (Alt+P, or /paragon ui) and a tab in the overlay's Mod-Tab Hub. It only shows
/// what the server half sends (ParagonState) and sends back what the player clicks; every rule is the server's.
/// </summary>
public sealed class ParagonClientMod : IClientMod
{
    const int VkP = 0x50;
    static readonly int[] SpendSteps = [1, 5];

    IClientContext? _ctx;
    ParagonState? _state;
    bool _open;
    bool _showedOverlay;
    long _nextRequest;
    long _pendingRequest;
    DateTime _pendingSince;
    bool _respecArmed;
    string _status = "";
    bool _statusError;

    public void Load(IClientContext context)
    {
        _ctx = context;
        var game = context.Game;
        context.TrackDisposable(context.Net.On<ParagonState>(state => OnGameThread(() => OnState(state)), ParagonProtocol.StateType));
        context.TrackDisposable(context.Net.On<ParagonOpen>(_ => OnGameThread(() => SetOpen(true)), ParagonProtocol.OpenType));
        context.TrackDisposable(game.Overlay.RegisterRenderer("paragon.panel", DrawWindow, priority: 50, drawWhenHidden: false));
        context.TrackDisposable(game.Overlay.RegisterTab(
            new OverlayTabDescriptor("paragon", "Paragon", Summary: "Paragon levels and ledger", OwnerModId: ParagonProtocol.ModId), DrawBody));
        context.TrackDisposable(game.Input.Keybinds.Register("paragon.toggle", "Paragon: show or hide the panel",
            KeyChord.FromKey(VkP, KeyModifiers.Alt), Toggle, allowWhenTextInputFocused: false, suppressGameInput: true));
        game.Lifecycle.AreaEntered += OnAreaEntered;
        game.Lifecycle.Disconnected += OnDisconnected;
        game.Overlay.VisibilityChanged += OnOverlayVisibility;
        if (!string.IsNullOrEmpty(game.Lifecycle.CurrentAreaId)) RequestState();
    }

    public void Unload()
    {
        if (_ctx is not { } ctx) return;
        ctx.Game.Lifecycle.AreaEntered -= OnAreaEntered;
        ctx.Game.Lifecycle.Disconnected -= OnDisconnected;
        ctx.Game.Overlay.VisibilityChanged -= OnOverlayVisibility;
        if (_showedOverlay && ctx.Game.Overlay.IsVisible) ctx.Game.Overlay.IsVisible = false;
        _showedOverlay = false;
        _open = false;
        _state = null;
        _ctx = null;
    }

    void OnGameThread(Action action)
    {
        if (_ctx is not { } ctx) return;
        if (ctx.Scheduler.IsOnGameThread) action();
        else ctx.Scheduler.RunOnGameThread(() => { if (_ctx is not null) action(); });
    }

    // ---- Server messages ---------------------------------------------------------------------------------------------

    void OnState(ParagonState state)
    {
        bool answer = state.RequestId != 0 && state.RequestId == _pendingRequest;
        if (answer) _pendingRequest = 0;
        int previousLevel = _state?.Level ?? state.Level;
        _state = state;
        if (!string.IsNullOrEmpty(state.Message))
        {
            if (answer || _open)
            {
                _status = state.Message;
                _statusError = state.IsError;
            }
            // News nobody asked for (a level-up while mapping): a toast, panel open or not.
            if (state.RequestId == 0 && state.Level > previousLevel)
                _ctx?.Game.Toasts.Show("Paragon", $"{state.Message} {state.Unspent} unspent {(state.Unspent == 1 ? "point" : "points")} (Alt+P).",
                    ToastSeverity.Success, TimeSpan.FromSeconds(6));
        }
    }

    void OnAreaEntered(AreaEventArgs _)
    {
        // A new area is a new server connection: it learns again that this client has the panel.
        _pendingRequest = 0;
        RequestState();
    }

    void OnDisconnected(string? _)
    {
        _pendingRequest = 0;
        _state = null;
    }

    void OnOverlayVisibility(bool visible)
    {
        if (visible) return;
        // The overlay was hidden (Insert, or Escape): the panel goes with it.
        _open = false;
        _showedOverlay = false;
        _respecArmed = false;
    }

    // ---- Requests ----------------------------------------------------------------------------------------------------

    bool Busy => _pendingRequest != 0 && DateTime.UtcNow - _pendingSince < TimeSpan.FromSeconds(3);

    long NextRequest()
    {
        _pendingRequest = ++_nextRequest;
        _pendingSince = DateTime.UtcNow;
        return _pendingRequest;
    }

    void RequestState()
    {
        if (_ctx is not { } ctx) return;
        try { ctx.Net.Send(new ParagonStateRequest(NextRequest()), ParagonProtocol.StateRequestType); }
        catch (InvalidOperationException ex) { ctx.Logger.Warn($"Paragon: state request not sent: {ex.Message}"); }
    }

    void Spend(string stat, int points)
    {
        if (_ctx is not { } ctx || Busy) return;
        _respecArmed = false;
        ctx.Net.Send(new ParagonSpendRequest(NextRequest(), stat, points), ParagonProtocol.SpendType);
    }

    void Respec(bool confirm)
    {
        if (_ctx is not { } ctx || Busy) return;
        ctx.Net.Send(new ParagonRespecRequest(NextRequest(), confirm), ParagonProtocol.RespecType);
    }

    // ---- Opening -----------------------------------------------------------------------------------------------------

    void Toggle() => SetOpen(!_open);

    void SetOpen(bool open)
    {
        if (_ctx is not { } ctx) return;
        var overlay = ctx.Game.Overlay;
        if (open && !overlay.IsAvailable)
        {
            ctx.Game.Toasts.Show("Paragon", "The Paragon panel needs the DirectX 12 or Vulkan renderer. Type /paragon in chat instead.",
                ToastSeverity.Warning, TimeSpan.FromSeconds(6));
            return;
        }
        _open = open;
        _respecArmed = false;
        if (open)
        {
            _status = "";
            RequestState();
            // The overlay takes the mouse only while it is visible: show it, and hide it again on close if it was hidden.
            if (!overlay.IsVisible)
            {
                overlay.IsVisible = true;
                _showedOverlay = true;
            }
        }
        else if (_showedOverlay)
        {
            _showedOverlay = false;
            if (overlay.IsVisible) overlay.IsVisible = false;
        }
    }

    // ---- Drawing -----------------------------------------------------------------------------------------------------

    void DrawWindow(IOverlayDraw ui)
    {
        if (!_open) return;
        float scale = ui.Scale;
        ui.SetNextWindowSize(640f * scale, 560f * scale, OverlayCond.FirstUseEver);
        bool open = true;
        ui.BeginWindow("Paragon###paragon_panel", ref open, OverlayWindowFlags.NoCollapse);
        DrawBody(ui);
        ui.EndWindow();
        if (!open) SetOpen(false);
    }

    void DrawBody(IOverlayDraw ui)
    {
        float scale = ui.Scale;
        if (_state is not { } s)
        {
            ui.TextDisabled(Busy ? "Asking the server..." : "No answer from the server: is the paragon mod loaded? (/mod)");
            if (!Busy && ui.Button("Ask again")) RequestState();
            return;
        }

        // Level, XP, what earned it.
        ui.TextColored(OverlayColors.Gold, $"Paragon Level {s.Level:N0}");
        if (s.MaxLevel > 0)
        {
            ui.SameLine();
            ui.TextDisabled($"(cap {s.MaxLevel:N0})");
        }
        if (s.XpForLevel > 0)
            ui.ProgressBar(Math.Clamp((float)s.XpIntoLevel / s.XpForLevel, 0f, 1f), -1f, 0f,
                $"{s.XpIntoLevel:N0} / {s.XpForLevel:N0} XP to level {s.Level + 1:N0}");
        else
            ui.ProgressBar(1f, -1f, 0f, "Maximum level");
        ui.TextDisabled($"{s.Maps:N0} maps · {s.Bosses:N0} pinnacle bosses · {s.UberBosses:N0} uber bosses · {s.Xp:N0} XP in all");

        if (s.OverAllocated)
            ui.TextWrapped("More points are allocated than your level grants (a setting changed): your next respec is free.", OverlayColors.Warn);

        // Unspent points.
        ui.Spacing();
        if (s.Pooled)
            ui.TextColored(s.Unspent > 0 ? OverlayColors.Ok : OverlayColors.Muted, $"Unspent points: {s.Unspent:N0}");
        else
            ui.TextColored(s.Unspent > 0 ? OverlayColors.Ok : OverlayColors.Muted,
                "Unspent: " + string.Join(" · ", s.Categories.Select(c => $"{c.Name} {c.Unspent:N0}")));

        // One tab per category.
        ui.Spacing();
        ui.BeginTabBar("paragon_categories");
        foreach (var category in s.Categories)
        {
            string label = s.Pooled || category.Unspent == 0 ? category.Name : $"{category.Name} ({category.Unspent})";
            ui.BeginTabItem($"{label}###paragon_tab_{category.Key}");
            DrawCategory(ui, s, category, scale);
            ui.EndTabItem();
        }
        ui.EndTabBar();

        // Respec.
        ui.Spacing();
        ui.SeparatorText("Respec");
        int allocated = s.Stats.Sum(b => b.Points);
        if (allocated == 0)
            ui.TextDisabled("No points allocated.");
        else
        {
            string price = s.RespecFree ? "free" : $"{s.RespecCost:N0} gold (you have {s.Gold:N0})";
            ui.Text($"Refund all {allocated:N0} points: {price}.");
            bool affordable = s.RespecFree || s.Gold >= s.RespecCost;
            ui.BeginDisabled(Busy || !affordable);
            if (!_respecArmed)
            {
                if (ui.Button("Respec...###paragon_respec")) _respecArmed = true;
            }
            else
            {
                if (ui.Button("Confirm respec###paragon_respec_confirm")) { _respecArmed = false; Respec(confirm: true); }
                ui.SameLine();
                if (ui.Button("Cancel###paragon_respec_cancel")) _respecArmed = false;
            }
            ui.EndDisabled();
            if (!affordable) { ui.SameLine(); ui.TextColored(OverlayColors.Bad, "Not enough gold."); }
        }

        // The server's answer to the last click.
        if (_status.Length > 0)
        {
            ui.Spacing();
            ui.TextWrapped(_status, _statusError ? OverlayColors.Bad : OverlayColors.Ok);
        }
        ui.Spacing();
        ui.TextDisabled("Alt+P toggles this panel · /paragon help in chat");
    }

    void DrawCategory(IOverlayDraw ui, ParagonState s, ParagonCategoryView category, float scale)
    {
        int available = s.Pooled ? s.Unspent : category.Unspent;
        ui.TextDisabled(s.Pooled
            ? $"{category.Spent:N0} points spent here; {s.Unspent:N0} unspent in the shared pool."
            : $"{category.Earned:N0} {category.Name} points earned, {category.Spent:N0} spent.");
        ui.BeginTable($"paragon_table_{category.Key}", 4,
            OverlayTableFlags.BordersInnerH | OverlayTableFlags.RowBg | OverlayTableFlags.SizingStretchProp);
        ui.TableSetupColumn("Bonus", OverlayTableColumnFlags.WidthStretch, 1.6f);
        ui.TableSetupColumn("Points", OverlayTableColumnFlags.WidthFixed, 70f * scale);
        ui.TableSetupColumn("Next point", OverlayTableColumnFlags.WidthStretch, 1.2f);
        ui.TableSetupColumn("##spend", OverlayTableColumnFlags.WidthFixed, 150f * scale);
        ui.TableHeadersRow();
        foreach (var bonus in s.Stats.Where(b => b.Category == category.Key))
        {
            bool capped = bonus.MaxPoints > 0 && bonus.Points >= bonus.MaxPoints;
            ui.TableNextRow();
            ui.TableNextColumn();
            ui.Text(bonus.Name);
            ui.TextColored(bonus.Points > 0 ? OverlayColors.Accent : OverlayColors.Muted, bonus.Current);
            ui.TableNextColumn();
            ui.Text(bonus.MaxPoints > 0 ? $"{bonus.Points}/{bonus.MaxPoints}" : bonus.Points.ToString(CultureInfo.InvariantCulture));
            ui.TableNextColumn();
            if (capped) ui.TextDisabled("Capped");
            else ui.TextDisabled(bonus.Next);
            ui.TableNextColumn();
            ui.BeginDisabled(Busy || capped || available <= 0);
            foreach (int step in SpendSteps)
            {
                if (ui.SmallButton($"+{step}##{bonus.Key}_{step}")) Spend(bonus.Key, step);
                ui.SameLine();
            }
            if (ui.SmallButton($"Max##{bonus.Key}_max")) Spend(bonus.Key, 0);
            ui.EndDisabled();
        }
        ui.EndTable();
    }
}
