using System.Globalization;

// The Paragon ledger's rules: settings.json bound to records, the bonuses one point buys, the level curve and where each
// level's points go. Pure functions of the settings and a profile, so they are easy to check outside the server.

/// <summary>settings.json, as LocalExile binds it (names match, case aside; a group is a nested record).</summary>
public sealed record ParagonSettings(
    string Scope,
    double MapBaseXp,
    double MapXpPerTier,
    double BossXp,
    double UberBossXp,
    double XpMultiplier,
    double LevelBaseXp,
    double LevelExponent,
    int PointsPerLevel,
    int MaxLevel,
    string PointDistribution,
    int RespecBaseCost,
    int RespecCostPerPoint,
    bool AnnounceXp,
    ParagonCoreTuning Core,
    ParagonOffenseTuning Offense,
    ParagonDefenseTuning Defense,
    ParagonUtilityTuning Utility)
{
    public bool LeagueScoped => string.Equals(Scope, "league", StringComparison.OrdinalIgnoreCase);
    public bool Pooled => string.Equals(PointDistribution, "pooled", StringComparison.OrdinalIgnoreCase);
}

public sealed record ParagonCoreTuning(
    double Strength, int StrengthMax, double Dexterity, int DexterityMax, double Intelligence, int IntelligenceMax,
    double Life, int LifeMax, double MovementSpeed, int MovementSpeedMax);

public sealed record ParagonOffenseTuning(
    double Damage, int DamageMax, double AttackAndCastSpeed, int AttackAndCastSpeedMax,
    double CriticalChance, int CriticalChanceMax, double CriticalMultiplier, int CriticalMultiplierMax);

public sealed record ParagonDefenseTuning(
    double LifePercent, int LifePercentMax, double Defences, int DefencesMax,
    double ElementalResistances, int ElementalResistancesMax, double LifeRegeneration, int LifeRegenerationMax);

public sealed record ParagonUtilityTuning(
    double ItemRarity, int ItemRarityMax, double AreaOfEffect, int AreaOfEffectMax,
    double FlaskCharges, int FlaskChargesMax, double CooldownRecovery, int CooldownRecoveryMax);

/// <summary>
/// One ledger bonus. A point is worth <see cref="PerPoint"/> in display units; the stat gets
/// floor(points × PerPoint × <see cref="Scale"/>), because the game's stats are whole numbers (Life Regeneration's stat is per
/// minute, so its scale is 60 and its display unit is % per second).
/// </summary>
public sealed record ParagonBonus(string Key, int Category, string Name, string Format, uint[] Stats, int Scale, int Decimals,
    double PerPoint, int MaxPoints)
{
    public int Clamp(int points) => MaxPoints > 0 ? Math.Min(points, MaxPoints) : points;

    /// <summary>The value each of <see cref="Stats"/> gets for this many points.</summary>
    public int StatValue(int points)
    {
        double raw = Math.Max(0, Clamp(points)) * PerPoint * Scale;
        return raw >= int.MaxValue ? int.MaxValue : (int)Math.Floor(raw + 1e-9);
    }

    public string Describe(int points) =>
        string.Format(CultureInfo.InvariantCulture, Format,
            (StatValue(points) / (double)Scale).ToString("0." + new string('#', Math.Max(Decimals, 0)), CultureInfo.InvariantCulture));
}

public sealed class ParagonRules
{
    public const int Categories = 4;
    // A guard for curves whose levels cost (next to) nothing: past this, extra XP buys no more levels.
    public const int LevelCeiling = 100_000;

    public ParagonSettings Settings { get; }
    public IReadOnlyList<ParagonBonus> Bonuses { get; }
    readonly Dictionary<string, ParagonBonus> _byKey;

    public ParagonRules(ParagonSettings settings)
    {
        Settings = settings;
        var c = settings.Core;
        var o = settings.Offense;
        var d = settings.Defense;
        var u = settings.Utility;
        Bonuses =
        [
            new("strength", 0, "Strength", "+{0} to Strength", [Stat.AdditionalStrength], 1, 0, c.Strength, c.StrengthMax),
            new("dexterity", 0, "Dexterity", "+{0} to Dexterity", [Stat.AdditionalDexterity], 1, 0, c.Dexterity, c.DexterityMax),
            new("intelligence", 0, "Intelligence", "+{0} to Intelligence", [Stat.AdditionalIntelligence], 1, 0, c.Intelligence, c.IntelligenceMax),
            new("life", 0, "Maximum Life", "+{0} to maximum Life", [Stat.BaseMaximumLife], 1, 0, c.Life, c.LifeMax),
            new("movement", 0, "Movement Speed", "{0}% increased Movement Speed", [Stat.BaseMovementVelocityPlusPct], 1, 0, c.MovementSpeed, c.MovementSpeedMax),

            new("damage", 1, "Damage", "{0}% increased Damage", [Stat.DamagePlusPct], 1, 0, o.Damage, o.DamageMax),
            new("speed", 1, "Attack and Cast Speed", "{0}% increased Attack and Cast Speed",
                [Stat.AttackSpeedPlusPct, Stat.BaseCastSpeedPlusPct], 1, 0, o.AttackAndCastSpeed, o.AttackAndCastSpeedMax),
            new("critchance", 1, "Critical Strike Chance", "{0}% increased Critical Strike Chance", [Stat.CriticalStrikeChancePlusPct], 1, 0,
                o.CriticalChance, o.CriticalChanceMax),
            new("critmulti", 1, "Critical Strike Multiplier", "+{0}% to Critical Strike Multiplier", [Stat.BaseCriticalStrikeMultiplierPlus], 1, 0,
                o.CriticalMultiplier, o.CriticalMultiplierMax),

            new("lifepercent", 2, "Increased Life", "{0}% increased maximum Life", [Stat.MaximumLifePlusPct], 1, 0, d.LifePercent, d.LifePercentMax),
            new("defences", 2, "Defences", "{0}% increased Armour, Evasion and Energy Shield",
                [Stat.PhysicalDamageReductionRatingPlusPct, Stat.EvasionRatingPlusPct, Stat.MaximumEnergyShieldPlusPct], 1, 0, d.Defences, d.DefencesMax),
            new("resistances", 2, "Elemental Resistances", "+{0}% to all Elemental Resistances", [Stat.BaseResistAllElementsPct], 1, 0,
                d.ElementalResistances, d.ElementalResistancesMax),
            new("regen", 2, "Life Regeneration", "Regenerate {0}% of Life per second", [Stat.LifeRegenerationRatePerMinutePct], 60, 2,
                d.LifeRegeneration, d.LifeRegenerationMax),

            new("rarity", 3, "Item Rarity", "{0}% increased Rarity of Items found", [Stat.BaseItemFoundRarityPlusPct], 1, 0, u.ItemRarity, u.ItemRarityMax),
            new("area", 3, "Area of Effect", "{0}% increased Area of Effect", [Stat.BaseSkillAreaOfEffectPlusPct], 1, 0, u.AreaOfEffect, u.AreaOfEffectMax),
            new("flasks", 3, "Flask Charges", "{0}% increased Flask Charges gained", [Stat.FlaskChargesGainedPlusPct], 1, 0, u.FlaskCharges, u.FlaskChargesMax),
            new("cooldown", 3, "Cooldown Recovery", "{0}% increased Cooldown Recovery Rate", [Stat.BaseCooldownSpeedPlusPct], 1, 0,
                u.CooldownRecovery, u.CooldownRecoveryMax),
        ];
        _byKey = Bonuses.ToDictionary(b => b.Key, StringComparer.OrdinalIgnoreCase);
    }

    public ParagonBonus? Find(string key)
    {
        if (_byKey.TryGetValue(key, out var bonus)) return bonus;
        // Also by name without spaces ("attackandcastspeed", "elementalresistances").
        string squeezed = new(key.Where(char.IsLetterOrDigit).ToArray());
        return Bonuses.FirstOrDefault(b => string.Equals(new string(b.Name.Where(char.IsLetterOrDigit).ToArray()), squeezed, StringComparison.OrdinalIgnoreCase));
    }

    // ---- The level curve ---------------------------------------------------------------------------------------------

    /// <summary>Paragon XP to go from <paramref name="level"/> to the next.</summary>
    public long XpToNext(int level)
    {
        double cost = Settings.LevelBaseXp * Math.Pow(level + 1, Settings.LevelExponent);
        return cost >= long.MaxValue / 4 ? long.MaxValue / 4 : Math.Max(1, (long)Math.Round(cost));
    }

    /// <summary>The level <paramref name="xp"/> reaches, the XP into it and the XP the next level needs (0 at the cap).</summary>
    public (int Level, long Into, long Need) LevelOf(long xp)
    {
        int cap = Settings.MaxLevel > 0 ? Math.Min(Settings.MaxLevel, LevelCeiling) : LevelCeiling;
        int level = 0;
        long rest = Math.Max(0, xp);
        while (level < cap)
        {
            long need = XpToNext(level);
            if (rest < need) return (level, rest, need);
            rest -= need;
            level++;
        }
        return (level, rest, 0);
    }

    // ---- Points ------------------------------------------------------------------------------------------------------

    /// <summary>Points a level grants to a category: with rotating points, level k's go to category (k - 1) mod 4.</summary>
    public int Earned(int level, int category)
    {
        int per = Math.Max(1, Settings.PointsPerLevel);
        if (Settings.Pooled) return 0;
        int levels = level > category ? (level - category - 1) / Categories + 1 : 0;
        return (int)Math.Min(int.MaxValue, (long)levels * per);
    }

    public int EarnedTotal(int level) => (int)Math.Min(int.MaxValue, (long)level * Math.Max(1, Settings.PointsPerLevel));

    public int Spent(ParagonProfile profile, int category) =>
        Bonuses.Where(b => b.Category == category).Sum(b => profile.PointsIn(b.Key));

    public int SpentTotal(ParagonProfile profile) => Bonuses.Sum(b => profile.PointsIn(b.Key));

    /// <summary>Points still to spend in a category (pooled: the shared pool, whatever the category).</summary>
    public int Unspent(ParagonProfile profile, int level, int category) => Settings.Pooled
        ? EarnedTotal(level) - SpentTotal(profile)
        : Earned(level, category) - Spent(profile, category);

    /// <summary>More points allocated than the level grants (a setting was lowered): the next respec is free.</summary>
    public bool OverAllocated(ParagonProfile profile, int level) => Settings.Pooled
        ? SpentTotal(profile) > EarnedTotal(level)
        : Enumerable.Range(0, Categories).Any(c => Spent(profile, c) > Earned(level, c));

    /// <summary>How many of <paramref name="wanted"/> points (0 or less: all that fit) can go into <paramref name="bonus"/>, and why
    /// not when none can.</summary>
    public (int Points, string? Refusal) Spendable(ParagonProfile profile, int level, ParagonBonus bonus, int wanted)
    {
        int unspent = Unspent(profile, level, bonus.Category);
        int current = profile.PointsIn(bonus.Key);
        int room = bonus.MaxPoints > 0 ? bonus.MaxPoints - current : int.MaxValue;
        if (room <= 0) return (0, $"{bonus.Name} is at its cap of {bonus.MaxPoints} points.");
        if (unspent <= 0)
            return (0, Settings.Pooled ? "You have no unspent Paragon points." : $"You have no unspent {CategoryName(bonus.Category)} points.");
        int points = Math.Min(Math.Min(unspent, room), wanted > 0 ? wanted : int.MaxValue);
        return (points, null);
    }

    public long RespecCost(ParagonProfile profile) =>
        Math.Max(0, (long)Settings.RespecBaseCost + (long)Settings.RespecCostPerPoint * SpentTotal(profile));

    /// <summary>The stats a profile's points add to the character, by Stats.dat id.</summary>
    public Dictionary<uint, int> StatsOf(ParagonProfile profile)
    {
        var stats = new Dictionary<uint, int>();
        foreach (var bonus in Bonuses)
        {
            int value = bonus.StatValue(profile.PointsIn(bonus.Key));
            if (value == 0) continue;
            foreach (uint stat in bonus.Stats)
                stats[stat] = (int)Math.Clamp((long)stats.GetValueOrDefault(stat) + value, int.MinValue, int.MaxValue);
        }
        return stats;
    }

    public static string CategoryName(int category) => ParagonShared.ParagonProtocol.CategoryNames[category];
}
