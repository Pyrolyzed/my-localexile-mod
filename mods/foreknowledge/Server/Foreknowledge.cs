using System.Collections.Concurrent;
using GameServer.Core.Protocol.Instance;
using GameServer.Modding;

// Foreknowledge: a unique Lapis Amulet with "Ignore all level requirements".
//
// The client half (client-assets/patches/foreknowledge.datpatch.json, merged by Waypoint through LECE) gives the client
// the unique's name (Words), its modifier (Mods, on a dead Stats slot with the "Ignore all level requirements" stat
// description), its art (an ItemVisualIdentity clone of Ashes of the Stars') and its flavour text. The constants below
// must stay equal to the values in that file.
//
// This server half registers the same modifier, art and name with the server's catalogs, puts the unique in the general
// unique drop pool at chase-unique (T1) weight, and waives level requirements for whoever wears it, through
// Item.LevelRequirementOf: the server's own equip, socket and stat checks and the level requirement byte the client is
// sent with each item all read it (Game.SentLevelRequirement). Skill gems are not covered: their level requirement comes
// from the client's own gem data, which the server cannot change.
public sealed class ForeknowledgeMod : IMod, IDisposable
{
    public const string UniqueName = "Foreknowledge";
    public const string BaseTypeId = "Metadata/Items/Amulets/Amulet5"; // Lapis Amulet
    public const string ModRowId = "ForeknowledgeIgnoreLevelRequirementsUnique__1";
    public const ushort ModHash = 29038;
    public const string VisualId = "UniqueAmuletForeknowledge";
    public const ushort VisualHash = 36632;
    public const uint NameWordHash = 1412995019; // Murmur2("Foreknowledge"), as the server computes a synthetic name
    // Stats row 2744, one of the 30 dead stock stats LECE lets a mod take over (allocateDeadStat, preferredSlot 2744).
    public const string StatId = "old_do_not_use_life_leech_from_attack_damage_permyriad_vs_chilled_enemies";
    public const string Flavour = "It remembers a future you have not yet lived,\r\nand lends you the strength of who you will become.";

    public sealed record Choices(double DropWeight, double RuthlessDropWeight, int MinDropLevel);

    // The wrapper below outlives this load when another mod wraps Item.LevelRequirementOf after it, so it reads its
    // state through this box and goes inert (pass-through) when this load is disposed.
    sealed class State
    {
        public volatile bool Active = true;
        public Func<Item, int>? Previous;
        public readonly ConcurrentDictionary<Player, bool> Online = new();
    }

    State? _state;
    Func<Item, int>? _wrapper;

    public void Load(IModContext mod)
    {
        string owner = mod.Manifest.Id;
        var choices = mod.Settings<Choices>();
        uint stat = Stat.Of(StatId);

        ItemCatalog.RegisterWordOverlay(owner, NameWordHash);
        ItemCatalog.RegisterVisualOverlay(owner, VisualId, VisualHash);
        ModCatalog.RegisterOverlay(owner, new ModCatalog.Mod(-1, ModRowId, ModHash, "", Domain: 1, GenerationType: 3,
            Level: 1, Stats: [new ModCatalog.ModStat(stat, 1, 1) { Scalable = false }]));

        double normal = Math.Clamp(choices.DropWeight, 0, 1);
        double ruthless = Math.Clamp(choices.RuthlessDropWeight, 0, 1);
        UniqueCatalog.RegisterOverlay(owner, new UniqueCatalog.Definition(UniqueName, BaseTypeId, [ModRowId])
        {
            NameWordHash = NameWordHash,
            VisualIdentityHash = VisualHash,
            VisualIdentityId = VisualId,
            FlavourText = Flavour,
            DropWeight = normal,
            RuthlessDropWeight = ruthless,
            MinDropLevel = choices.MinDropLevel > 0 ? choices.MinDropLevel : null,
        }, normal, ruthless);

        var state = new State { Previous = Item.LevelRequirementOf };
        _state = state;
        _wrapper = item => LevelRequirement(state, item);
        Item.LevelRequirementOf = _wrapper;

        // The players in game, for the paths where the server has no acting player (a stat rebuild off the connection's
        // own messages): with one player online, theirs is the only amulet that can count.
        GameEvents.AreaTick.Add(owner, GameEvents.Always((player, _) =>
        {
            state.Online[player] = Wears(player);
            return Task.CompletedTask;
        }));
        GameEvents.PlayerLeaving.Add(owner, (player, _) =>
        {
            state.Online.TryRemove(player, out bool _);
            return Task.CompletedTask;
        });

        mod.Log($"{UniqueName}: Lapis Amulet unique registered (drop weight {normal}, Ruthless {ruthless}" +
            (choices.MinDropLevel > 0 ? $", from area level {choices.MinDropLevel}" : "") + $"); stat {StatId} = {stat}");
    }

    public void Dispose()
    {
        if (_state is not { } state) return;
        state.Active = false;
        if (ReferenceEquals(Item.LevelRequirementOf, _wrapper)) Item.LevelRequirementOf = state.Previous;
        state.Online.Clear();
        _state = null;
        _wrapper = null;
    }

    static int LevelRequirement(State state, Item item)
    {
        int required = state.Previous?.Invoke(item) ?? 0;
        if (!state.Active || required <= 0) return required;
        if (IsForeknowledge(item)) return 0;
        return WearerInContext(state) ? 0 : required;
    }

    // The player the server is working for on this call: the one whose view is being written, else the one whose
    // messages are being handled, else the only player online.
    static bool WearerInContext(State state)
    {
        if ((Program.ViewOf.Value ?? Program.ActingPlayer.Value) is { } player) return Wears(player);
        bool? only = null;
        foreach (var (online, wears) in state.Online)
        {
            if (online.Closed) { state.Online.TryRemove(online, out bool _); continue; }
            if (only is not null) return false;
            only = wears;
        }
        return only == true;
    }

    static bool Wears(Player player)
    {
        try
        {
            foreach (var worn in Game.ItemsOf(player).Items(PlayerInventories.Amulet))
                if (IsForeknowledge(worn.Item)) return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or KeyNotFoundException or NullReferenceException)
        {
            // A connection still being set up (no character yet) wears nothing.
        }
        return false;
    }

    static bool IsForeknowledge(Item item)
    {
        foreach (var mod in item.Mods)
            if (mod.Hash == ModHash) return true;
        return false;
    }
}
