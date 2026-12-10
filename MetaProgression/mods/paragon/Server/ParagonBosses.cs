// Which kills are pinnacle bosses, and which of those are uber fights.
//
// The table follows the Atlas module's own pinnacle list (Modules/Core/World/Atlas/AtlasModule.cs, IsPinnacleOrAtziriBoss): a boss
// counts only in its own arena, so a Maven memory or a Sirus apparition elsewhere does not. The three Incarnations (Secrets of
// the Atlas) are added with their uber arenas. An uber fight is told apart as the server's own boss drops and Uber*Defeated flags
// do it: an area level of 85 or more (the uber fragments open the arenas at 85), the uber fragment rows, Uber Atziri's Alluring
// Abyss, or an Incarnation's _Uber arena.

public static class ParagonBosses
{
    public sealed record Encounter(string Name, bool AlwaysUber);

    const string UberElderArena = "MapWorldsElderArenaUber";
    const string UberElderElder = "Metadata/Monsters/AtlasBosses/TheElder/TheElderUber";
    const string UberElderShaper = "Metadata/Monsters/AtlasBosses/TheShaperBossUberElder";

    static readonly Dictionary<(string Area, string Variety), Encounter> Encounters = new()
    {
        [("MapAtziri1", "Metadata/Monsters/Atziri/Atziri")] = new("Atziri", false),
        [("MapAtziri2", "Metadata/Monsters/Atziri/Atziri2")] = new("Uber Atziri", true),
        [("MapWorldsShapersRealm", "Metadata/Monsters/AtlasBosses/TheShaperBoss")] = new("The Shaper", false),
        [("MapAtlasShapersRealm", "Metadata/Monsters/AtlasBosses/TheShaperBoss")] = new("The Shaper", false),
        [("MapWorldsElderArena", "Metadata/Monsters/AtlasBosses/TheElder/TheElder")] = new("The Elder", false),
        [(UberElderArena, UberElderElder)] = new("Uber Elder", false),
        [(UberElderArena, UberElderShaper)] = new("Uber Elder", false),
        [("AtlasExilesBoss5", "Metadata/Monsters/AtlasExiles/AtlasExile5")] = new("Sirus", false),
        [("MavenBoss", "Metadata/Monsters/MavenBoss/MavenBrainBoss")] = new("The Maven", false),
        [("MapWorldsPrimordialBoss3", "Metadata/Monsters/AtlasInvaders/CleansingMonsters/CleansingBoss")] = new("The Searing Exarch", false),
        [("MapWorldsPrimordialBoss4", "Metadata/Monsters/AtlasInvaders/ConsumeMonsters/ConsumeBoss")] = new("The Eater of Worlds", false),
        [("Synthesis_MapBoss", "Metadata/Monsters/LeagueSynthesis/SynthesisVenariusBoss")] = new("Venarius", false),
        [("MapWorldsMemoryBoss1", "Metadata/Monsters/AtlasMemory/AngerBoss")] = new("The Incarnation of Fear", false),
        [("MapWorldsMemoryBoss1_Uber", "Metadata/Monsters/AtlasMemory/AngerBossUBER")] = new("The Incarnation of Fear", true),
        [("MapWorldsMemoryBoss2", "Metadata/Monsters/AtlasMemory/IgnoranceBoss/IgnoranceBoss")] = new("The Incarnation of Neglect", false),
        [("MapWorldsMemoryBoss2_Uber", "Metadata/Monsters/AtlasMemory/IgnoranceBoss/IgnoranceBossUBER")] = new("The Incarnation of Neglect", true),
        [("MapWorldsMemoryBoss3", "Metadata/Monsters/AtlasMemory/BenevolenceBoss")] = new("The Incarnation of Dread", false),
        [("MapWorldsMemoryBoss3_Uber", "Metadata/Monsters/AtlasMemory/BenevolenceBossUBER")] = new("The Incarnation of Dread", true),
    };

    // The uber fragments' map device item rows (the Atlas module's IsUberBossRun).
    const int FirstUberFragmentRow = 4179, LastUberFragmentRow = 4185;

    public static Encounter? Find(string areaId, string varietyId) =>
        Encounters.TryGetValue((areaId, varietyId), out var encounter) ? encounter : null;

    public static bool IsUber(Encounter encounter, int areaLevel, int mapItemRow) =>
        encounter.AlwaysUber || areaLevel >= 85 || mapItemRow is >= FirstUberFragmentRow and <= LastUberFragmentRow;

    /// <summary>Uber Elder is beaten once both the Elder and the Shaper are dead: false while the other one lives.</summary>
    public static bool EncounterOver(string areaId, string varietyId, Func<string, bool> anotherAlive) =>
        areaId != UberElderArena || !anotherAlive(varietyId == UberElderElder ? UberElderShaper : UberElderElder);
}
