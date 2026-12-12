// @inherit /std/thing

/// <summary>
/// The population register (docs/BUILDING.md, "Wandering creatures, ranges and generators"; docs/GAME_SYSTEMS.md, "Population"). One
/// daemon, preloaded, that
///
///   * knows every creature a room's spawn or encounter made and every creature a generator made: its kind, what made it, its range,
///     when it was made; a death is reported by the creature itself (Monster.Die), anything that vanished otherwise is found at the next beat;
///   * knows the ranges of every area a player has walked into (read once from its area.cs) and answers whether a room is in one;
///   * keeps each range awake while a player is in one of its rooms, and for LingerSeconds (60) after the last one leaves; asleep, nothing
///     of it runs and nothing moves;
///   * runs one clock, a beat every 5 seconds while any range is awake and none otherwise: the turns of the wanderers that are due (at
///     most 40 steps and one room loaded in a beat, over the whole game) and the generators' work (at most 5 creatures made in a beat);
///   * answers read-only questions (QueryAlive, QueryCount, QueryWhere, QueryState) and the wizard's `population` command.
///
/// Nothing is saved: after a restart every population starts full. Only /std/room code (about a creature it spawned), a creature about
/// itself and this register can register or report. A generator or range under /wiz works for that home only: at most 5 generators and
/// 50 creatures for each home, and it can never make, count or move anything outside it.
/// </summary>
public class PopulationRegister : Thing
{
    private const int MaxStepsPerBeat = 40;
    private const int MaxMadePerBeat = 5;
    private const int MaxLoadsPerBeat = 1;
    private const int MinPace = 10;
    private const int SandboxGenerators = 5;
    private const int SandboxCreatures = 50;
    private const int FastRespawn = 300; // decision 14: a generator that replaces faster than a room's reset makes creatures that carry no summons

    private static readonly string[] TrustedTrees = { "/std/", "/secure/", "/domains/", "/classes/", "/skills/", "/events/" };

    // ---- Times (a level-10 wizard's test hook can shorten them: SetTestTimes) ----
    private double beatSeconds = 5;
    private int lingerSeconds = 60;
    private int scatterAfterSeconds = 120;
    private double paceDivisor = 1;

    private sealed class RangeInfo
    {
        public string Key = "", Dir = "";
        public List<string> Patterns = new(), Except = new();
        public int Crowd = 3;
        public bool Awake, Forced;
        public long AwakeUntil, SleptAt, WokeAt;
        public bool JustWoke;
        public string Entered = "";
    }

    private sealed class Wanderer
    {
        public ObjectRef Ob = null!;
        public string Range = "";
        public long NextTurnMs;
        public int Min, Max, Percent = 100;
        public string Generator = "";
    }

    private sealed class Tracked
    {
        public ObjectRef Ob = null!;
        public string Kind = "", Maker = "", Range = "";
        public long MadeAt;
    }

    private sealed class Due { public long At; public ObjectRef? Corpse; }

    private sealed class Gen
    {
        public string Path = "", Area = "", Range = "", Home = "";
        public ObjectRef? Blueprint;
        public int Population, Respawn = 300, MaxSteps, PaceMin = -1, PaceMax = -1, PacePercent = 100;
        public bool FullAtStart = true;
        public string ArriveInSight = "";
        public List<(string Path, int Weight, int Max)> Kinds = new();
        public List<string> SpawnIn = new();
        public readonly List<ObjectRef> Alive = new();
        public readonly List<Due> Dues = new();
        public readonly HashSet<string> Broken = new();
        public bool EverWoke;
        public int Made, Killed, Other;
        public string Problem = "";
    }

    private sealed class RoomStats { public string Room = ""; public int Made, Killed, Other, Total; }

    private readonly Dictionary<string, RangeInfo> ranges = new();
    private readonly HashSet<string> dirRanges = new();
    private readonly Dictionary<string, ObjectRef?> areas = new();          // area directory to its area object (null: none)
    private readonly Dictionary<string, List<string>> roomCache = new();    // room path to the named ranges it is in
    private readonly Dictionary<ObjectRef, Wanderer> wanderers = new();
    private readonly Dictionary<ObjectRef, Tracked> tracked = new();
    private readonly Dictionary<string, Gen> gens = new();
    private readonly Dictionary<string, RoomStats> roomStats = new();
    private readonly List<string> logQueue = new();
    private int beatTimer;
    private long beats;
    private int loadsThisBeat;
    private int lastSteps, lastMade;

    public override void Create()
    {
        if (Self.IsClone) return;
        Name = "population register";
        CallOut(Flusher, 5); // started at boot, with no player, so what it writes goes to the driver log; it only looks at a list
    }

    private void Flusher()
    {
        FlushLog();
        CallOut(Flusher, 5);
    }

    // ------------------------------------------------------------------
    // Trust
    // ------------------------------------------------------------------

    private static bool Trusted(ObjectRef? ob)
    {
        if (ob == null || ob.Domain != "" || ob.ProgramPath.Contains("..")) return false;
        foreach (var tree in TrustedTrees) if (ob.ProgramPath.StartsWith(tree, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>The wizard's home a path belongs to ("ann" for /wiz/ann/...), or "" for the game.</summary>
    private static string HomeOf(string path)
    {
        if (!path.StartsWith("/wiz/", StringComparison.Ordinal)) return "";
        var end = path.IndexOf('/', 5);
        return end < 0 ? path.Substring(5) : path.Substring(5, end - 5);
    }

    private void Log(string line)
    {
        logQueue.Add("population: " + line);
        while (logQueue.Count > 200) logQueue.RemoveAt(0);
        if (ThisPlayer() == null) FlushLog(); // otherwise the boot-time flusher writes it within five seconds
    }

    private void FlushLog()
    {
        if (ThisPlayer() != null) return;
        foreach (var l in logQueue) Write(l + "\n");
        logQueue.Clear();
    }

    /// <summary>For tests (a level-10 wizard's tool in a trusted tree): the seconds of a beat, of the linger after the last player leaves, of a sleep after which creatures are scattered, and a divisor for every pace.</summary>
    public bool SetTestTimes(int beatTenths, int linger, int scatterAfter, int divisor)
    {
        var who = ThisPlayer();
        var caller = PreviousObject();
        if (Self.IsClone || caller == null || !Trusted(caller) || who == null || who.Call<int>("QueryWizLevel") < 10) return false;
        if (beatTenths < 2 || beatTenths > 600 || linger < 1 || linger > 3600 || scatterAfter < 1 || scatterAfter > 7200 || divisor < 1 || divisor > 100) return false;
        beatSeconds = beatTenths / 10.0;
        lingerSeconds = linger;
        scatterAfterSeconds = scatterAfter;
        paceDivisor = divisor;
        return true;
    }

    // ------------------------------------------------------------------
    // Ranges
    // ------------------------------------------------------------------

    private static string DirOf(string path) => path.LastIndexOf('/') <= 0 ? "" : path.Substring(0, path.LastIndexOf('/'));

    private static bool Matches(string pattern, string path) =>
        pattern.EndsWith("*") ? path.StartsWith(pattern.Substring(0, pattern.Length - 1), StringComparison.Ordinal) : pattern == path;

    /// <summary>Is the room at this path in the range (a full name "/dir:name", or "dir:/dir" for the rooms of one directory)? Text only: no room is loaded. Never /std/void, never a wizard's home but the range's own.</summary>
    public bool InRange(string key, string path)
    {
        if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(path) || path == "/std/void") return false;
        if (key.StartsWith("dir:", StringComparison.Ordinal))
        {
            var dir = key.Substring(4);
            if (HomeOf(dir) != HomeOf(path)) return false;
            return path.StartsWith(dir + "/", StringComparison.Ordinal) && path.IndexOf('/', dir.Length + 1) < 0;
        }
        if (!ranges.TryGetValue(key, out var r)) return false;
        if (HomeOf(r.Dir) != HomeOf(path)) return false;
        return r.Patterns.Any(p => Matches(p, path)) && !r.Except.Any(p => Matches(p, path));
    }

    /// <summary>The most wanderers one room of the range may hold (3 unless the range says).</summary>
    public int QueryCrowd(string key) => ranges.TryGetValue(key ?? "", out var r) ? r.Crowd : 3;

    /// <summary>Is the range awake?</summary>
    public bool QueryAwake(string key) => ranges.TryGetValue(key ?? "", out var r) && r.Awake;

    /// <summary>The full names of the ranges known, for wizards and tests.</summary>
    public List<string> QueryRanges() => ranges.Keys.Concat(dirRanges).OrderBy(k => k, StringComparer.Ordinal).ToList();

    private RangeInfo RangeFor(string key)
    {
        if (ranges.TryGetValue(key, out var r)) return r;
        r = new RangeInfo { Key = key, Dir = key.StartsWith("dir:") ? key.Substring(4) : key.Substring(0, Math.Max(0, key.IndexOf(':'))) };
        ranges[key] = r;
        if (key.StartsWith("dir:")) dirRanges.Add(key);
        return r;
    }

    /// <summary>Read an area's ranges and generators (once, and again after the area file is updated).</summary>
    private void LearnArea(ObjectRef? area)
    {
        if (area == null || !area.IsAlive) return;
        var dir = DirOf(area.ProgramPath);
        if (areas.TryGetValue(dir, out var known) && known != null && known == area && known.IsAlive) return;
        areas[dir] = area;
        roomCache.Clear();
        List<List<string>>? defs;
        List<string>? listed;
        try
        {
            defs = area.Call<List<List<string>>>("QueryRanges");
            listed = area.Call<List<string>>("QueryGenerators");
        }
        catch (MudRuntimeException e) { Log($"{area.ProgramPath}: {e.Message}"); return; }
        foreach (var d in defs ?? new List<List<string>>())
        {
            if (d.Count < 4) continue;
            var r = RangeFor(dir + ":" + d[0]);
            r.Dir = dir;
            r.Patterns = d[1].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToList();
            r.Except = d[2].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()).ToList();
            r.Crowd = int.TryParse(d[3], out var c) ? c : 3;
        }
        foreach (var path in listed ?? new List<string>())
        {
            if (gens.TryGetValue(path, out var g) && g.Area != dir) { Log($"{path}: listed by both {g.Area}/area and {dir}/area; the first is kept"); continue; }
            if (HomeOf(path) != HomeOf(dir)) { Log($"{path}: a generator may only be listed by an area of its own home"); continue; }
            if (HomeOf(path) != "" && !gens.ContainsKey(path) && gens.Values.Count(x => x.Home == HomeOf(path)) >= SandboxGenerators) { Log($"{path}: a home may have {SandboxGenerators} generators"); continue; }
            if (!gens.TryGetValue(path, out g)) gens[path] = g = new Gen { Path = path, Area = dir, Home = HomeOf(path) };
            ReadGenerator(g);
        }
    }

    private void LearnRangeName(string key)
    {
        if (key.StartsWith("dir:") || ranges.ContainsKey(key) || key.IndexOf(':') <= 0) return;
        var dir = key.Substring(0, key.IndexOf(':'));
        if (areas.ContainsKey(dir) && areas[dir] is { IsAlive: true }) return;
        try { LearnArea(LoadObject(dir + "/area")); }
        catch (MudRuntimeException) { areas[dir] = null; }
    }

    /// <summary>The named ranges a room is in (cached).</summary>
    private List<string> RangesOf(string path)
    {
        if (roomCache.TryGetValue(path, out var list)) return list;
        list = ranges.Values.Where(r => !r.Key.StartsWith("dir:") && InRange(r.Key, path)).Select(r => r.Key).ToList();
        if (roomCache.Count > 5000) roomCache.Clear();
        roomCache[path] = list;
        return list;
    }

    private IEnumerable<string> AllRangesOf(string path)
    {
        foreach (var k in RangesOf(path)) yield return k;
        var dirKey = "dir:" + DirOf(path);
        if (dirRanges.Contains(dirKey)) yield return dirKey;
    }

    // ------------------------------------------------------------------
    // Waking and sleeping
    // ------------------------------------------------------------------

    /// <summary>A player has walked into a room: the room tells the register (from Room.Init). Wakes the ranges the room is in.</summary>
    public void PlayerIn()
    {
        var room = PreviousObject();
        if (Self.IsClone || room == null || !room.Call<bool>("IsRoom")) return;
        try { LearnArea(room.Call<ObjectRef>("QueryAreaObject")); }
        catch (MudRuntimeException) { }
        var path = room.Name;
        foreach (var key in AllRangesOf(path).ToList()) Wake(ranges[key], path);
    }

    private void Wake(RangeInfo r, string entered)
    {
        var now = Time();
        r.AwakeUntil = Math.Max(r.AwakeUntil, now + lingerSeconds);
        if (!r.Awake)
        {
            r.Awake = true;
            r.JustWoke = true;
            r.WokeAt = now;
            r.Entered = entered;
        }
        StartBeat();
    }

    private void StartBeat()
    {
        if (beatTimer == 0) beatTimer = CallOut(Beat, beatSeconds);
    }

    private bool AnyAwake() => ranges.Values.Any(r => r.Awake);

    private bool PlayerIsHere(ObjectRef room) =>
        AllInventory(room).Any(o => o.IsAlive && o.Call<bool>("IsPlayerCharacter") && (Interactive(o) || o.Call<bool>("QueryLinkDead")));

    // ------------------------------------------------------------------
    // The beat
    // ------------------------------------------------------------------

    private void Beat()
    {
        beatTimer = 0;
        beats++;
        loadsThisBeat = 0;
        lastSteps = 0;
        lastMade = 0;
        try { Prune(); } catch (MudRuntimeException e) { Log("prune: " + e.Message); }
        var now = Time();
        // Players keep their ranges awake.
        foreach (var user in Users())
        {
            if (Environment(user) is not { } room) continue;
            foreach (var key in AllRangesOf(room.Name).ToList())
            {
                var r = ranges[key];
                if (!r.Awake) { r.Awake = true; r.JustWoke = true; r.WokeAt = now; r.Entered = room.Name; }
                r.AwakeUntil = Math.Max(r.AwakeUntil, now + lingerSeconds);
            }
        }
        foreach (var r in ranges.Values)
            if (r.Awake && !r.Forced && now >= r.AwakeUntil) { r.Awake = false; r.SleptAt = now; }
        foreach (var g in gens.Values.ToList())
        {
            if (!ranges.TryGetValue(g.Range, out var r) || !r.Awake) continue;
            try { Work(g, r); }
            catch (Exception e) when (e is MudRuntimeException || e is InvalidOperationException) { Log($"{g.Path}: {e.Message}"); }
        }
        foreach (var r in ranges.Values) { r.JustWoke = false; }
        Turns();
        if (AnyAwake()) StartBeat();
    }

    /// <summary>Forget what is gone without a word: a wizard's destruct, an update.</summary>
    private void Prune()
    {
        foreach (var (ob, t) in tracked.Where(kv => !kv.Key.IsAlive).ToList())
        {
            tracked.Remove(ob);
            if (gens.TryGetValue(t.Maker, out var g)) { if (g.Alive.Remove(ob)) { g.Other++; g.Dues.Add(new Due { At = DueTime(g) }); } }
            else if (roomStats.TryGetValue(t.Maker, out var rs)) rs.Other++;
        }
        foreach (var g in gens.Values)
        {
            g.Alive.RemoveAll(o => !o.IsAlive);
            if (g.Blueprint is { IsAlive: false }) ReadGenerator(g);
        }
        foreach (var ob in wanderers.Keys.Where(k => !k.IsAlive).ToList()) wanderers.Remove(ob);
    }

    private void Turns()
    {
        var nowMs = TimeMs();
        var due = wanderers.Values.Where(w => w.NextTurnMs <= nowMs && ranges.TryGetValue(w.Range, out var r) && r.Awake).OrderBy(w => w.NextTurnMs).ToList();
        foreach (var w in due)
        {
            if (lastSteps >= MaxStepsPerBeat) break;
            if (!w.Ob.IsAlive) { wanderers.Remove(w.Ob); continue; }
            var mayLoad = loadsThisBeat < MaxLoadsPerBeat;
            int result;
            try { result = w.Ob.Call<int>("WanderTurn", w.Range, mayLoad); }
            catch (MudRuntimeException e) { Log($"{w.Ob.Name}: {e.Message}"); result = 0; }
            if (result == 2) loadsThisBeat++;
            if (result >= 1) lastSteps++;
            Schedule(w);
        }
    }

    private void Schedule(Wanderer w)
    {
        var min = Math.Max(MinPace, w.Min);
        var max = Math.Max(min, w.Max);
        w.NextTurnMs = TimeMs() + (long)((min + Random(max - min + 1)) * 1000 / paceDivisor);
    }

    // ------------------------------------------------------------------
    // Registering
    // ------------------------------------------------------------------

    /// <summary>A room's spawn or encounter has made a creature. Only the room that made it, while the creature stands in it.</summary>
    public void Spawned(ObjectRef creature, string key)
    {
        var room = PreviousObject();
        if (Self.IsClone || room == null || creature == null || !creature.IsAlive || !room.Call<bool>("IsRoom") || Environment(creature) != room) return;
        if (creature.Call<ObjectRef>("QuerySpawnRoom") != room || tracked.ContainsKey(creature)) return;
        var maker = room.Name + "#" + key;
        tracked[creature] = new Tracked { Ob = creature, Kind = creature.ProgramPath, Maker = maker, MadeAt = Time() };
        if (!roomStats.TryGetValue(maker, out var rs)) roomStats[maker] = rs = new RoomStats { Room = room.Name };
        rs.Made++;
        try { rs.Total = room.Call<int>("QuerySpawnTotal", key); } catch (MudRuntimeException) { }
    }

    /// <summary>A creature that wanders tells the register, once it stands in a room (SetWander). Returns its range's full name, or "".</summary>
    public string Wander()
    {
        var ob = PreviousObject();
        if (Self.IsClone || ob == null || !ob.IsAlive || !ob.Call<bool>("IsCreature") || ob.Call<bool>("IsPlayerCharacter")) return "";
        var room = Environment(ob);
        if (room == null) return "";
        if (wanderers.TryGetValue(ob, out var known)) return known.Range;
        var pace = ob.Call<List<int>>("QueryWanderPace") ?? new List<int>();
        if (pace.Count < 3 || pace[1] <= 0) return "";
        var named = (ob.Call<string>("QueryWanderRange") ?? "").Trim();
        string key;
        if (named == "") key = "dir:" + DirOf(room.Name);
        else if (named.Contains(':')) key = named;
        else key = DirOf(room.Name) + ":" + named.ToLowerInvariant();
        try { LearnArea(room.Call<ObjectRef>("QueryAreaObject")); } catch (MudRuntimeException) { }
        LearnRangeName(key);
        var r = RangeFor(key);
        if (key.StartsWith("dir:")) roomCache.Clear();
        if (HomeOf(ob.ProgramPath) != HomeOf(r.Dir)) return "";
        var w = new Wanderer { Ob = ob, Range = key, Min = pace[0], Max = pace[1], Percent = pace[2] };
        wanderers[ob] = w;
        Schedule(w);
        if (PlayerIsHere(room)) Wake(r, room.Name);
        return key;
    }

    /// <summary>A creature that has been killed says so, from its own Die, with its corpse (which holds its place while it lies anywhere).</summary>
    public void Died(ObjectRef? killer, ObjectRef? corpse)
    {
        var ob = PreviousObject();
        if (Self.IsClone || ob == null) return;
        wanderers.Remove(ob);
        if (!tracked.TryGetValue(ob, out var t)) return;
        tracked.Remove(ob);
        var byPlayer = killer != null && killer.IsAlive && killer.Call<bool>("IsPlayerCharacter");
        if (gens.TryGetValue(t.Maker, out var g))
        {
            g.Alive.Remove(ob);
            if (byPlayer) g.Killed++; else g.Other++;
            g.Dues.Add(new Due { At = DueTime(g), Corpse = corpse is { IsAlive: true } ? corpse : null });
            Tell(g, "died", ob, killer);
            if (byPlayer && g.Alive.Count == 0) Tell(g, "cleared", null, killer);
        }
        else if (roomStats.TryGetValue(t.Maker, out var rs))
        {
            if (byPlayer) rs.Killed++; else rs.Other++;
        }
    }

    private void Tell(Gen g, string what, ObjectRef? creature, ObjectRef? other)
    {
        if (g.Blueprint is not { IsAlive: true } bp) return;
        try { bp.Call("Happened", what, creature, other); }
        catch (MudRuntimeException e) { Log($"{g.Path}: {what}: {e.Message}"); }
    }

    // ------------------------------------------------------------------
    // Generators
    // ------------------------------------------------------------------

    private void ReadGenerator(Gen g)
    {
        g.Problem = "";
        g.Broken.Clear();
        try
        {
            var bp = LoadObject(g.Path);
            g.Blueprint = bp;
            var range = (bp.Call<string>("QueryRange") ?? "").Trim();
            g.Range = range == "" ? "" : range.Contains(':') ? range : g.Area + ":" + range.ToLowerInvariant();
            g.Population = Math.Clamp(bp.Call<int>("QueryPopulation"), 0, 50);
            g.Respawn = Math.Max(30, bp.Call<int>("QueryRespawnSeconds"));
            g.MaxSteps = Math.Max(0, bp.Call<int>("QueryMaxSteps"));
            g.FullAtStart = bp.Call<bool>("QueryFullAtStart");
            g.ArriveInSight = bp.Call<string>("QueryArriveInSight") ?? "";
            g.Kinds = (bp.Call<List<List<string>>>("QueryKinds") ?? new List<List<string>>())
                .Where(k => k.Count >= 3).Select(k => (k[0], int.TryParse(k[1], out var w) ? w : 1, int.TryParse(k[2], out var m) ? m : 0)).ToList();
            g.SpawnIn = bp.Call<List<string>>("QuerySpawnIn") ?? new List<string>();
            var pace = bp.Call<List<int>>("QueryWander") ?? new List<int> { -1, -1, 100 };
            (g.PaceMin, g.PaceMax, g.PacePercent) = (pace[0], pace[1], pace[2]);
            if (g.Range == "") g.Problem = "no range";
            else if (g.Population < 1) g.Problem = "no population";
            else if (g.Kinds.Count == 0) g.Problem = "makes nothing";
            LearnRangeName(g.Range);
            if (g.Range != "" && !ranges.ContainsKey(g.Range)) g.Problem = $"range {g.Range} is not defined";
            if (g.Home != "" && g.Kinds.Any(k => HomeOf(k.Path) != g.Home)) g.Problem = "a home's generator can only make that home's creatures";
            if (g.SpawnIn.Count == 0 && ranges.TryGetValue(g.Range, out var r)) g.SpawnIn = r.Patterns.Where(p => !p.EndsWith("*")).ToList();
            if (g.SpawnIn.Count == 0 && g.Problem == "") g.Problem = "no SpawnIn room and no single room in the range";
            if (g.Problem != "") Log($"{g.Path}: {g.Problem}");
        }
        catch (MudRuntimeException e)
        {
            g.Blueprint = null;
            g.Problem = "does not load: " + e.Message;
            Log($"{g.Path}: {g.Problem}");
        }
    }

    private long DueTime(Gen g)
    {
        var quarter = Math.Max(1, g.Respawn / 4);
        return Time() + g.Respawn - quarter + Random(2 * quarter + 1);
    }

    /// <summary>The generator's work in one beat of an awake range: fill at the first wake, scatter after a long sleep, make what is due.</summary>
    private void Work(Gen g, RangeInfo r)
    {
        if (g.Problem != "") return;
        var now = Time();
        if (!g.EverWoke)
        {
            g.EverWoke = true;
            for (var i = g.Alive.Count + g.Dues.Count; i < g.Population; i++)
                g.Dues.Add(new Due { At = g.FullAtStart ? now : DueTime(g) });
        }
        else if (r.JustWoke && r.SleptAt > 0 && r.WokeAt - r.SleptAt >= scatterAfterSeconds) Scatter(g, r);
        // Keep the number: never above it, never below it for long.
        var holding = g.Alive.Count + g.Dues.Count;
        for (var i = holding; i < g.Population; i++) g.Dues.Add(new Due { At = now });
        while (g.Alive.Count + g.Dues.Count > g.Population && g.Dues.Count > 0) g.Dues.RemoveAt(g.Dues.Count - 1);
        var madeHere = 0;
        foreach (var due in g.Dues.OrderBy(d => d.At).ToList())
        {
            if (lastMade >= MaxMadePerBeat || madeHere >= 1) return; // one creature a beat for each generator (at most 5 a beat in all)
            if (due.At > now || (due.Corpse != null && due.Corpse.IsAlive)) continue;
            if (g.Home != "" && tracked.Values.Count(t => HomeOf(t.Kind) == g.Home) >= SandboxCreatures) return;
            if (!MakeOne(g, r)) return; // nowhere to put it now: the next beat tries again
            g.Dues.Remove(due);
            madeHere++;
        }
    }

    private bool MakeOne(Gen g, RangeInfo r)
    {
        var kinds = g.Kinds.Where(k => !g.Broken.Contains(k.Path) && (k.Max == 0 || g.Alive.Count(a => a.ProgramPath == k.Path) < k.Max)).ToList();
        if (kinds.Count == 0) return false;
        var total = kinds.Sum(k => k.Weight);
        var pick = Random(total);
        var kind = kinds[0];
        foreach (var k in kinds) { if (pick < k.Weight) { kind = k; break; } pick -= k.Weight; }
        var (room, inSight) = Place(g, r);
        if (room == null) return false;
        ObjectRef creature;
        try { creature = CloneObject(kind.Path); }
        catch (MudRuntimeException e)
        {
            g.Broken.Add(kind.Path);
            Log($"{g.Path}: {kind.Path} does not load; it is left out until the file or the generator is updated: {e.Message}");
            return false;
        }
        try
        {
            MoveObject(creature, room);
            if (inSight) TellRoom(room, g.ArriveInSight.Replace("{name}", Cap(creature.Call<string>("QueryLabel") ?? creature.Call<string>("Short") ?? "Something")) + "\n", creature);
            creature.Call("BindGenerator", g.Path, g.Range, g.Respawn < FastRespawn, g.MaxSteps);
        }
        catch (MudRuntimeException e) { Log($"{g.Path}: {kind.Path}: {e.Message}"); }
        g.Alive.Add(creature);
        g.Made++;
        lastMade++;
        tracked[creature] = new Tracked { Ob = creature, Kind = kind.Path, Maker = g.Path, Range = g.Range, MadeAt = Time() };
        var pace = creature.Call<List<int>>("QueryWanderPace") ?? new List<int> { 0, 0, 100 };
        var (min, max, percent) = g.PaceMin >= 0 ? (g.PaceMin, g.PaceMax, g.PacePercent) : (pace.Count >= 3 ? (pace[0], pace[1], pace[2]) : (0, 0, 100));
        if (max > 0)
        {
            var w = new Wanderer { Ob = creature, Range = g.Range, Min = min, Max = max, Percent = percent, Generator = g.Path };
            wanderers[creature] = w;
            creature.Call("SetWanderFromRegister", min, max, percent, g.Range);
            Schedule(w);
        }
        Tell(g, "made", creature, room);
        return true;
    }

    /// <summary>
    /// Where a new creature may appear: a SpawnIn room with no player (nor a link-dead body) in it and fewer than the crowd of wanderers,
    /// never the room a player has just walked into; loading at most one room a beat. If every room has a player and the generator has an
    /// ArriveInSight line, one may appear in front of them.
    /// </summary>
    private (ObjectRef? Room, bool InSight) Place(Gen g, RangeInfo r)
    {
        var options = g.SpawnIn.OrderBy(_ => Random(1000)).ToList();
        var seen = new List<ObjectRef>();
        foreach (var path in options)
        {
            if (r.JustWoke && path == r.Entered) continue;
            var room = FindObject(path);
            if (room == null)
            {
                if (loadsThisBeat >= MaxLoadsPerBeat) continue;
                try { room = LoadObject(path); loadsThisBeat++; }
                catch (MudRuntimeException) { continue; }
            }
            if (room.Call<bool>("QueryNoWander") || room.Call<bool>("QuerySafe")) continue;
            seen.Add(room);
            if (PlayerIsHere(room)) continue;
            if (AllInventory(room).Count(o => wanderers.ContainsKey(o)) >= r.Crowd) continue;
            return (room, false);
        }
        if (g.ArriveInSight != "" && seen.Count == options.Count && seen.Count > 0 && seen.All(PlayerIsHere)) return (seen[Random(seen.Count)], true);
        return (null, false);
    }

    /// <summary>After a long sleep, creatures that wander are scattered over the loaded rooms of the range that hold no player, as if time had passed. One that is hurt or has an enemy stays put.</summary>
    private void Scatter(Gen g, RangeInfo r)
    {
        var rooms = g.SpawnIn.Concat(g.Alive.Select(a => Environment(a)?.Name ?? "")).Distinct()
            .Where(p => p != "" && p != r.Entered).Select(p => FindObject(p)).Where(o => o != null && !PlayerIsHere(o!) && !o!.Call<bool>("QuerySafe") && !o.Call<bool>("QueryNoWander")).Select(o => o!).ToList();
        if (rooms.Count == 0) return;
        foreach (var creature in g.Alive)
        {
            if (!wanderers.ContainsKey(creature) || creature.Call<bool>("QueryInCombat") || creature.Call<int>("QueryVitality") < creature.Call<int>("QueryMaxVitality")) continue;
            if (Environment(creature) is { } at && PlayerIsHere(at)) continue;
            var to = rooms[Random(rooms.Count)];
            try { creature.Call("ScatterTo", to); } catch (MudRuntimeException) { }
        }
    }

    // ------------------------------------------------------------------
    // Questions (read only)
    // ------------------------------------------------------------------

    /// <summary>How many of a generator's creatures are alive.</summary>
    public int QueryAlive(string generator) => gens.TryGetValue(generator ?? "", out var g) ? g.Alive.Count(a => a.IsAlive) : 0;

    /// <summary>How many creatures of a kind (a program path; "" for every kind) are alive in the rooms of a range.</summary>
    public int QueryCount(string range, string kind)
    {
        kind ??= "";
        return tracked.Values.Concat(wanderers.Values.Select(w => new Tracked { Ob = w.Ob, Kind = w.Ob.ProgramPath }))
            .GroupBy(t => t.Ob).Select(grp => grp.First())
            .Count(t => t.Ob.IsAlive && (kind == "" || t.Kind == kind) && Environment(t.Ob) is { } room && InRange(range, room.Name));
    }

    /// <summary>The rooms a generator's creatures are in, as "path:count".</summary>
    public List<string> QueryWhere(string generator)
    {
        if (!gens.TryGetValue(generator ?? "", out var g)) return new List<string>();
        return g.Alive.Where(a => a.IsAlive).GroupBy(a => Environment(a)?.Name ?? "nowhere").OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + ":" + x.Count()).ToList();
    }

    /// <summary>A generator's state: awake or asleep, its numbers, and the seconds to its next replacement (-1 for none).</summary>
    public Dictionary<string, string> QueryState(string generator)
    {
        if (!gens.TryGetValue(generator ?? "", out var g)) return new Dictionary<string, string>();
        var awake = ranges.TryGetValue(g.Range, out var r) && r.Awake;
        var next = g.Dues.Count == 0 ? -1 : Math.Max(0, g.Dues.Min(d => d.At) - Time());
        return new Dictionary<string, string>
        {
            ["state"] = awake ? "awake" : "asleep", ["range"] = g.Range, ["alive"] = g.Alive.Count(a => a.IsAlive).ToString(), ["of"] = g.Population.ToString(),
            ["due"] = g.Dues.Count.ToString(), ["corpses"] = g.Dues.Count(d => d.Corpse is { IsAlive: true }).ToString(), ["made"] = g.Made.ToString(),
            ["killed"] = g.Killed.ToString(), ["other"] = g.Other.ToString(), ["next"] = next.ToString(), ["problem"] = g.Problem,
        };
    }

    /// <summary>For tests and wizards: the beats so far, whether the clock is running, the wanderers and creatures known, and the last beat's steps and makes.</summary>
    public Dictionary<string, string> QueryClock() => new()
    {
        ["beats"] = beats.ToString(), ["running"] = (beatTimer != 0).ToString(), ["wanderers"] = wanderers.Count.ToString(), ["tracked"] = tracked.Count.ToString(),
        ["awake"] = ranges.Values.Count(r => r.Awake).ToString(), ["steps"] = lastSteps.ToString(), ["made"] = lastMade.ToString(), ["generators"] = gens.Count.ToString(),
    };

    /// <summary>What `stat` adds for a creature: its maker, range and next turn.</summary>
    public string QueryCreatureNote(ObjectRef creature)
    {
        var parts = new List<string>();
        if (creature != null && tracked.TryGetValue(creature, out var t)) parts.Add("made by " + t.Maker);
        if (creature != null && wanderers.TryGetValue(creature, out var w))
            parts.Add($"wanders in {w.Range} every {w.Min}-{w.Max}s ({w.Percent}%), next turn in {Math.Max(0, (w.NextTurnMs - TimeMs()) / 1000)}s");
        return string.Join("; ", parts);
    }

    // ------------------------------------------------------------------
    // The wizard's command
    // ------------------------------------------------------------------

    /// <summary>`population [text]` for any wizard; `population wake|sleep|fill|clear GENERATOR` for level 10. Only a wizard's own body may ask.</summary>
    public string Command(string args)
    {
        var who = ThisPlayer();
        if (Self.IsClone || who == null || PreviousObject() != who || who.Call<int>("QueryWizLevel") < 1) return "";
        args = (args ?? "").Trim();
        var words = args.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 2 && words[0] is "wake" or "sleep" or "fill" or "clear")
        {
            if (who.Call<int>("QueryWizLevel") < 10) return "Only a wizard of level 10 may change a population.\n";
            var g = FindGen(words[1]);
            if (g == null) return $"No generator called '{words[1]}'.\n";
            var r = RangeFor(g.Range);
            var line = $"{who.Call<string>("QueryName")} ran population {words[0]} {g.Path}";
            switch (words[0])
            {
                case "wake": r.Forced = true; Wake(r, ""); break;
                case "sleep": r.Forced = false; r.Awake = false; r.SleptAt = Time(); r.AwakeUntil = 0; break;
                case "fill":
                    foreach (var d in g.Dues) { d.At = 0; d.Corpse = null; }
                    for (var i = g.Alive.Count + g.Dues.Count; i < g.Population; i++) g.Dues.Add(new Due { At = 0 });
                    g.EverWoke = true;
                    Wake(r, "");
                    break;
                case "clear":
                    var n = 0;
                    foreach (var c in g.Alive.ToList())
                    {
                        if (!c.IsAlive || c.Call<bool>("QueryInCombat")) continue;
                        g.Alive.Remove(c);
                        tracked.Remove(c);
                        wanderers.Remove(c);
                        g.Other++;
                        g.Dues.Add(new Due { At = DueTime(g) });
                        c.Call("WanderOff");
                        n++;
                    }
                    line += $" ({n} removed)";
                    break;
            }
            Log(line);
            return line + ".\n";
        }
        Prune();
        var filter = args.ToLowerInvariant();
        var text = new StringBuilder();
        text.Append($"{"Range or room spawns",-44}{"alive",6}{"of",5}{"due",6}{"killed",9}   state\n");
        foreach (var r in ranges.Values.Where(r => !r.Key.StartsWith("dir:")).OrderBy(r => r.Key, StringComparer.Ordinal))
        {
            var mine = gens.Values.Where(g => g.Range == r.Key).ToList();
            if (filter != "" && !r.Key.ToLowerInvariant().Contains(filter) && !mine.Any(g => g.Path.ToLowerInvariant().Contains(filter) || g.Kinds.Any(k => k.Path.ToLowerInvariant().Contains(filter)))) continue;
            text.Append($"{Trim(r.Key, 44),-44}{mine.Sum(g => g.Alive.Count),6}{mine.Sum(g => g.Population),5}{mine.Sum(g => g.Dues.Count),6}{mine.Sum(g => g.Killed),9}   {(r.Awake ? "awake" : "asleep")}\n");
            foreach (var g in mine)
            {
                var short_ = g.Path.StartsWith(r.Dir + "/") ? g.Path.Substring(r.Dir.Length + 1) : g.Path;
                var kinds = string.Join(", ", g.Alive.GroupBy(a => KindWord(a)).Select(x => $"{x.Key} {x.Count()}"));
                text.Append($"  {Trim(short_, 18),-18}{Trim(kinds, 24),-24}{g.Alive.Count,6}{g.Population,5}{g.Dues.Count,6}{g.Killed,9}{(g.Problem != "" ? "   PROBLEM: " + g.Problem : "")}\n");
                if (filter != "") foreach (var where in QueryWhere(g.Path)) text.Append($"      {where}\n");
            }
        }
        foreach (var dir in roomStats.Values.GroupBy(s => DirOf(s.Room)).OrderBy(x => x.Key, StringComparer.Ordinal))
        {
            if (filter != "" && !dir.Key.ToLowerInvariant().Contains(filter)) continue;
            var makers = dir.Select(s => roomStats.First(kv => kv.Value == s).Key).ToHashSet();
            var alive = tracked.Values.Count(t => makers.Contains(t.Maker) && t.Ob.IsAlive);
            text.Append($"{Trim(dir.Key + " (room spawns)", 44),-44}{alive,6}{dir.Sum(s => s.Total),5}{"-",6}{dir.Sum(s => s.Killed),9}   -\n");
        }
        var free = wanderers.Values.Count(w => w.Generator == "");
        if (free > 0) text.Append($"{free} other wanderer(s) (rooms' own creatures that walk).\n");
        return text.ToString();
    }

    private Gen? FindGen(string text)
    {
        if (gens.TryGetValue(text, out var g)) return g;
        var matches = gens.Values.Where(x => x.Path.EndsWith("/" + text) || x.Path.EndsWith(text)).ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    private static string KindWord(ObjectRef ob)
    {
        var label = ob.Call<string>("QueryLabel") ?? ob.Call<string>("Short") ?? ob.ProgramPath;
        foreach (var a in new[] { "a ", "an ", "the " }) if (label.StartsWith(a, StringComparison.OrdinalIgnoreCase)) return label.Substring(a.Length);
        return label;
    }

    private static string Trim(string s, int n) => s.Length <= n ? s : s.Substring(0, n - 1) + "~";
}
