using System.Text.Json;

namespace CS2Chaos.Gsi;

public static class GsiParser
{
    /// <summary>
    /// Like <see cref="Parse"/>, but returns false for payloads that cannot come from CS2: invalid JSON,
    /// a non-object root, or no "provider" object. Callers keep their previous state in that case, so a
    /// stray POST never marks GSI as connected.
    /// </summary>
    public static bool TryParse(string json, DateTime nowUtc, out GameState state)
    {
        state = GameState.Unknown;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            if (Get(root, "provider") is not { ValueKind: JsonValueKind.Object }) return false;
        }
        catch (JsonException)
        {
            return false;
        }
        state = Parse(json, nowUtc);
        return true;
    }

    public static GameState Parse(string json, DateTime nowUtc)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Empty(nowUtc);

            var mapPhase = Str(Get(root, "map"), "phase");
            var roundPhase = Str(Get(root, "round"), "phase");
            var player = Get(root, "player");
            var activity = Str(player, "activity");

            var providerId = Str(Get(root, "provider"), "steamid");
            var playerId = Str(player, "steamid");
            bool isSelf = providerId != null && providerId == playerId;

            bool alive = false;
            var weapons = new List<WeaponInfo>();
            string? team = null;
            WeaponInfo? active = null;
            int? roundKills = null, health = null, headshots = null;
            if (isSelf)
            {
                team = Str(player, "team");
                var state = Get(player, "state");
                health = Int(state, "health");
                alive = health > 0;
                roundKills = Int(state, "round_kills");
                headshots = Int(state, "round_killhs");

                var ws = Get(player, "weapons");
                if (ws is { ValueKind: JsonValueKind.Object })
                    foreach (var w in ws.Value.EnumerateObject())
                        if (w.Value.ValueKind == JsonValueKind.Object)
                        {
                            var info = new WeaponInfo(
                                Str(w.Value, "name") ?? "", Str(w.Value, "type") ?? "", Str(w.Value, "state") ?? "");
                            weapons.Add(info);
                            if (active is null && info.State == "active") active = info;
                        }
            }

            var map = Get(root, "map");
            return new GameState(mapPhase, roundPhase, alive, activity, weapons, nowUtc, team, active, roundKills)
            {
                Health = health,
                RoundHeadshots = headshots,
                MapName = Str(map, "name"),
                Mode = Str(map, "mode"),
                ScoreCt = Int(Get(map, "team_ct"), "score"),
                ScoreT = Int(Get(map, "team_t"), "score"),
            };
        }
        catch (JsonException)
        {
            return Empty(nowUtc);
        }
    }

    private static GameState Empty(DateTime nowUtc) =>
        GameState.Unknown with { ReceivedUtc = nowUtc };

    private static JsonElement? Get(JsonElement? parent, string name) =>
        parent is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(name, out var v) ? v : null;

    private static int? Int(JsonElement? parent, string name) =>
        Get(parent, name) is { ValueKind: JsonValueKind.Number } n && n.TryGetInt32(out var v) ? v : null;

    private static string? Str(JsonElement? parent, string name)
    {
        var v = Get(parent, name);
        return v is { ValueKind: JsonValueKind.String } s ? s.GetString() : null;
    }
}
