/// <summary>
/// GMCP for the game (docs/specs/gmcp.md): what is sent to a player's client, when, and what it is made of. The driver does the
/// protocol and the JSON; this daemon decides what a player may be told and builds plain data for it. Packages sent:
/// Room.Info, Char.Vitals, Char.Status and Comm.Channel.Text; and for domain content, its own Game.<Domain>.<Name> (Content).
///
/// Rules, all enforced here:
///  - Only the player body itself (the poll and look hooks in /std/adventurer), /secure/comm and /secure/channels (a line they
///    have just delivered) may ask for anything to be sent, and a player is sent only data about that player: the body's own
///    state, the room it stands in as that player may see it, and lines that were delivered to that player. A wizard's object
///    that calls these methods is refused (PreviousObject), and the driver refuses GmcpSend to anything outside /std and /secure.
///  - Nothing is sent to a connection that did not ask for GMCP: the driver would refuse, and the daemon forgets the player.
///  - Nothing is built from text a player typed except channel lines, which go to the driver as plain strings.
///  - Char.Vitals is coalesced: at most one per 250 ms for a player; a change that comes sooner is sent when the gap is over.
/// Blueprint only. Nothing here is saved (the room numbers are /secure/roomids's).
/// </summary>
public class GmcpDaemon : MudObject
{
    private const string RoomIds = "/secure/roomids";
    private const string PlayerProgram = "/std/player";
    private const long MinVitalsGapMs = 250;
    private const int MaxExits = 32;
    private const int MaxLine = 600;

    private sealed class State
    {
        public string Room = "";
        public string Vitals = "";
        public string Status = "";
        public long VitalsAt;
        public bool Pending;
    }

    private readonly Dictionary<ObjectRef, State> states = new();

    // ------------------------------------------------------------------
    // Who may ask
    // ------------------------------------------------------------------

    /// <summary>The call comes from the player's own body (its hooks), about that same player.</summary>
    private bool FromBody(ObjectRef player)
    {
        var caller = PreviousObject();
        // A real body (never a sandbox copy of /std/player, docs/SANDBOX.md), and never on behalf of a wizard's sandbox code. A wizard's
        // map in the workshop still follows them: the body polls after every prompt and heart beat, with no sandbox code running.
        return !Self.IsClone && caller != null && caller == player && player.IsAlive && player.IsClone && player.ProgramPath == PlayerProgram
               && player.Domain == "" && RestrictedCaller() == null;
    }

    private bool FromComm()
    {
        var caller = PreviousObject();
        return !Self.IsClone && caller != null && caller.IsAlive && !caller.IsClone && caller.Domain == "" && RestrictedCaller() == null
               && (caller.ProgramPath == "/secure/comm" || caller.ProgramPath == "/secure/channels");
    }

    // ------------------------------------------------------------------
    // The hooks
    // ------------------------------------------------------------------

    /// <summary>The player's body asks, after a command and at each heart beat, whether anything changed. Sends what did.</summary>
    public void Poll(ObjectRef player)
    {
        if (!FromBody(player)) return;
        Refresh(player, false);
    }

    /// <summary>The player's connection is a new one (a takeover): forget what was sent, so that the next poll sends everything again.</summary>
    public void Forget(ObjectRef player)
    {
        if (!FromBody(player)) return;
        states.Remove(player);
    }

    /// <summary>The player has looked at the room (or has just entered it): Room.Info is sent whether or not it changed.</summary>
    public void Look(ObjectRef player)
    {
        if (!FromBody(player)) return;
        Refresh(player, true);
    }

    /// <summary>A tell, shout or channel line has just been delivered to this player. The talker and text are as the player saw them.</summary>
    public void Channel(ObjectRef player, string channel, string talker, string text)
    {
        if (!FromComm() || player == null || !player.IsAlive || !GmcpActive(player)) return;
        if (channel == null || talker == null || text == null) return;
        GmcpSend(player, "Comm.Channel.Text", new Dictionary<string, object?>
        {
            ["channel"] = Cut(channel, 32), ["talker"] = Cut(talker, 40), ["text"] = Cut(text, MaxLine),
        });
    }

    private static string Cut(string text, int length) => text.Length <= length ? text : text.Substring(0, length);

    // ------------------------------------------------------------------
    // Content's own packages (docs/BUILDING.md, "Sending data to a client")
    // ------------------------------------------------------------------

    public const string ContentPrefix = "Game";
    public const int MaxContentBytes = 8192;     // the data once encoded (counted from above: every character that may need escaping as six)
    public const int MaxContentDepth = 6;        // lists and maps inside one another
    public const int MaxContentItems = 1000;     // values in all
    public const int MaxContentPerSecond = 10;   // per player, from all content together; the rest of that second is dropped
    private readonly Dictionary<ObjectRef, (long Second, int Count)> contentRate = new();

    /// <summary>
    /// The namespace of the calling object's own packages: "Game.Foo" for a program under /domains/foo/ (and for one under /wiz/NAME/foo/,
    /// the directory that a submission publishes as /domains/foo), or null for any other caller.
    /// </summary>
    private static string? ContentSpace(ObjectRef caller)
    {
        var segs = caller.ProgramPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string? dir = segs.Length >= 3 && segs[0] == "domains" ? segs[1] : segs.Length >= 4 && segs[0] == "wiz" ? segs[2] : null;
        if (dir == null || dir.Length > 24 || !char.IsAsciiLetter(dir[0]) || !dir.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')) return null;
        return ContentPrefix + "." + char.ToUpperInvariant(dir[0]) + dir.Substring(1);
    }

    /// <summary>The room an object is in, at the outside: itself for a room, the room around whoever carries it otherwise.</summary>
    private ObjectRef Outermost(ObjectRef ob)
    {
        var top = ob;
        while (Environment(top) is { } up) top = up;
        return top;
    }

    /// <summary>The sandbox domain of the space an object is in (the first sandbox object around it, itself included), or "".</summary>
    private string SpaceOf(ObjectRef ob)
    {
        for (ObjectRef? e = ob; e != null; e = Environment(e))
            if (e.Domain != "") return e.Domain;
        return "";
    }

    /// <summary>An upper bound of the encoded size of plain data, or -1 if it is not plain data or passes the depth or item limits.</summary>
    private static int ContentSize(object? value, int depth, ref int items)
    {
        if (++items > MaxContentItems || depth > MaxContentDepth) return -1;
        switch (value)
        {
            case null: return 4;
            case bool: return 5;
            case int or long or double: return 24;
            case string text: return 2 + text.Sum(c => c < 0x20 || c == '"' || c == '\\' || c > 0x7E ? 6 : 1);
            case List<object?> list:
            {
                var size = 2;
                foreach (var item in list) { var one = ContentSize(item, depth + 1, ref items); if (one < 0) return -1; size += one + 1; }
                return size;
            }
            case Dictionary<string, object?> map:
            {
                var size = 2;
                foreach (var entry in map)
                {
                    var key = ContentSize(entry.Key, depth + 1, ref items);
                    var one = ContentSize(entry.Value, depth + 1, ref items);
                    if (key < 0 || one < 0) return -1;
                    size += key + one + 2;
                }
                return size;
            }
            default: return -1;
        }
    }

    /// <summary>
    /// Send a package of the calling domain's own to a player's client: "Game.Foo.NAME" for a caller under /domains/foo/, NAME one to
    /// thirty-two letters. data is plain data (a string, int, long, double, bool, null, a List&lt;object?&gt; or a
    /// Dictionary&lt;string, object?&gt; of those); the driver encodes it. Who may be sent to: a player standing in the same room as the
    /// calling object (or in it, for a room; or carrying it). The domain and the namespace come from the caller (PreviousObject()), never
    /// from an argument, so content cannot send the engine's packages (Char, Room, Comm, Core) or another domain's. A caller of a wizard's
    /// sandbox reaches only a player inside the same sandbox space (and the driver then lets only the wizard in their own workshop
    /// receive it). False, with nothing sent, when refused, when the player's client has no GMCP or did not ask for "Game", when a limit
    /// is passed (MaxContentBytes, MaxContentDepth, MaxContentItems), or when this player has already been sent MaxContentPerSecond
    /// content packages in this second (the rest are dropped without a word).
    /// </summary>
    public bool Content(ObjectRef player, string name, object? data)
    {
        var caller = PreviousObject();
        if (Self.IsClone || caller == null || !caller.IsAlive || player == null || !player.IsAlive) return false;
        if (!player.IsClone || player.ProgramPath != PlayerProgram || player.Domain != "" || !GmcpActive(player)) return false;
        if (name == null || name.Length is < 1 or > 32 || !name.All(char.IsAsciiLetter)) return false;
        if (ContentSpace(caller) is not { } space) return false;
        // The caller's space: real content reaches only players outside sandbox space; sandbox content only players in its own.
        var acting = RestrictedCaller()?.Domain ?? "";
        var callerSpace = caller.Domain != "" ? caller.Domain : acting;
        if (acting != "" && caller.Domain != "" && caller.Domain != acting) return false;
        if (SpaceOf(player) != callerSpace || SpaceOf(caller) != callerSpace) return false;
        if (Environment(player) is not { } room || Outermost(caller) != room) return false;
        var items = 0;
        var size = ContentSize(data, 0, ref items);
        if (size < 0 || size > MaxContentBytes) return false;
        var second = TimeMs() / 1000;
        if (contentRate.Count > 256) foreach (var gone in contentRate.Keys.Where(k => !k.IsAlive).ToList()) contentRate.Remove(gone);
        var sent = contentRate.TryGetValue(player, out var r) && r.Second == second ? r.Count : 0;
        if (sent >= MaxContentPerSecond) return false;
        contentRate[player] = (second, sent + 1);
        try { return GmcpSend(player, space + "." + name, data); }
        catch (MudRuntimeException) { return false; }
    }

    // ------------------------------------------------------------------
    // What to send
    // ------------------------------------------------------------------

    private void Refresh(ObjectRef player, bool look)
    {
        if (!GmcpActive(player)) { states.Remove(player); return; }
        if (states.Count > 64) foreach (var dead in states.Keys.Where(k => !k.IsAlive).ToList()) states.Remove(dead);
        if (!states.TryGetValue(player, out var st)) states[player] = st = new State();

        var facts = player.Call<Dictionary<string, object?>>("GmcpFacts");
        if (facts != null)
        {
            SendStatus(player, st, facts);
            SendVitals(player, st, facts);
        }
        SendRoom(player, st, look);
    }

    private static int Int(Dictionary<string, object?> facts, string key) => facts.TryGetValue(key, out var v) && v is int n ? n : 0;
    private static bool Flag(Dictionary<string, object?> facts, string key) => facts.TryGetValue(key, out var v) && v is bool b && b;
    private static string Str(Dictionary<string, object?> facts, string key) => facts.TryGetValue(key, out var v) && v is string s ? s : "";

    private void SendStatus(ObjectRef player, State st, Dictionary<string, object?> facts)
    {
        var status = new Dictionary<string, object?>
        {
            ["name"] = Str(facts, "name"), ["calling"] = Str(facts, "calling"), ["level"] = Int(facts, "level"),
            ["experience"] = Int(facts, "experience"), ["next_level"] = Int(facts, "next_level"), ["gold"] = Int(facts, "gold"),
            ["points_to_place"] = Int(facts, "points_to_place"),
        };
        var key = string.Join("|", status.Values);
        if (key == st.Status) return;
        st.Status = key;
        GmcpSend(player, "Char.Status", status);
    }

    private void SendVitals(ObjectRef player, State st, Dictionary<string, object?> facts)
    {
        var vitality = Int(facts, "vitality"); var maxVitality = Int(facts, "maxvitality");
        var endurance = Int(facts, "endurance"); var maxEndurance = Int(facts, "maxendurance");
        var focus = Int(facts, "focus"); var maxFocus = Int(facts, "maxfocus");
        var vitals = new Dictionary<string, object?>
        {
            ["vitality"] = vitality, ["maxvitality"] = maxVitality,
            ["endurance"] = endurance, ["maxendurance"] = maxEndurance,
            ["focus"] = focus, ["maxfocus"] = maxFocus,
            ["resting"] = Flag(facts, "resting"), ["sneaking"] = Flag(facts, "sneaking"), ["fighting"] = Flag(facts, "fighting"),
            // The names stock Mudlet gauges and most clients know.
            ["hp"] = vitality, ["maxhp"] = maxVitality, ["mp"] = focus, ["maxmp"] = maxFocus,
        };
        var key = string.Join("|", vitals.Values);
        if (key == st.Vitals) return;
        var now = TimeMs();
        var wait = st.VitalsAt + MinVitalsGapMs - now;
        if (wait > 0)
        {
            // Too soon after the last one: send what is true when the gap is over, once.
            if (!st.Pending)
            {
                st.Pending = true;
                CallOut(() => Later(player), wait / 1000.0 + 0.01);
            }
            return;
        }
        st.Vitals = key;
        st.VitalsAt = now;
        GmcpSend(player, "Char.Vitals", vitals);
    }

    private void Later(ObjectRef player)
    {
        if (!states.TryGetValue(player, out var st)) return;
        st.Pending = false;
        if (player.IsAlive) Refresh(player, false);
        else states.Remove(player);
    }

    private static string Words(string name) => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name.Substring(1);

    private void SendRoom(ObjectRef player, State st, bool look)
    {
        var room = Environment(player);
        if (room == null) return;
        var facts = room.Call<Dictionary<string, object?>>("GmcpRoomFacts", player);
        if (facts == null) return;
        var path = room.Name; // a room's name: its file's path, a clone's name, or the path of a virtual room
        var ids = LoadObject(RoomIds);
        // A room of a wizard's sandbox (or a clone) gets a number that is never saved, and so do the places its exits name.
        var sandbox = room.Domain != "";
        var number = ids.Call<int>("Assign", path, sandbox);
        if (number <= 0) return;

        var area = Str(facts, "area");
        if (path.StartsWith("/wiz/", StringComparison.Ordinal))
        {
            var owner = path.Split('/', StringSplitOptions.RemoveEmptyEntries).Skip(1).FirstOrDefault() ?? "";
            area = "Workshop of " + Words(owner);
        }
        if (area == "") area = "Elsewhere";
        var environment = Str(facts, "environment");
        if (environment is not ("outdoors" or "indoors" or "underground" or "road" or "water")) environment = "outdoors";

        var exits = new SortedDictionary<string, object?>(StringComparer.Ordinal);
        var doors = new SortedDictionary<string, object?>(StringComparer.Ordinal);
        var ways = facts.TryGetValue("exits", out var e) ? e as Dictionary<string, string> : null;
        var states2 = facts.TryGetValue("doors", out var d) ? d as Dictionary<string, string> : null;
        if (ways != null)
        {
            foreach (var way in ways)
            {
                if (exits.Count >= MaxExits) break;
                if (way.Key == null || way.Key.Length == 0 || way.Key.Length > 32 || way.Value == null) continue;
                var target = ids.Call<int>("Assign", way.Value, sandbox);
                if (target <= 0) continue;
                exits[way.Key] = target;
                if (states2 != null && states2.TryGetValue(way.Key, out var state) && state is "open" or "closed" or "locked") doors[way.Key] = state;
            }
        }

        var info = new Dictionary<string, object?>
        {
            ["num"] = number, ["name"] = Cut(Str(facts, "name"), 120), ["area"] = Cut(area, 80), ["environment"] = environment,
            ["exits"] = exits, ["doors"] = doors,
        };
        // What the character sees the light as (their own light counts): "lit", "dim" or "dark". A dark room still gives its real name, with only the ways the
        // character knows (the room does that); nothing about creatures or things is ever sent.
        var light = Str(facts, "light");
        if (light is "lit" or "dim" or "dark") info["light"] = light; else light = "";
        var key = number + "|" + info["name"] + "|" + area + "|" + environment + "|" + string.Join(",", exits.Select(x => x.Key + "=" + x.Value)) + "|" + string.Join(",", doors.Select(x => x.Key + "=" + x.Value)) + "|" + light;
        if (!look && key == st.Room) return;
        st.Room = key;
        GmcpSend(player, "Room.Info", info);
    }
}
