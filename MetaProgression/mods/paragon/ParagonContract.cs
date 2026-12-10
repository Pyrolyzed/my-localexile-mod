// Shared by the server script (compiled with Server/*.cs by the Gateway) and the LECE client half (Client/Paragon.Client.csproj
// links this file). Only plain records and constants: nothing here may reference GameServer.* or LocalExile.Client.Sdk.
//
// The two halves talk over LECE's host ruleset channel (0xA0): the client's IClientContext.Net sends a typed message on the
// "paragon" channel, the server answers with a ParagonState. Without the client half, the same actions are the /paragon chat
// commands.

namespace ParagonShared;

public static class ParagonProtocol
{
    public const string ModId = "paragon";
    public const string Channel = "paragon";

    // Client -> server.
    public const string StateRequestType = "StateRequest";
    public const string SpendType = "Spend";
    public const string RespecType = "Respec";

    // Server -> client.
    public const string StateType = "State";
    public const string OpenType = "Open";

    public static readonly string[] CategoryKeys = ["core", "offense", "defense", "utility"];
    public static readonly string[] CategoryNames = ["Core", "Offense", "Defense", "Utility"];
}

/// <summary>Asks for the current state; <see cref="RequestId"/> comes back in the answer.</summary>
public sealed record ParagonStateRequest(long RequestId);

/// <summary>Puts <see cref="Points"/> more points into the bonus <see cref="Stat"/> (0 or less: as many as fit).</summary>
public sealed record ParagonSpendRequest(long RequestId, string Stat, int Points);

/// <summary>A full respec: with <see cref="Confirm"/> false it only quotes the price.</summary>
public sealed record ParagonRespecRequest(long RequestId, bool Confirm);

/// <summary>Opens the panel (sent when the player types /paragon ui).</summary>
public sealed record ParagonOpen(bool Open);

public sealed record ParagonCategoryView(string Key, string Name, int Earned, int Spent, int Unspent);

/// <summary>One bonus: its current and next-point text, the points in it and its cap (0: none).</summary>
public sealed record ParagonStatView(string Key, string Category, string Name, string Current, string Next, int Points, int MaxPoints);

public sealed record ParagonState(
    long RequestId,
    string Owner,
    int Level,
    int MaxLevel,
    long Xp,
    long XpIntoLevel,
    long XpForLevel,
    bool Pooled,
    int Unspent,
    List<ParagonCategoryView> Categories,
    List<ParagonStatView> Stats,
    int Maps,
    int Bosses,
    int UberBosses,
    long RespecCost,
    bool RespecFree,
    long Gold,
    bool OverAllocated,
    string Message,
    bool IsError);
