using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using ParagonShared;

// Paragon: a Diablo III-style ledger for LocalExile.
//
// Earning: GameEvents.MapCompleted (a map's boss objective, the same moment the Atlas marks the map completed) gives Paragon XP
// by tier; GameEvents.Kill (every kill the player is credited with, minions' included) gives pinnacle and uber boss XP
// (ParagonBosses.cs). Each instance pays once per profile.
// Spending: points go into bonuses (ParagonRules.cs), whose stats join the character's own stat sources through
// GameEvents.PlayerStatSources, as items and passives do, so attributes and life/mana pools are built from them.
// Storage: data/mods/paragon/profiles/, one file per account (or account and league), ParagonStore.cs.
// Interface: the /paragon chat command, and the LECE client half's panel over ParagonBridge.cs.
public sealed class ParagonMod : IMod, IDisposable
{
    const string Usage = "/paragon [stats | spend <bonus> [points|max] | respec [confirm] | ui | help]";

    string _owner = ParagonProtocol.ModId;
    ParagonRules _rules = null!;
    ParagonStore _store = null!;
    readonly ParagonBridge _bridge = new();
    // The stats each profile's points add, built once per change (PlayerStatSources runs on every stat rebuild).
    readonly ConcurrentDictionary<string, IReadOnlyDictionary<uint, int>> _stats = new(StringComparer.Ordinal);
    // "<profile>|<award id>": what already paid, so a map or a boss pays once however its events repeat.
    readonly ConcurrentDictionary<string, DateTime> _awarded = new(StringComparer.Ordinal);
    // Each connection's profile key, and the connections whose stats this mod has added to.
    readonly ConditionalWeakTable<Player, string> _keys = new();
    volatile bool _active;

    ParagonSettings S => _rules.Settings;

    public void Load(IModContext mod)
    {
        _owner = mod.Manifest.Id;
        _rules = new ParagonRules(mod.Settings<ParagonSettings>());
        _store = new ParagonStore(Path.Combine("data", "mods", _owner), mod.Log);
        _active = true;

        GameEvents.PlayerStatSources.Add(_owner, AddStats);
        GameEvents.MapCompleted.Add(_owner, OnMapCompleted);
        GameEvents.Kill.Add(_owner, OnKill);
        GameEvents.Command(_owner, "paragon", Usage, RunCommand);
        Client.OnRuleset(_owner, ParagonBridge.HostRulesetId, (channel, payload) => _bridge.Receive(channel, payload, OnClientMessage));

        mod.Log($"Paragon: {(S.LeagueScoped ? "per account and league" : "account-wide")}, {(S.Pooled ? "pooled" : "rotating")} points, " +
            $"map {S.MapBaseXp:0.##} + {S.MapXpPerTier:0.##}/tier XP, boss {S.BossXp:0.##}, uber {S.UberBossXp:0.##} (x{S.XpMultiplier:0.##}); " +
            $"level N costs {S.LevelBaseXp:0.##} x (N+1)^{S.LevelExponent:0.##}; profiles in {_store.Folder}.");
    }

    public void Dispose()
    {
        // The host releases the subscriptions. Without them, the next stat rebuild of each character this mod added stats to
        // drops the Paragon bonuses: ask for one now.
        _active = false;
        foreach (var (player, _) in _keys)
            if (!player.Closed)
                try { global::Game.InvalidatePlayerStatSources(player); }
                catch (Exception ex) when (ex is InvalidOperationException or NullReferenceException) { }
        _keys.Clear();
        _stats.Clear();
    }

    // ---- Who ---------------------------------------------------------------------------------------------------------

    /// <summary>The profile a connection plays with: its account (and league, with the league scope).</summary>
    string? KeyOf(Player player)
    {
        if (_keys.TryGetValue(player, out var known)) return known;
        IPlayer who;
        try { who = Program.PlayerOf(player); }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException or NullReferenceException) { return null; }
        string? account = string.IsNullOrWhiteSpace(who.Account) ? null : who.Account;
        if (account is null)
        {
            // No account (a connection still being set up): its character, if it has one yet.
            if (string.IsNullOrWhiteSpace(who.Character)) return null;
            account = "character:" + who.Character;
        }
        string key = S.LeagueScoped ? $"{account}@{who.LeagueId}" : account;
        _keys.AddOrUpdate(player, key);
        return key;
    }

    // ---- Stats -------------------------------------------------------------------------------------------------------

    Dictionary<uint, int> AddStats(Player player, Dictionary<uint, int> sources)
    {
        if (!_active || KeyOf(player) is not { } key) return sources;
        var stats = _stats.GetOrAdd(key, k => _rules.StatsOf(_store.Read(k)));
        if (stats.Count == 0) return sources;
        var result = new Dictionary<uint, int>(sources);
        foreach (var (stat, value) in stats)
            result[stat] = (int)Math.Clamp((long)result.GetValueOrDefault(stat) + value, int.MinValue, int.MaxValue);
        return result;
    }

    async Task RefreshStats(Player player, string key)
    {
        _stats.TryRemove(key, out _);
        if (player.Closed) return;
        global::Game.InvalidatePlayerStatSources(player);
        await Program.WorldOf(Program.PlayerOf(player)).RefreshStats();
    }

    // ---- Earning -----------------------------------------------------------------------------------------------------

    async Task OnMapCompleted(Player player)
    {
        if (!_active) return;
        var who = Program.PlayerOf(player);
        int tier = Math.Max(0, global::Game.MapRunOf(player)?.Area.Tier ?? 0);
        double xp = S.MapBaseXp + S.MapXpPerTier * tier;
        await Award(player, $"map|{who.AreaId}|{who.Seed}", xp, tier > 0 ? $"tier {tier} map completed" : "map completed", p => p.Maps++);
    }

    void OnKill(KillContext kill)
    {
        if (!_active) return;
        var player = kill.Player;
        string areaId = player.Layout.Id;
        if (ParagonBosses.Find(areaId, kill.VarietyId) is not { } encounter) return;
        var run = global::Game.MapRunOf(player);
        bool uber = ParagonBosses.IsUber(encounter, run?.Area.Level ?? 0, run?.ItemRow ?? 0);
        var monster = kill.Monster;
        string variety = kill.VarietyId;
        kill.Later(async () =>
        {
            if (!_active) return;
            if (!ParagonBosses.EncounterOver(areaId, variety, other => player.Area.Monsters.Values.Any(m =>
                    !ReferenceEquals(m, monster) && !m.Dead && m.Life > 0 && m.Variety?.Id == other)))
                return;
            var who = Program.PlayerOf(player);
            string name = uber && !encounter.Name.StartsWith("Uber ", StringComparison.Ordinal) ? "Uber " + encounter.Name : encounter.Name;
            await Award(player, $"boss|{areaId}|{who.Seed}|{encounter.Name}", uber ? S.UberBossXp : S.BossXp, $"{name} defeated",
                uber ? p => p.UberBosses++ : p => p.Bosses++);
        });
    }

    async Task Award(Player player, string awardId, double amount, string reason, Action<ParagonProfile> count)
    {
        if (KeyOf(player) is not { } key || !_awarded.TryAdd($"{key}|{awardId}", DateTime.UtcNow)) return;
        PruneAwards();
        long xp = (long)Math.Round(Math.Clamp(amount * S.XpMultiplier, 0, 1e15));
        var (before, after) = _store.Change(key, p =>
        {
            long old = p.Xp;
            p.Xp = old > long.MaxValue - xp ? long.MaxValue : old + xp;
            count(p);
            return ((old, p.Xp), true);
        });
        int from = _rules.LevelOf(before).Level;
        var to = _rules.LevelOf(after);
        var who = Program.PlayerOf(player);
        if (S.AnnounceXp && xp > 0)
            await who.Tell(to.Need > 0
                ? $"Paragon: +{xp:N0} XP ({reason}). {to.Into:N0} / {to.Need:N0} to level {to.Level + 1}."
                : $"Paragon: +{xp:N0} XP ({reason}).");
        if (to.Level > from) await who.Tell(LevelUpText(key, from, to.Level));
        if (_bridge.HasClient(player))
            await PushState(player, key, 0, to.Level > from ? $"Paragon level {to.Level}!" : "", false);
    }

    void PruneAwards()
    {
        if (_awarded.Count < 4096) return;
        var cutoff = DateTime.UtcNow.AddHours(-12);
        foreach (var (id, at) in _awarded)
            if (at < cutoff) _awarded.TryRemove(id, out _);
    }

    string LevelUpText(string key, int from, int to)
    {
        var profile = _store.Read(key);
        var text = new StringBuilder($"Paragon level {to}! ");
        int per = Math.Max(1, S.PointsPerLevel);
        if (S.Pooled)
            text.Append($"+{(to - from) * per} {Plural((to - from) * per, "point")}; {_rules.Unspent(profile, to, 0)} unspent.");
        else
        {
            var gained = new int[ParagonRules.Categories];
            for (int level = from + 1; level <= to; level++) gained[(level - 1) % ParagonRules.Categories] += per;
            text.Append(string.Join(", ", gained.Select((n, c) => (n, c)).Where(g => g.n > 0)
                .Select(g => $"+{g.n} {ParagonRules.CategoryName(g.c)}")));
            text.Append(". Unspent: ").Append(UnspentText(profile, to)).Append('.');
        }
        text.Append(" Spend them with /paragon (or the Paragon panel, Alt+P).");
        return text.ToString();
    }

    string UnspentText(ParagonProfile profile, int level) => S.Pooled
        ? $"{Math.Max(0, _rules.Unspent(profile, level, 0))}"
        : string.Join(", ", Enumerable.Range(0, ParagonRules.Categories)
            .Select(c => $"{ParagonRules.CategoryName(c)} {Math.Max(0, _rules.Unspent(profile, level, c))}"));

    // ---- Spending and respec -----------------------------------------------------------------------------------------

    async Task<(string Message, bool Error)> Spend(Player player, string key, string bonusName, int wanted)
    {
        if (_rules.Find(bonusName) is not { } bonus)
            return ($"There is no Paragon bonus '{bonusName}'. /paragon stats lists them.", true);
        var (spent, refusal) = _store.Change(key, p =>
        {
            var (n, why) = _rules.Spendable(p, _rules.LevelOf(p.Xp).Level, bonus, wanted);
            if (n <= 0) return ((0, why), false);
            p.Points[bonus.Key] = p.PointsIn(bonus.Key) + n;
            return ((n, (string?)null), true);
        });
        if (spent <= 0) return (refusal ?? "Nothing was spent.", true);
        await RefreshStats(player, key);
        int now = _store.Read(key).PointsIn(bonus.Key);
        return ($"+{spent} {Plural(spent, "point")} in {bonus.Name}: {bonus.Describe(now)}.", false);
    }

    async Task<(string Message, bool Error)> Respec(Player player, string key, bool confirm)
    {
        var profile = _store.Read(key);
        int points = _rules.SpentTotal(profile);
        if (points == 0) return ("Nothing to respec: no Paragon points are allocated.", true);
        bool free = _rules.OverAllocated(profile, _rules.LevelOf(profile.Xp).Level);
        long cost = free ? 0 : _rules.RespecCost(profile);
        var world = Program.WorldOf(Program.PlayerOf(player));
        if (!confirm)
            return (free
                ? $"A full respec refunds all {points} {Plural(points, "point")} for free (more points are allocated than your level grants). /paragon respec confirm"
                : $"A full respec refunds all {points} {Plural(points, "point")} for {cost:N0} gold; you have {world.Gold:N0}. /paragon respec confirm", false);
        if (cost > 0)
        {
            uint before = world.Gold;
            if (before < cost) return ($"A Paragon respec costs {cost:N0} gold; you have {before:N0}.", true);
            uint after = await world.AddGoldAsync(-cost, "Paragon respec");
            if (before - (long)after != cost)
            {
                if (after < before) await world.AddGoldAsync(before - (long)after, "Paragon respec refund");
                return ("The gold could not be taken, so nothing was refunded.", true);
            }
        }
        _store.Change(key, p =>
        {
            p.Points.Clear();
            p.Respecs++;
            p.GoldSpent += cost;
            return (0, true);
        });
        await RefreshStats(player, key);
        return (cost > 0
            ? $"Paragon respec: {points} {Plural(points, "point")} refunded for {cost:N0} gold."
            : $"Paragon respec: {points} {Plural(points, "point")} refunded.", false);
    }

    // ---- The chat command (the interface without the client half) ----------------------------------------------------

    async Task RunCommand(Player player, string[] args)
    {
        Func<string, Task> reply = player.Commands is { } commands ? commands.Reply : Program.PlayerOf(player).Tell;
        if (KeyOf(player) is not { } key)
        {
            await reply("Paragon: your character is not in game yet.");
            return;
        }
        string verb = args.Length > 0 ? args[0].ToLowerInvariant() : "";
        switch (verb)
        {
            case "" or "status":
                await reply(Summary(key));
                break;
            case "stats" or "list" or "bonuses":
                await reply(BonusList(key));
                break;
            case "spend" or "add":
            {
                if (args.Length < 2)
                {
                    await reply("Usage: /paragon spend <bonus> [points|max]. /paragon stats lists the bonuses.");
                    break;
                }
                int wanted = 1;
                string bonus = args[1];
                if (args.Length > 2)
                {
                    string amount = args[^1];
                    if (amount.Equals("max", StringComparison.OrdinalIgnoreCase) || amount.Equals("all", StringComparison.OrdinalIgnoreCase))
                        wanted = 0;
                    else if (int.TryParse(amount, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n > 0)
                        wanted = n;
                    else
                    {
                        await reply($"'{amount}' is not a number of points: /paragon spend <bonus> [points|max].");
                        break;
                    }
                    if (args.Length > 3) bonus = string.Join(' ', args[1..^1]);
                }
                var (message, _) = await Spend(player, key, bonus, wanted);
                await reply(message);
                await PushIfClient(player, key);
                break;
            }
            case "respec" or "reset":
            {
                bool confirm = args.Length > 1 && args[1].Equals("confirm", StringComparison.OrdinalIgnoreCase);
                var (message, _) = await Respec(player, key, confirm);
                await reply(message);
                await PushIfClient(player, key);
                break;
            }
            case "ui" or "open" or "panel":
                if (_bridge.HasClient(player))
                    await _bridge.Send(player, ParagonProtocol.OpenType, "{\"open\":true}", "paragon: open panel");
                else
                    await reply("The Paragon panel needs the mod's LECE client half (paragon.Client.dll, installed by Waypoint with the mod). " +
                        "Everything also works from chat: " + Usage);
                break;
            default:
                await reply("Paragon commands:\n" +
                    "/paragon: your level, XP, unspent points and bonuses\n" +
                    "/paragon stats: every bonus, with its name to spend on\n" +
                    "/paragon spend <bonus> [points|max]: put points into a bonus (one by default)\n" +
                    "/paragon respec: the price of a full respec; /paragon respec confirm pays it\n" +
                    "/paragon ui: open the Paragon panel (LECE client half; also Alt+P)");
                break;
        }
    }

    Task PushIfClient(Player player, string key) =>
        _bridge.HasClient(player) ? PushState(player, key, 0, "", false) : Task.CompletedTask;

    string Summary(string key)
    {
        var profile = _store.Read(key);
        var (level, into, need) = _rules.LevelOf(profile.Xp);
        var text = new StringBuilder();
        text.Append($"Paragon level {level}");
        text.Append(need > 0 ? $" ({into:N0} / {need:N0} XP to level {level + 1})" : " (maximum level)");
        text.Append(S.LeagueScoped ? $", {key}.\n" : ".\n");
        text.Append($"Earned from {profile.Maps:N0} {Plural(profile.Maps, "map")}, {profile.Bosses:N0} pinnacle {Plural(profile.Bosses, "boss", "bosses")} " +
            $"and {profile.UberBosses:N0} uber {Plural(profile.UberBosses, "boss", "bosses")}.\n");
        text.Append("Unspent: ").Append(UnspentText(profile, level)).Append(".\n");
        var owned = _rules.Bonuses.Where(b => profile.PointsIn(b.Key) > 0).Select(b => b.Describe(profile.PointsIn(b.Key))).ToList();
        text.Append(owned.Count == 0 ? "No bonuses yet." : "Bonuses: " + string.Join("; ", owned) + ".");
        if (_rules.OverAllocated(profile, level)) text.Append("\nMore points are allocated than your level grants: /paragon respec is free.");
        text.Append("\n/paragon stats lists the bonuses; /paragon help lists the commands.");
        return text.ToString();
    }

    string BonusList(string key)
    {
        var profile = _store.Read(key);
        int level = _rules.LevelOf(profile.Xp).Level;
        var text = new StringBuilder();
        for (int c = 0; c < ParagonRules.Categories; c++)
        {
            text.Append($"{ParagonRules.CategoryName(c)} ({Math.Max(0, _rules.Unspent(profile, level, c))} unspent{(S.Pooled ? ", shared pool" : "")}):\n");
            foreach (var bonus in _rules.Bonuses.Where(b => b.Category == c))
            {
                int points = profile.PointsIn(bonus.Key);
                string cap = bonus.MaxPoints > 0 ? $"{points}/{bonus.MaxPoints}" : $"{points}";
                string next = bonus.MaxPoints > 0 && points >= bonus.MaxPoints ? "capped" : $"next point: {bonus.Describe(points + 1)}";
                text.Append($"  {bonus.Key}: {bonus.Describe(points)} [{cap} pts, {next}]\n");
            }
        }
        text.Append("/paragon spend <bonus> [points|max]");
        return text.ToString();
    }

    static string Plural(long n, string one, string? many = null) => n == 1 ? one : many ?? one + "s";

    // ---- The client half ---------------------------------------------------------------------------------------------

    async Task OnClientMessage(Player player, string type, JsonElement message)
    {
        if (!_active || KeyOf(player) is not { } key) return;
        long requestId = Number(message, "requestId");
        switch (type)
        {
            case ParagonProtocol.StateRequestType:
                await PushState(player, key, requestId, "", false);
                break;
            case ParagonProtocol.SpendType:
            {
                var (text, error) = await Spend(player, key, Text(message, "stat"), (int)Math.Clamp(Number(message, "points"), int.MinValue, int.MaxValue));
                await PushState(player, key, requestId, text, error);
                break;
            }
            case ParagonProtocol.RespecType:
            {
                var (text, error) = await Respec(player, key, Flag(message, "confirm"));
                await PushState(player, key, requestId, text, error);
                break;
            }
        }
    }

    Task PushState(Player player, string key, long requestId, string message, bool error) =>
        _bridge.Send(player, ParagonProtocol.StateType, StateJson(player, key, requestId, message, error), "paragon: state");

    string StateJson(Player player, string key, long requestId, string message, bool error)
    {
        var profile = _store.Read(key);
        var (level, into, need) = _rules.LevelOf(profile.Xp);
        bool over = _rules.OverAllocated(profile, level);
        long gold = 0;
        try { gold = Program.WorldOf(Program.PlayerOf(player)).Gold; }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException or NullReferenceException) { }
        int unspent = S.Pooled
            ? Math.Max(0, _rules.Unspent(profile, level, 0))
            : Enumerable.Range(0, ParagonRules.Categories).Sum(c => Math.Max(0, _rules.Unspent(profile, level, c)));

        return ParagonBridge.Json(w =>
        {
            w.WriteStartObject();
            w.WriteNumber("requestId", requestId);
            w.WriteString("owner", key);
            w.WriteNumber("level", level);
            w.WriteNumber("maxLevel", S.MaxLevel);
            w.WriteNumber("xp", profile.Xp);
            w.WriteNumber("xpIntoLevel", into);
            w.WriteNumber("xpForLevel", need);
            w.WriteBoolean("pooled", S.Pooled);
            w.WriteNumber("unspent", unspent);
            w.WriteStartArray("categories");
            for (int c = 0; c < ParagonRules.Categories; c++)
            {
                w.WriteStartObject();
                w.WriteString("key", ParagonProtocol.CategoryKeys[c]);
                w.WriteString("name", ParagonRules.CategoryName(c));
                w.WriteNumber("earned", S.Pooled ? _rules.EarnedTotal(level) : _rules.Earned(level, c));
                w.WriteNumber("spent", _rules.Spent(profile, c));
                w.WriteNumber("unspent", Math.Max(0, _rules.Unspent(profile, level, c)));
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartArray("stats");
            foreach (var bonus in _rules.Bonuses)
            {
                int points = profile.PointsIn(bonus.Key);
                bool capped = bonus.MaxPoints > 0 && points >= bonus.MaxPoints;
                w.WriteStartObject();
                w.WriteString("key", bonus.Key);
                w.WriteString("category", ParagonProtocol.CategoryKeys[bonus.Category]);
                w.WriteString("name", bonus.Name);
                w.WriteString("current", bonus.Describe(points));
                w.WriteString("next", capped ? "" : bonus.Describe(points + 1));
                w.WriteNumber("points", points);
                w.WriteNumber("maxPoints", bonus.MaxPoints);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteNumber("maps", profile.Maps);
            w.WriteNumber("bosses", profile.Bosses);
            w.WriteNumber("uberBosses", profile.UberBosses);
            w.WriteNumber("respecCost", over ? 0 : _rules.RespecCost(profile));
            w.WriteBoolean("respecFree", over);
            w.WriteNumber("gold", gold);
            w.WriteBoolean("overAllocated", over);
            w.WriteString("message", message);
            w.WriteBoolean("isError", error);
            w.WriteEndObject();
        });
    }

    static JsonElement? Property(JsonElement json, string name)
    {
        if (json.ValueKind != JsonValueKind.Object) return null;
        foreach (var property in json.EnumerateObject())
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) return property.Value;
        return null;
    }

    static long Number(JsonElement json, string name) =>
        Property(json, name) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt64(out long n) ? n : 0;

    static string Text(JsonElement json, string name) =>
        Property(json, name) is { ValueKind: JsonValueKind.String } v ? v.GetString() ?? "" : "";

    static bool Flag(JsonElement json, string name) =>
        Property(json, name) is { ValueKind: JsonValueKind.True };
}
