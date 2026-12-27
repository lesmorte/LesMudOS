/// <summary>
/// What people know (docs/BUILDING.md, "What people know"). A blueprint-only daemon that
///
///   * reads the tables under /lore (each file inherits /std/lore_data and holds rows: a subject, who knows it, what is said). The master lets
///     only this blueprint list that tree. Files are found by listing, like the crafting data, and checked again every few seconds, so a new
///     file needs no list and no code; an edited file is picked up after `update`;
///   * answers an NPC's question (Lookup): the best row for the words asked, then whether this person knows it (home, groups, exceptions), the
///     vaguer answer of those who have only heard of it, what the asker must have, and the line for the question word;
///   * makes two kinds of row without being written: the people of an area (from each peaceful NPC's Role line) and its places (from each room's
///     Directions line). They are made from what has registered here, never for a room behind a hidden exit, in a sealed area or under /wiz;
///   * runs the wizard command `lore`.
///
/// Nothing changes for a game that has no table, no Role and no Directions: no row, so every question ends in the NPC's own shrug. Nothing here
/// trusts an argument for who is asking: Lookup answers only the NPC that calls it, registration takes the caller, and nothing a sandbox
/// object registers is ever used. Every public function that is not a Query refuses sandbox code (the master's rule).
/// </summary>
public class LoreDaemon : MudObject
{
    private const string DataDir = "/lore";
    private const int MaxListDepth = 3;
    private const int MaxNpcs = 5000;
    private const int MaxLine = 600;
    private const char Sep = '\u001f';
    private const char Sub = '\u001e';

    private sealed class Scope { public string Kind = "", Value = ""; }

    private sealed class Row
    {
        public string Source = "", Id = "", About = "", Answer = "", Where = "", Who = "", What = "", How = "", Refuse = "", Quest = "";
        public string Standing = "", AskQuest = "";
        public int AskLevel;
        public bool Secret, Generated;
        public string Origin = "";                  // a generated row: the NPC or room it was made from
        public List<string> Keys = new();
        public List<Scope> Known = new();
        public List<string> Except = new(), Only = new();
        public List<(Scope Scope, string Line)> Heard = new();
        public List<Scope>? Default;                // the reach of a row with no Known: the area of About, found when first needed
    }

    private sealed class Person
    {
        public ObjectRef Npc = null!;
        public string Room = "", Area = "", Region = "";
        public List<string> Groups = new(), Knows = new(), DoesNot = new();
    }

    private sealed class Outcome { public string Verdict = ""; public string Line = ""; public string Quests = ""; public Row? Row; }

    private readonly Dictionary<string, ObjectRef> files = new();
    private readonly List<string> problems = new();
    private readonly List<string> logQueue = new();
    private List<Row> rows = new();
    private List<Row> generated = new();
    private bool generatedDirty = true;
    private readonly List<ObjectRef> npcs = new();
    private readonly Dictionary<string, ObjectRef> rooms = new();
    private readonly HashSet<string> hiddenWays = new();
    private readonly Dictionary<string, (string Area, string Region)> areaOf = new();   // a directory (or a room path) to its area
    private readonly Dictionary<string, string> regionOfArea = new();                   // area name (lower case) to its region
    private bool loaded;
    private int loads;

    public override void Create()
    {
        if (Self.IsClone) return;
        Refresh(true);
        CallOut(Background, 5);
    }

    private void Background()
    {
        try { Refresh(false); }
        catch (Exception e) when (e is MudRuntimeException || e is InvalidOperationException) { Log("lore: refresh failed: " + e.Message); }
        FlushLog();
        CallOut(Background, 5);
    }

    private void Log(string line)
    {
        logQueue.Add(line);
        while (logQueue.Count > 200) logQueue.RemoveAt(0);
        if (ThisPlayer() == null) FlushLog();
    }

    private void FlushLog()
    {
        if (ThisPlayer() != null) return;
        foreach (var line in logQueue) Write(line + "\n");
        logQueue.Clear();
    }

    private void Problem(string text)
    {
        problems.Add(text);
        Log("lore: " + text);
    }

    private static string Esc(string text) => (text ?? "").Replace("{", "{{");
    private static string Low(string text) => (text ?? "").Trim().ToLowerInvariant();
    private static string Cap(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);
    private static bool Trusted(ObjectRef? ob) => ob != null && ob.Domain == "" && !(ob.ProgramPath ?? "").StartsWith("/wiz/");
    private static bool Plain(string path) => path.StartsWith("/domains/") && !path.Contains("..") && !path.Contains("//");

    // ------------------------------------------------------------------
    // Loading the tables
    // ------------------------------------------------------------------

    private void ListFiles(string dir, int depth, List<string> into)
    {
        var entries = GetDir(dir);
        if (entries == null) return;
        foreach (var e in entries)
        {
            if (e.Name.StartsWith(".")) continue;
            var path = dir + "/" + e.Name;
            if (e.IsDirectory) { if (depth < MaxListDepth) ListFiles(path, depth + 1, into); continue; }
            if (!e.Name.EndsWith(".cs")) continue;
            var id = e.Name.Substring(0, e.Name.Length - 3);
            if (id.Length == 0 || !id.All(c => c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '_')) continue;
            into.Add(path.Substring(0, path.Length - 3));
        }
    }

    /// <summary>Look for new, removed and replaced table files and rebuild the rows if anything changed. At boot, every five seconds in the background, and before an answer if nothing has loaded yet.</summary>
    public void Refresh(bool force)
    {
        if (Self.IsClone) return;
        var found = new List<string>();
        ListFiles(DataDir, 1, found);
        found.Sort(StringComparer.Ordinal);
        var changed = force || !loaded || found.Count != files.Count || found.Any(p => !files.ContainsKey(p))
                      || files.Any(kv => !kv.Value.IsAlive || FindObject(kv.Key) != kv.Value);
        if (!changed) return;
        Rebuild(found);
    }

    private void EnsureLoaded()
    {
        if (!loaded) Refresh(true);
    }

    private void Rebuild(List<string> found)
    {
        files.Clear();
        problems.Clear();
        var made = new List<Row>();
        foreach (var path in found)
        {
            ObjectRef? ob = FindObject(path);
            if (ob == null || !ob.IsAlive)
            {
                try { ob = LoadObject(path); }
                catch (MudRuntimeException e) { Problem($"{path}: does not load: {FirstLine(e.Message)}"); continue; }
            }
            files[path] = ob;
            var list = ob.Call<List<Dictionary<string, string>>>("QueryRows");
            if (list == null) { Problem($"{path}: is not a lore table (inherit /std/lore_data)"); continue; }
            foreach (var d in list)
            {
                var row = ParseRow(path, d);
                if (row.Keys.Count == 0) { Problem($"{path}: a row has no keys"); continue; }
                made.Add(row);
            }
        }
        rows = made;
        areaOf.Clear();
        generatedDirty = true;
        loaded = true;
        loads++;
        Log($"lore: loaded {rows.Count} rows from {files.Count} files" + (problems.Count > 0 ? $"; {problems.Count} problem(s)" : ""));
    }

    private static string FirstLine(string text) { var i = text.IndexOf('\n'); return i < 0 ? text : text.Substring(0, i); }

    private static string Field(Dictionary<string, string> d, string key) => d.TryGetValue(key, out var v) ? v ?? "" : "";

    private static List<string> Words(string text) => (text ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(w => w.Trim().ToLowerInvariant()).Where(w => w != "").Distinct().ToList();

    private static Scope? ParseScope(string text)
    {
        text = (text ?? "").Trim();
        if (text == "region") return new Scope { Kind = "region", Value = "" };
        var i = text.IndexOf(':');
        if (i < 0) return null;
        var kind = text.Substring(0, i);
        if (kind is not ("room" or "area" or "region" or "world")) return null;
        return new Scope { Kind = kind, Value = text.Substring(i + 1) };
    }

    private Row ParseRow(string source, Dictionary<string, string> d)
    {
        var row = new Row
        {
            Source = source, About = Field(d, "about"), Answer = Cut(Field(d, "answer")), Where = Cut(Field(d, "where")), Who = Cut(Field(d, "who")),
            What = Cut(Field(d, "what")), How = Cut(Field(d, "how")), Refuse = Cut(Field(d, "refuse")), Quest = Field(d, "quest"),
            Standing = Field(d, "standing"), AskQuest = Field(d, "askquest"), Secret = Field(d, "secret") == "1",
            Except = Words(Field(d, "except")), Only = Words(Field(d, "only")),
        };
        int.TryParse(Field(d, "asklevel"), out row.AskLevel);
        row.Keys = Field(d, "keys").Split(',').Select(Low).Where(k => k != "").Distinct().ToList();
        row.Id = Low(Field(d, "id")) != "" ? Low(Field(d, "id")) : row.Keys.FirstOrDefault() ?? "";
        foreach (var s in Field(d, "known").Split(Sep, StringSplitOptions.RemoveEmptyEntries))
        {
            var scope = ParseScope(s);
            if (scope == null || scope.Value == "" && scope.Kind is "room" or "area" or "region") { Problem($"{source}: '{row.Id}': scope '{s}' is not Room, Area, Region or World"); continue; }
            row.Known.Add(scope);
        }
        foreach (var h in Field(d, "heard").Split(Sep, StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = h.Split(Sub, 2);
            var scope = ParseScope(parts[0]);
            if (scope == null) { Problem($"{source}: '{row.Id}': heard scope '{parts[0]}' is not \"region\" or a scope"); continue; }
            row.Heard.Add((scope, Cut(parts.Length > 1 ? parts[1] : "")));
        }
        return row;
    }

    private static string Cut(string line) => line.Length > MaxLine ? line.Substring(0, MaxLine) : line;

    // ------------------------------------------------------------------
    // Registration: the people and the rooms that give rows without a table
    // ------------------------------------------------------------------

    /// <summary>An NPC announces itself when it is first placed. Only the NPC itself; a sandbox object is never registered.</summary>
    public void RegisterNpc(ObjectRef npc)
    {
        if (Self.IsClone || npc == null || PreviousObject() != npc || !npc.IsAlive || !Trusted(npc)) return;
        if (npcs.Contains(npc)) return;
        if (npcs.Count >= MaxNpcs / 2) npcs.RemoveAll(n => !n.IsAlive);
        if (npcs.Count >= MaxNpcs) return;
        npcs.Add(npc);
        generatedDirty = true;
    }

    /// <summary>A room with Directions announces itself. Only the room itself.</summary>
    public void RegisterRoom(ObjectRef room)
    {
        if (Self.IsClone || room == null || PreviousObject() != room || !room.IsAlive || !Trusted(room)) return;
        rooms[room.Name] = room;
        generatedDirty = true;
    }

    /// <summary>A room names where its hidden exits lead; no place is made for those rooms. Only the room itself.</summary>
    public void NoteHiddenWays(ObjectRef room, List<string> ways)
    {
        if (Self.IsClone || room == null || PreviousObject() != room || !Trusted(room) || ways == null) return;
        foreach (var w in ways) if (!string.IsNullOrEmpty(w) && hiddenWays.Count < 20000) hiddenWays.Add(w);
        generatedDirty = true;
    }

    /// <summary>The home of a place: its room (if it is a room), area and region, as the NPC asks it. Anything outside /domains gives an empty home.</summary>
    public List<string> ResolveHome(string path)
    {
        var none = new List<string> { "", "", "" };
        if (Self.IsClone || path == null || !Plain(path)) return none;
        var area = AreaOfPath(path, true);
        var room = IsRoomPath(path) ? path : "";
        return new List<string> { room, area.Area, area.Region };
    }

    private bool IsRoomPath(string path)
    {
        if (FindObject(path) is { } ob) return ob.Call<string>("QueryAreaName") != null;
        return false;
    }

    // The area of a room or of a directory: the area.cs of the room's directory, or of the directory itself.
    private (string Area, string Region) AreaOfPath(string path, bool allowFolder)
    {
        if (!Plain(path)) return ("", "");
        if (areaOf.TryGetValue(path, out var known)) return known;
        var result = ("", "");
        try
        {
            var ob = FindObject(path) ?? LoadObject(path);
            var area = ob.Call<string>("QueryAreaName");
            if (area != null) result = (area, ob.Call<string>("QueryRegionName") ?? "");
        }
        catch (MudRuntimeException)
        {
            if (allowFolder) result = FolderArea(path);
        }
        if (result.Item1 == "" && allowFolder) result = FolderArea(path);
        if (result.Item1 == "") result = FolderArea(path.Substring(0, Math.Max(0, path.LastIndexOf('/'))));
        areaOf[path] = result;
        if (result.Item1 != "") regionOfArea[Low(result.Item1)] = result.Item2;
        return result;
    }

    private (string, string) FolderArea(string dir)
    {
        if (!Plain(dir)) return ("", "");
        try
        {
            var ob = LoadObject(dir + "/area");
            var name = ob.Call<string>("QueryAreaName") ?? "";
            if (name != "") { regionOfArea[Low(name)] = ob.Call<string>("QueryRegionName") ?? ""; return (name, ob.Call<string>("QueryRegionName") ?? ""); }
        }
        catch (MudRuntimeException) { }
        return ("", "");
    }

    // ------------------------------------------------------------------
    // The rows nobody wrote: the people and the places of an area
    // ------------------------------------------------------------------

    private List<Row> Generated()
    {
        if (!generatedDirty) return generated;
        generatedDirty = false;
        var made = new List<Row>();
        var seen = new HashSet<string>();
        npcs.RemoveAll(n => !n.IsAlive);
        foreach (var npc in npcs)
        {
            var role = (npc.Call<string>("QueryRole") ?? "").Trim();
            if (role == "" || !npc.Call<bool>("QueryPeaceful")) continue;
            var name = (npc.Call<string>("QueryName") ?? "").Trim();
            var home = npc.Call<List<string>>("QueryHome");
            if (name == "" || home == null || home.Count < 3 || home[1] == "") continue;
            if (!seen.Add("p|" + Low(name) + "|" + Low(home[1]))) continue;
            var keys = new List<string> { Low(name) };
            var first = Low(name.Split(' ')[0]);
            if (first.Length >= 3 && first != keys[0]) keys.Add(first);
            var tail = role.EndsWith('.') || role.EndsWith('!') || role.EndsWith('?') ? "" : ".";
            made.Add(new Row
            {
                Generated = true, Origin = name, Source = "(a person)", Id = "person:" + Low(name), Keys = keys, About = npc.Name,
                Answer = $"{name}? {Cap(role)}{tail}", Known = new List<Scope> { new Scope { Kind = "area", Value = home[1] } },
            });
        }
        foreach (var kv in rooms.OrderBy(k => k.Key, StringComparer.Ordinal))
        {
            var room = kv.Value;
            if (!room.IsAlive || hiddenWays.Contains(kv.Key) || !Plain(kv.Key)) continue;
            var directions = (room.Call<string>("QueryDirections") ?? "").Trim();
            var area = room.Call<string>("QueryAreaName") ?? "";
            var short1 = (room.Call<string>("Short") ?? "").Trim();
            if (directions == "" || area == "" || short1 == "") continue;
            if (room.Call<ObjectRef>("QueryAreaObject") is { } ao && ao.Call<bool>("QuerySealed")) continue;
            regionOfArea[Low(area)] = room.Call<string>("QueryRegionName") ?? "";
            if (!seen.Add("r|" + kv.Key)) continue;
            var keys = new List<string> { Low(short1) };
            foreach (var article in new[] { "the ", "a ", "an " })
                if (keys[0].StartsWith(article) && keys[0].Length > article.Length + 2) keys.Add(keys[0].Substring(article.Length));
            var tail = directions.EndsWith('.') || directions.EndsWith('!') || directions.EndsWith('?') ? "" : ".";
            made.Add(new Row
            {
                Generated = true, Origin = kv.Key, Source = "(a place)", Id = "place:" + kv.Key, Keys = keys, About = kv.Key,
                Answer = $"{short1}? {directions}{tail}", Known = new List<Scope> { new Scope { Kind = "area", Value = area } },
            });
        }
        generated = made;
        return generated;
    }

    private IEnumerable<Row> AllRows() => rows.Concat(Generated());

    // ------------------------------------------------------------------
    // Matching and deciding
    // ------------------------------------------------------------------

    // The best key for the words asked, as an NPC's topics are matched: an exact key; else the longest key found in the words; else the first
    // key that contains the words (three letters or more). Returns the key and its rank (3, 2 or 1), or "" for no match.
    private (string Key, int Rank, int Length) BestKey(string topic)
    {
        var bestKey = ""; var rank = 0; var length = 0;
        foreach (var row in AllRows())
        {
            foreach (var key in row.Keys)
            {
                int r;
                if (key == topic) r = 3;
                else if (topic.Contains(key)) r = 2;
                else if (topic.Length >= 3 && key.Contains(topic)) r = 1;
                else continue;
                var len = r == 3 || r == 2 ? key.Length : 0;
                if (r > rank || (r == rank && len > length)) { bestKey = key; rank = r; length = len; }
            }
        }
        return (bestKey, rank, length);
    }

    private Person? PersonOf(ObjectRef npc)
    {
        if (npc == null || !npc.IsAlive) return null;
        var home = npc.Call<List<string>>("QueryHome") ?? new List<string> { "", "", "" };
        return new Person
        {
            Npc = npc, Room = home.Count > 0 ? home[0] : "", Area = home.Count > 1 ? home[1] : "", Region = home.Count > 2 ? home[2] : "",
            Groups = npc.Call<List<string>>("QueryGroups") ?? new List<string>(),
            Knows = npc.Call<List<string>>("QueryKnowsList") ?? new List<string>(),
            DoesNot = npc.Call<List<string>>("QueryDoesNotKnowList") ?? new List<string>(),
        };
    }

    // Where a row's reach is when it names none: the area of the place it is about.
    private List<Scope> Reach(Row row)
    {
        if (row.Known.Count > 0) return row.Known;
        if (row.Default != null) return row.Default;
        var list = new List<Scope>();
        if (row.About != "")
        {
            var a = AreaOfPath(row.About, false);
            if (a.Area != "") list.Add(new Scope { Kind = "area", Value = a.Area });
        }
        if (!row.Generated) row.Default = list;
        return list;
    }

    private static int Specificity(string kind) => kind switch { "room" => 4, "area" => 3, "region" => 2, "world" => 1, _ => 0 };

    private static bool Inside(Scope s, Person p) => s.Kind switch
    {
        "room" => p.Room != "" && string.Equals(p.Room, s.Value, StringComparison.OrdinalIgnoreCase),
        "area" => p.Area != "" && string.Equals(p.Area, s.Value, StringComparison.OrdinalIgnoreCase),
        "region" => p.Region != "" && string.Equals(p.Region, s.Value, StringComparison.OrdinalIgnoreCase),
        "world" => true,
        _ => false,
    };

    private int ReachOf(Row row, Person p)
    {
        var best = 0;
        foreach (var s in Reach(row)) if (Inside(s, p)) best = Math.Max(best, Specificity(s.Kind));
        return best;
    }

    // The regions a row belongs to: for "the rest of the region".
    private HashSet<string> RegionsOf(Row row)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in Reach(row))
        {
            switch (s.Kind)
            {
                case "region": set.Add(s.Value); break;
                case "area": if (regionOfArea.TryGetValue(Low(s.Value), out var r) && r != "") set.Add(r); break;
                case "room": { var a = AreaOfPath(s.Value, false); if (a.Region != "") set.Add(a.Region); break; }
            }
        }
        if (row.About != "") { var a = AreaOfPath(row.About, false); if (a.Region != "") set.Add(a.Region); }
        return set;
    }

    private bool HeardBy(Row row, Person p, out string line)
    {
        line = "";
        foreach (var (scope, text) in row.Heard)
        {
            bool inside;
            if (scope.Kind == "region" && scope.Value == "") inside = p.Region != "" && RegionsOf(row).Contains(p.Region);
            else inside = Inside(scope, p);
            if (inside) { line = text; return true; }
        }
        return false;
    }

    private static bool Names(List<string> list, Row row) => list.Count > 0 && (list.Contains(row.Id) || row.Keys.Any(list.Contains));

    private static bool GroupsAllow(Row row, Person p)
    {
        if (row.Except.Any(p.Groups.Contains)) return false;
        return row.Only.Count == 0 || row.Only.Any(p.Groups.Contains);
    }

    private bool AskerMeets(Row row, ObjectRef? asker)
    {
        if (row.Standing != "")
        {
            var words = row.Standing.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length != 2 || asker == null || !asker.IsAlive || !LoadObject("/secure/factions").Call<bool>("AtLeast", asker.Call<string>("QueryName") ?? "", words[0], words[1])) return false;
        }
        if (row.AskQuest != "")
        {
            var text = row.AskQuest.Trim();
            var at = text.LastIndexOf(' ');
            var need = 1;
            var id = text;
            if (at > 0 && int.TryParse(text.Substring(at + 1), out var n)) { need = n; id = text.Substring(0, at).Trim(); }
            if (asker == null || !asker.IsAlive || asker.Call<int>("QueryQuest", id) < need) return false;
        }
        if (row.AskLevel > 0 && (asker == null || !asker.IsAlive || asker.Call<int>("QueryLevel") < row.AskLevel)) return false;
        return true;
    }

    private static string LineFor(Row row, string word)
    {
        var line = word switch { "where" => row.Where, "who" => row.Who, "what" => row.What, "how" => row.How, _ => "" };
        return line != "" ? line : row.Answer;
    }

    // Steps 3 to 7 of the answer order: the best row, whether this person knows it, the asker, the line.
    private Outcome Resolve(Person p, ObjectRef? asker, string topic, string word)
    {
        var none = new Outcome();
        topic = Low(topic);
        if (topic == "") return none;
        var (key, rank, _) = BestKey(topic);
        if (rank == 0) return none;
        var tied = AllRows().Where(r => r.Keys.Contains(key)).ToList();
        // The row whose reach is the most specific one that includes this person wins; an exception counts above every reach.
        Row? chosen = null; var bestSpec = 0;
        foreach (var row in tied)
        {
            var spec = Names(p.Knows, row) ? 9 : ReachOf(row, p);
            if (spec > bestSpec) { chosen = row; bestSpec = spec; }
        }
        string heardLine = "";
        if (chosen == null)
        {
            foreach (var row in tied) if (HeardBy(row, p, out heardLine)) { chosen = row; break; }
            if (chosen == null) return none;
            if (Names(p.DoesNot, chosen) || !GroupsAllow(chosen, p) || heardLine == "") return none;
            return new Outcome { Verdict = "heard", Line = heardLine, Row = chosen };
        }
        if (Names(p.DoesNot, chosen)) return none;
        if (bestSpec < 9 && !GroupsAllow(chosen, p)) return none;
        if (!AskerMeets(chosen, asker))
            return chosen.Refuse != "" ? new Outcome { Verdict = "refuse", Line = chosen.Refuse, Row = chosen } : new Outcome { Row = chosen, Verdict = "refuse" };
        var line = LineFor(chosen, word);
        if (line == "") return none;
        return new Outcome { Verdict = "answer", Line = line, Quests = chosen.Quest, Row = chosen };
    }

    /// <summary>
    /// The answer of an NPC to a question: [verdict, line, quests], or an empty list for its shrug. Only the NPC itself may ask. word is "", "where",
    /// "who", "what" or "how". verdict is "answer", "heard" or "refuse".
    /// </summary>
    public List<string> Lookup(ObjectRef npc, ObjectRef asker, string topic, string word)
    {
        var empty = new List<string>();
        if (Self.IsClone || npc == null || PreviousObject() != npc || !npc.IsAlive) return empty;
        EnsureLoaded();
        if (rows.Count == 0 && npcs.Count == 0 && rooms.Count == 0) return empty;
        var p = PersonOf(npc);
        if (p == null) return empty;
        var o = Resolve(p, asker, topic, Low(word));
        if (o.Verdict == "" || o.Line == "") return empty;
        return new List<string> { o.Verdict, o.Line, o.Quests };
    }

    /// <summary>What this NPC would say to the subject, "answer", "heard", "refuse" or "" (a shrug), asked by nobody in particular. Not for sandbox code.</summary>
    public string QueryVerdict(ObjectRef npc, string subject)
    {
        if (Self.IsClone || RestrictedCaller() != null) return "";
        EnsureLoaded();
        var p = PersonOf(npc);
        if (p == null) return "";
        var o = Resolve(p, null, subject, "");
        return o.Verdict;
    }

    /// <summary>The number of table rows, for a test.</summary>
    public int QueryRowCount() => RestrictedCaller() != null ? 0 : rows.Count;

    // ------------------------------------------------------------------
    // The wizard command (docs/BUILDING.md, "What people know")
    // ------------------------------------------------------------------

    /// <summary>`lore X` (a subject), `lore X who` (who would answer it), `lore NPC` (one person's home, groups and what they know). Only a wizard's own body may ask.</summary>
    public string Command(string args)
    {
        var who = ThisPlayer();
        if (Self.IsClone || who == null || PreviousObject() != who || who.Call<int>("QueryWizLevel") < 1) return "";
        EnsureLoaded();
        Refresh(false);
        args = (args ?? "").Trim();
        if (args == "") return "Usage: {cmd}lore{/} SUBJECT, {cmd}lore{/} SUBJECT {cmd}who{/}, {cmd}lore{/} NPC\n";
        var asWho = args.EndsWith(" who", StringComparison.OrdinalIgnoreCase);
        if (asWho) return WhoKnows(who, args.Substring(0, args.Length - 4).Trim());
        var room = Environment(who);
        var npc = room == null ? null : Present(args, room);
        if (npc != null && npc.IsAlive && npc.Call<bool>("QueryLoreAware")) return DescribeNpc(who, npc);
        return DescribeSubject(args);
    }

    private static string Reaches(Row row, List<Scope> reach)
    {
        if (reach.Count == 0) return row.Known.Count == 0 ? "nobody (no reach, and nothing it is about)" : "nobody";
        return string.Join(", ", reach.Select(s => s.Kind == "world" ? "the world" : s.Kind + " " + Esc(s.Value)));
    }

    private string DescribeSubject(string text)
    {
        var topic = Low(text);
        var (key, rank, _) = BestKey(topic);
        var list = AllRows().Where(r => r.Keys.Any(k => k == topic || topic.Contains(k) || (topic.Length >= 3 && k.Contains(topic)))).ToList();
        if (list.Count == 0) return $"No subject matches '{Esc(text)}'.\n";
        var sb = new StringBuilder();
        sb.Append($"Subject '{Esc(text)}' (best key '{Esc(key)}'): {list.Count} row(s)\n");
        foreach (var row in list)
        {
            sb.Append($"  {Esc(row.Id)} [{Esc(row.Source)}] keys: {Esc(string.Join(", ", row.Keys))}\n");
            sb.Append($"    reach: {Reaches(row, Reach(row))}{(row.Known.Count == 0 && row.About != "" ? " (the area of " + Esc(row.About) + ")" : "")}\n");
            if (row.Except.Count > 0) sb.Append($"    closed to: {string.Join(", ", row.Except)}\n");
            if (row.Only.Count > 0) sb.Append($"    open only to: {string.Join(", ", row.Only)}\n");
            foreach (var (scope, line) in row.Heard) sb.Append($"    heard by {(scope.Kind == "region" && scope.Value == "" ? "the rest of the region" : scope.Kind + " " + Esc(scope.Value))}: {Esc(line)}\n");
            var needs = new List<string>();
            if (row.Standing != "") needs.Add("standing " + Esc(row.Standing));
            if (row.AskQuest != "") needs.Add("quest " + Esc(row.AskQuest));
            if (row.AskLevel > 0) needs.Add("level " + row.AskLevel);
            if (needs.Count > 0) sb.Append($"    needs of the asker: {string.Join(", ", needs)}{(row.Refuse != "" ? "; refused with: " + Esc(row.Refuse) : "")}\n");
            if (row.Quest != "") sb.Append($"    journal: {Esc(row.Quest)}\n");
            if (row.Secret) sb.Append("    secret\n");
            if (row.Answer != "") sb.Append($"    answer: {Esc(row.Answer)}\n");
            foreach (var (name, line) in new[] { ("where", row.Where), ("who", row.Who), ("what", row.What), ("how", row.How) })
                if (line != "") sb.Append($"    {name}: {Esc(line)}\n");
        }
        return sb.ToString();
    }

    private string WhoKnows(ObjectRef asker, string text)
    {
        var topic = Low(text);
        if (topic == "") return "Usage: {cmd}lore{/} SUBJECT {cmd}who{/}\n";
        var (key, rank, _) = BestKey(topic);
        if (rank == 0) return $"No subject matches '{Esc(text)}'.\n";
        npcs.RemoveAll(n => !n.IsAlive);
        var byArea = new SortedDictionary<string, List<string>>(StringComparer.Ordinal);
        var count = 0;
        foreach (var npc in npcs.ToList())
        {
            if (npc.Call<bool>("QueryTaciturn")) continue;
            var p = PersonOf(npc);
            if (p == null) continue;
            var o = Resolve(p, asker, topic, "");
            if (o.Verdict == "") continue;
            var area = p.Area == "" ? "(no area)" : p.Area;
            if (!byArea.TryGetValue(area, out var list)) byArea[area] = list = new List<string>();
            list.Add($"    {Esc(npc.Call<string>("QueryName") ?? npc.Name)}{(p.Groups.Count > 0 ? " (" + string.Join(", ", p.Groups) + ")" : "")}: {o.Verdict}{(o.Line != "" ? " - " + Esc(o.Line) : o.Verdict == "refuse" ? " - (a shrug)" : "")}\n");
            count++;
        }
        var sb = new StringBuilder($"Subject '{Esc(text)}' (key '{Esc(key)}'), as {Esc(asker.Call<string>("QueryName") ?? "you")} would ask: {count} would answer (their own topics are not shown)\n");
        foreach (var kv in byArea) { sb.Append($"  {Esc(kv.Key)}\n"); foreach (var line in kv.Value.OrderBy(l => l, StringComparer.Ordinal)) sb.Append(line); }
        return sb.ToString();
    }

    private string DescribeNpc(ObjectRef asker, ObjectRef npc)
    {
        var p = PersonOf(npc);
        if (p == null) return "That person is gone.\n";
        var sb = new StringBuilder();
        sb.Append($"{Esc(npc.Call<string>("QueryName") ?? npc.Name)} ({Esc(npc.Name)})\n");
        sb.Append($"  home: room {(p.Room == "" ? "-" : Esc(p.Room))}, area {(p.Area == "" ? "-" : Esc(p.Area))}, region {(p.Region == "" ? "-" : Esc(p.Region))}\n");
        sb.Append($"  groups: {(p.Groups.Count == 0 ? "-" : string.Join(", ", p.Groups))}{(npc.Call<bool>("QueryTaciturn") ? "; taciturn: answers only its own topics" : "")}\n");
        var role = npc.Call<string>("QueryRole") ?? "";
        if (role != "") sb.Append($"  role: {Esc(role)}\n");
        if (p.Knows.Count > 0) sb.Append($"  knows: {Esc(string.Join(", ", p.Knows))}\n");
        if (p.DoesNot.Count > 0) sb.Append($"  does not know: {Esc(string.Join(", ", p.DoesNot))}\n");
        if (npc.Call<bool>("QueryTaciturn")) return sb.ToString();
        var lines = new List<string>();
        foreach (var row in AllRows())
        {
            var o = Resolve(p, asker, row.Keys[0], "");
            if (o.Row != row || o.Verdict == "") continue;
            lines.Add($"    {Esc(row.Id)}: {o.Verdict}\n");
        }
        sb.Append($"  subjects it would answer from lore ({lines.Count}):\n");
        foreach (var l in lines.OrderBy(l => l, StringComparer.Ordinal)) sb.Append(l);
        return sb.ToString();
    }
}
