/// <summary>
/// Base room. A room offers one command per exit to every player who walks
/// in; that is all "movement" is. It also holds scenery details, readable
/// text, creatures that are restocked at reset, wandering encounters and
/// locked exits. See docs/BUILDING.md for templates.
/// </summary>
public abstract class Room : MudObject
{
    private static readonly string[] CountWords = { "No", "One", "Two", "Three", "Four", "Five", "Six", "Seven", "Eight", "Nine", "Ten" };

    protected string ShortDesc = "A room";
    protected string LongDesc = "A featureless room.";
    protected Dictionary<string, string> Exits = new();

    /// <summary>No combat can start or continue here, and players heal faster.</summary>
    protected bool Safe;
    /// <summary>No creature wanders into this room, whatever its range says (patrols, players and things that flee are not touched).</summary>
    protected bool NoWander;
    private readonly HashSet<string> noWanderExits = new();
    /// <summary>A player who quits here enters the game here next time.</summary>
    protected bool LogoutRoom;
    /// <summary>Seconds between resets. Set it before the first AddSpawn.</summary>
    protected int ResetSeconds = 300;
    /// <summary>No tell, from or to anyone in this room (wizards are not bound). docs/specs/communication.md.</summary>
    protected bool NoTell;
    /// <summary>Shouts neither leave this room nor are heard in it (wizards are not bound).</summary>
    protected bool NoShout;
    /// <summary>What this room is like, for clients that draw a map (GMCP): outdoors, indoors, underground, road or water. If it is left empty the room takes its area's, and outdoors if the area says nothing.</summary>
    protected string Terrain = "";
    /// <summary>The named values of Light (docs/specs/light.md): lit (1 or more), dim (0), dark (-1), black (-2).</summary>
    protected const int LightLit = 1, LightDim = 0, LightDark = -1, LightBlack = -2;
    /// <summary>This room's own light, before any lit thing in it is added (default 1: lit). 0 is dim, -1 or less is dark. A dark room should have a DarkDesc.</summary>
    protected int Light = 1;
    /// <summary>Water on the floor: a lit light dropped here hisses out (it is put out, not destroyed).</summary>
    protected bool Wet;
    /// <summary>What the senses give in the dark: sound, smell, cold. Shown by look when the room is dark; "" gives "Nothing can be made out."</summary>
    protected string DarkDesc = "";

    private sealed class Spawn
    {
        /// <summary>One path, or several to pick from at random each time one is cloned (AddSpawnOneOf).</summary>
        public string[] Paths = Array.Empty<string>();
        public int Count;
        public List<ObjectRef> Handles = new();
    }

    private sealed class Encounter
    {
        public string Path = "";
        public int Percent;
        public ObjectRef? Current;
    }

    private sealed class Lock
    {
        public string KeyId = "";
        public string Refusal = "";
    }

    /// <summary>The difficulties of a search (docs/specs/search.md section 2; the numbers are in /secure/search): the d20 roll plus the searcher's bonus must reach this.</summary>
    public const int SearchEasy = 7, SearchModerate = 12, SearchHard = 17, SearchVeryHard = 22;

    /// <summary>One hidden thing of this room: an exit (kind "exit", id the direction), or an item, node or clue (id is the builder's name for it).</summary>
    private sealed class Hidden
    {
        public string Kind = "exit";
        public string Id = "";
        public string Path = "";
        public List<string> Hints = new();
        public int Difficulty;          // 0: found only by looking at a hint detail (an exit)
        public string FoundLine = "";
        public List<string> Names = new(); // what `search NAME` can name
        public bool ByFeel;
        public bool Landmark;
        public List<string> ReadNames = new();
        public string Text = "";
        public bool Taken;             // a once-per-reset item: taken since the last reset
    }

    private const string SearchDaemon = "/secure/search";

    /// <summary>A sentence of the room's description (and the words of a detail) that hints at a hidden thing, and stops once that thing is found or gone.</summary>
    private sealed class SearchHint
    {
        public string Thing = "";
        public string Sentence = "";
        public List<string> Names = new();
        public string After = "";
    }

    private readonly List<SearchHint> searchHints = new();

    private sealed class DoorInfo
    {
        public string Name = "door";
        public bool StartClosed = true;
        public string KeyId = "";
        public bool ClosesOnReset = true;
        public string Description = "";
        public string Partner = "";
        public string Key = "";
    }

    private const string DoorDaemon = "/secure/doors";

    private readonly Dictionary<string, DoorInfo> doors = new();
    private bool timedReset;
    private readonly Dictionary<string, string> details = new();
    private readonly Dictionary<string, string> readables = new();
    private readonly Dictionary<string, Lock> locks = new();
    private readonly List<Spawn> spawns = new();
    private readonly List<Encounter> encounters = new();
    private readonly Dictionary<string, Hidden> hidden = new();       // hidden exits, by direction
    private readonly Dictionary<string, Hidden> hiddenThings = new(); // hidden items, nodes and clues, by id
    private int bandLow;
    private int bandHigh;
    private bool bandSet;
    private ObjectRef? areaRef;
    private long areaLooked;
    private long lastEncounter;
    private bool resetArmed;

    public override string? Short() => ShortDesc;

    // ---- Builder API ----

    /// <summary>Scenery that "look at" finds. names is comma-separated: "well,stone well".</summary>
    protected void AddDetail(string names, string description)
    {
        foreach (var name in Names(names)) details[name] = description;
    }

    /// <summary>Text shown by "read". Also registers a detail with the same names if there is none.</summary>
    protected void AddReadable(string names, string text, string? look = null)
    {
        foreach (var name in Names(names))
        {
            readables[name] = text;
            if (!details.ContainsKey(name)) details[name] = look ?? "There is writing on it. You could {cmd}read{/} it.";
        }
    }

    /// <summary>The room should contain this many of these. Cloned in now, topped up at each reset.</summary>
    protected void AddSpawn(string path, int count = 1)
    {
        AddSpawns(new[] { path }, count);
    }

    /// <summary>
    /// The room should contain this many, each one picked at random from the paths: AddSpawnOneOf(1, "/domains/x/wolf", "/domains/x/fox").
    /// Every path named has the same chance; name one twice to make it twice as likely. The pick is made when the room loads and again each
    /// time one is replaced; one that is still there is never changed for another. All the rest is as AddSpawn.
    /// </summary>
    protected void AddSpawnOneOf(int count, params string[] paths)
    {
        if (paths.Length == 0) throw new MudRuntimeException("AddSpawnOneOf needs at least one path");
        foreach (var path in paths.Distinct()) LoadObject(path); // a path that does not exist stops the room now, as AddSpawn's would, not on the day it is picked
        AddSpawns(paths.ToArray(), count);
    }

    private void AddSpawns(string[] paths, int count)
    {
        var spawn = new Spawn { Paths = paths, Count = count };
        spawns.Add(spawn);
        Fill(spawn, true);
        ArmReset();
    }

    /// <summary>Each time a player walks in there is a percent chance that this creature wanders in.</summary>
    protected void AddEncounter(string path, int percent)
    {
        encounters.Add(new Encounter { Path = path, Percent = percent });
        ArmReset();
    }

    // ---- Gated exits (docs/specs/hidden-classes.md section 6) ----
    // A gated exit is not in Exits: it is not listed, not in QueryExits and not found by Tracking. The room binds its verbs for everyone,
    // and the handler asks the hidden-class register whether this character may pass; if not it returns false without a word, so the
    // command falls through to the answer any unknown command gets.

    private readonly Dictionary<string, (string Path, string Key, string[] Verbs)> gates = new();
    private readonly List<string> gateDetails = new();

    /// <summary>
    /// An exit that exists only for a character the register of hidden classes admits (the gate key names the class, opaquely). verbs are
    /// the words that open it (the direction is always one); a word may be a phrase ("open hatch", "climb down"). The class's own lines are printed; this file holds none of them.
    /// </summary>
    protected void GatedExit(string direction, string destination, string gateKey, params string[] verbs)
        => gates[direction] = (destination, gateKey, verbs.Append(direction).Distinct().ToArray());

    /// <summary>Detail names (as in AddDetail) to which the gate's own "look" line is added for a character who may pass.</summary>
    protected void GateDetail(string names) => gateDetails.AddRange(Names(names));

    public bool HasGate(string key) => gates.Values.Any(g => g.Key == key);

    private bool GateAdmits(ObjectRef? who, string key) => who != null && LoadObject("/secure/hidden").Call<bool>("Admits", who, key);

    private bool GateVerb(string args)
    {
        var who = ThisPlayer();
        var verb = QueryVerb();
        if (who == null) return false;
        var phrase = verb + " " + string.Join(" ", args.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w != "the"));
        var gate = gates.FirstOrDefault(g => g.Value.Verbs.Contains(verb) || g.Value.Verbs.Contains(phrase));
        if (gate.Key == null || !GateAdmits(who, gate.Value.Key)) return false;
        // A gate that lists phrases for a verb ("open hatch") answers to those alone with that verb, and to the bare verb only if it lists it too.
        var phrased = gate.Value.Verbs.Any(v => v.StartsWith(verb + " ", StringComparison.Ordinal));
        if (phrased && args.Trim() != "" && !gate.Value.Verbs.Contains(phrase)) return false;
        if (!phrased && verb == "open" && args.Trim() != "" && !(Names("door,inner door,the door,the inner door").Contains(args.Trim().ToLowerInvariant()))) return false;
        if (!phrased && verb == "knock" && args.Trim() != "" && !(Names("door,inner door,on door,on the door,on the inner door,at the door").Contains(args.Trim().ToLowerInvariant()))) return false;
        if (who.Call<bool>("QueryInCombat"))
        {
            var refused = LoadObject("/secure/hidden").Call<string>("GateLine", who, gate.Value.Key, "fight") ?? "";
            TellObject(who, (refused != "" ? refused : "You are in the middle of a fight and cannot just walk away. Try {cmd}flee{/} (or {cmd}flee{/} DIRECTION).") + "\n");
            return true;
        }
        var register = LoadObject("/secure/hidden");
        var stage = register.Call<int>("GateStage", who, gate.Value.Key);
        var held = register.Call<string>("GateLine", who, gate.Value.Key, "open") ?? "";
        var line = stage >= 9 || stage == 0 ? held : register.Call<string>("GateLine", who, gate.Value.Key, stage <= 1 ? "knock" : "again") ?? "";
        if (stage >= 1 && stage < 9 && register.Call<bool>("Reissue", who, gate.Value.Key) && register.Call<string>("GateLine", who, gate.Value.Key, "reissue") is { Length: > 0 } lost) line = lost + "\n" + line;
        if (line != "") TellObject(who, line + "\n");
        MoveThrough(who, gate.Key);
        return true;
    }

    /// <summary>The exit can only be used by someone carrying an object that answers to keyId.</summary>
    protected void LockExit(string direction, string keyId, string refusal)
    {
        locks[direction] = new Lock { KeyId = keyId, Refusal = refusal };
    }

    private readonly Dictionary<string, (string Faction, string Tier, string Refusal)> standingExits = new();

    /// <summary>
    /// An exit already in Exits that is listed for everyone, and that only those who stand at this tier ("trusted") or better with a faction may walk;
    /// anyone else reads the refusal. The faction's own people pass (docs/BUILDING.md, "Factions and standing").
    /// </summary>
    protected void StandingExit(string direction, string faction, string tier, string refusal) => standingExits[direction] = (faction, tier, refusal);

    private bool StandingAdmits(ObjectRef who, string direction)
    {
        if (!standingExits.TryGetValue(direction, out var way) || who.Call<string>("QueryFaction") == way.Faction) return true;
        try { return who.Call<bool>("IsPlayerCharacter") && LoadObject("/secure/factions").Call<bool>("AtLeast", who.Call<string>("QueryName") ?? "", way.Faction, way.Tier); }
        catch (MudRuntimeException) { return false; }
    }

    /// <summary>
    /// A door on an exit that is already in Exits (call it after setting Exits[direction]). The room on the other side declares the matching
    /// door on its own exit back, with AddDoor too; the two halves share one state (the register /secure/doors keeps it), so opening it
    /// from one side opens it from both, and a reload or a reset of one room cannot make the two disagree. A closed door stops walking,
    /// fleeing, patrols and Tracking; `look` and the exits line show it. name is what players type ("door", "iron gate"); closed: it
    /// starts closed (false: open); keyId: the id of the key that locks and unlocks it (a closed door with a key starts locked; "" for none);
    /// closesOnReset: the room's reset shuts it again (and locks it again if it has a key). Opening a door is loud (docs/BUILDING.md, sneaking).
    /// Two rooms can share one door only: it is named by the pair of rooms.
    /// </summary>
    protected void AddDoor(string direction, string name = "door", bool closed = true, string keyId = "", bool closesOnReset = true, string description = "")
    {
        // A door needs an exit: an ordinary one, or a hidden one (a secret door), which takes its far room from the hidden exit.
        if (!Exits.TryGetValue(direction, out var partner) && !(hidden.TryGetValue(direction, out var secret) && (partner = secret.Path) != "")) return;
        doors[direction] = new DoorInfo
        {
            Name = string.IsNullOrWhiteSpace(name) ? "door" : name.Trim().ToLowerInvariant(), StartClosed = closed, KeyId = keyId ?? "", ClosesOnReset = closesOnReset,
            Description = description ?? "", Partner = partner, Key = string.CompareOrdinal(Here, partner) <= 0 ? Here + "|" + partner : partner + "|" + Here,
        };
        ArmReset();
    }

    /// <summary>
    /// An exit that is not listed and cannot be walked until a character has found it. It is found by `search` (findChance
    /// percent per attempt for an Insight 5 character who is not a Scout, 0 to 100) or, for certain, by looking at the detail named by hintDetail
    /// (comma-separated names, as in AddDetail; "" for none: only searching finds it). What a character has found is saved with the character.
    /// foundLine is the line the character reads when they find it; "" for a standard one. Other characters see nothing until they find it.
    /// The old percent is turned into a difficulty (21 less a twentieth of the percent, so 10% is 19, 20% is 17); a percent of 0 is found by the
    /// detail only. New exits use HideExit.
    /// </summary>
    protected void HiddenExit(string direction, string destination, string hintDetail, int findChance, string foundLine = "")
    {
        var percent = Math.Max(0, Math.Min(100, findChance));
        HideExit(direction, destination, hintDetail, percent == 0 ? 0 : 21 - percent / 5, foundLine);
    }

    /// <summary>
    /// An exit that is not listed and cannot be walked until a character has found it, found by `search` against a difficulty (SearchEasy, SearchModerate,
    /// SearchHard, SearchVeryHard, or a number from 6 to 25; 0 for found only by the detail) or, for certain, by looking at a detail named in hintDetail
    /// (leave it "" for an exit that should need the search). landmark: the first time a character finds it is a Chronicle event (discover.hidden_find). A secret
    /// door is this and AddDoor on the same direction. docs/specs/search.md section 5.4.
    /// </summary>
    protected void HideExit(string direction, string destination, string hintDetail, int difficulty, string foundLine = "", bool landmark = false)
    {
        var hints = Names(hintDetail);
        hidden[direction] = new Hidden
        {
            Kind = "exit", Id = direction, Path = destination, Hints = hints, Names = hints, Difficulty = Math.Max(0, difficulty), Landmark = landmark,
            FoundLine = foundLine != "" ? foundLine : $"You find a hidden way {{cmd}}{direction}{{/}}!",
        };
        if (!hiddenNoted) { hiddenNoted = true; CallOut(NoteHiddenWays, 0); }
    }

    // ---- What people know (docs/BUILDING.md, "What people know") ----

    private const string LoreDaemon = "/secure/lore";
    private string directions = "";
    private bool directionsNoted, hiddenNoted;

    /// <summary>
    /// How to find this room, for the people who live nearby: "Past the market, through the gate and on your left." The room's short description then
    /// becomes a subject its area's people can answer ("The Gilded Pot? Past the market, ..."), with no lore file needed. Nothing is made for a room
    /// behind a hidden exit, in a sealed area (Area.Sealed) or under /wiz.
    /// </summary>
    protected void Directions(string line)
    {
        directions = line ?? "";
        if (directions != "" && !directionsNoted) { directionsNoted = true; CallOut(NoteDirections, 0); }
    }

    public string QueryDirections() => directions;

    private void NoteDirections()
    {
        try { LoadObject(LoreDaemon).Call("RegisterRoom", Self); }
        catch (MudRuntimeException) { }
    }

    // A room tells the lore daemon where its hidden exits lead, so that no place is given away by what people know of the area.
    private void NoteHiddenWays()
    {
        var ways = hidden.Values.Where(h => h.Kind == "exit" && !string.IsNullOrEmpty(h.Path)).Select(h => h.Path).ToList();
        if (ways.Count == 0) return;
        try { LoadObject(LoreDaemon).Call("NoteHiddenWays", Self, ways); }
        catch (MudRuntimeException) { }
    }

    /// <summary>
    /// A small thing kept in a hidden place, for a cheap material or a consumable: the first character to find it takes a copy of the item (put in their hands), and
    /// until this room's own timed reset nobody else finds anything there ("Someone has been before you"). Nothing is recorded on the character; they may find it
    /// again each reset. Treasure in gold, and anything that must not be farmed, is a hidden find instead (docs/BUILDING.md, "A find"). names are the words `search NAME` takes
    /// (also AddDetail keys of this room); byFeel: found in the dark as well as in the light.
    /// </summary>
    protected void HideItem(string id, string path, int difficulty, string names, string foundLine, bool byFeel = false)
        => hiddenThings[id] = new Hidden { Kind = "item", Id = id, Path = path, Difficulty = Math.Max(0, difficulty), Names = Names(names), FoundLine = foundLine, ByFeel = byFeel };

    /// <summary>A resource node (a /std/node file) that nobody can see or gather from until they have found it. The charges and the regrowth are shared, as for any node.</summary>
    protected void HideNode(string id, string path, int difficulty, string names, string foundLine, bool byFeel = false)
    {
        hiddenThings[id] = new Hidden { Kind = "node", Id = id, Path = path, Difficulty = Math.Max(0, difficulty), Names = Names(names), FoundLine = foundLine, ByFeel = byFeel };
        AddSpawn(path, 1);
    }

    /// <summary>A written clue: a scrap of writing found per character, after which `read` with one of readNames shows the text to that character and to nobody else. It cannot hide an item.</summary>
    protected void HideClue(string id, int difficulty, string names, string foundLine, string readNames, string text)
        => hiddenThings[id] = new Hidden { Kind = "clue", Id = id, Difficulty = Math.Max(0, difficulty), Names = Names(names), FoundLine = foundLine, ReadNames = Names(readNames), Text = text };

    /// <summary>
    /// A hint at a hidden thing that goes away once the thing is found. sentence is a sentence of this room's LongDesc, written there as usual
    /// (the lint reads the description); a character for whom the thing is found, taken or gone is shown the description without it. thing says which
    /// thing: a hidden exit's direction ("north"), the id of a HideClue, HideNode or HideItem ("slip"), or the file of a hidden find ("/domains/x/coffer").
    /// detailNames and detailAfter, optional, name the room's details that give the hint away (AddDetail keys): those who are past the hint read detailAfter
    /// there instead of the original text. A hidden exit stops at the finding; a clue or a node when this character has found it; a once-per-reset item
    /// while it has been taken; a hidden find when it is no longer hidden from this character (found, or taken from). Wizards always see the hint.
    /// </summary>
    protected void AddHint(string thing, string sentence, string detailNames = "", string detailAfter = "")
        => searchHints.Add(new SearchHint { Thing = thing, Sentence = sentence, Names = Names(detailNames), After = detailAfter });

    /// <summary>Is this character past the hint: the hidden thing it points at is found, taken or gone for them? Never for a wizard, and never for anyone but a player character.</summary>
    private bool HintSpent(SearchHint hint, ObjectRef? viewer)
    {
        if (viewer == null || !viewer.IsAlive || !viewer.Call<bool>("IsPlayerCharacter") || viewer.Call<int>("QueryWizLevel") >= 1) return false;
        if (hidden.ContainsKey(hint.Thing)) return Found(viewer, hint.Thing);
        if (hiddenThings.TryGetValue(hint.Thing, out var thing)) return thing.Kind == "item" ? thing.Taken : FoundThing(viewer, thing.Id);
        var find = AllInventory().FirstOrDefault(o => o.IsAlive && o.ProgramPath == hint.Thing && o.Call<int>("QuerySearchDifficulty") > 0);
        return find == null || !find.Call<bool>("QueryHiddenFrom", viewer);
    }

    /// <summary>The description for this viewer: the room's own, less the sentences of the hints they are past.</summary>
    private string DescriptionFor(ObjectRef? viewer)
    {
        var text = LongDesc;
        foreach (var hint in searchHints)
            if (hint.Sentence != "" && text.Contains(hint.Sentence) && HintSpent(hint, viewer))
                text = text.Contains(" " + hint.Sentence) ? text.Replace(" " + hint.Sentence, "") : text.Replace(hint.Sentence, "").TrimStart();
        return text;
    }

    /// <summary>
    /// THE SITUATIONAL MODIFIER OF A SEARCH. Added to the searcher's bonus for every hidden thing of this room that a search rolls for (+1 is 5 percentage
    /// points). Does nothing here: a room, or a rule such as the dark, overrides it to make searching here harder (a negative number) or easier. byFeel is true
    /// for a thing that is found by touch or smell (HideItem and HideNode's byFeel, a find's ByFeel), which the dark does not hide. Called once per thing per search
    /// by the room itself, never by anything else; must not change anything. docs/specs/search.md section 2.
    /// </summary>
    protected virtual int SearchModifier(ObjectRef searcher, bool byFeel) => LightSearchModifier(searcher, byFeel); // darkness: dim -2, dark -5; nothing for a thing found by feel

    /// <summary>
    /// Called once for each character and hidden exit, at the moment the character first finds the exit (by search or by looking at
    /// its detail). Does nothing here; a room overrides it to report a discovery (to the Chronicle, a quest, a counter).
    /// It is protected on purpose: only the room itself can run it.
    /// </summary>
    protected virtual void ExitFound(ObjectRef who, string direction) { }

    /// <summary>Called once for each character and hidden thing of any kind (an exit's id is its direction), after the finding is recorded and told; a fault in it does not undo the finding. Does nothing here.</summary>
    protected virtual void ThingFound(ObjectRef who, string id) { }

    /// <summary>This room's level band: ground meant for characters of level low to high. Entering a room whose low end is two or more above the character's level warns them once. A room that does not call this takes the band of its area.cs, if that has one.</summary>
    protected void DangerBand(int low, int high)
    {
        bandLow = Math.Max(0, low);
        bandHigh = Math.Max(bandLow, high);
        bandSet = true;
    }

    /// <summary>Put a resource node (a /std/node file) here. The same as AddSpawn, under the name a reader looks for: the node is cloned in now and replaced at reset if it is gone. A node regrows by itself.</summary>
    protected void AddNode(string path, int count = 1) => AddSpawn(path, count);

    /// <summary>A way nobody can use yet (a road into the wilderness). It is not listed among the exits, but the direction gives the message.</summary>
    protected void BlockExit(string direction, string message) => LockExit(direction, "", message);

    // ---- Queries ----

    public bool QuerySafe() => Safe;

    private double restBoost = 1.0;
    private long restBoostUntil;
    private static readonly string[] RestTrees = { "/std/", "/secure/", "/domains/", "/classes/", "/skills/", "/events/" };

    /// <summary>
    /// A timed rest-speed factor for this room: everyone who rests here rests that many times faster again (1.5 is half again as fast) for that many seconds
    /// (1 to 3600; a factor above 1 and up to 5). One at a time: a weaker one than the one running is refused (false), an equal one only extends it, a stronger
    /// one replaces it. Only trusted game code may (a skill of /skills, an object of /domains); nothing is saved.
    /// </summary>
    public bool SetRestBoost(double factor, int seconds)
    {
        var caller = PreviousObject();
        if (caller == null || !caller.IsAlive || caller.Domain != "" || RestrictedCaller() != null || !RestTrees.Any(t => caller.ProgramPath.StartsWith(t, StringComparison.Ordinal))) return false;
        if (!(factor > 1.0 && factor <= 5.0) || seconds < 1 || seconds > 3600) return false;
        var now = TimeMs();
        var running = restBoostUntil > now;
        if (running && factor < restBoost) return false;
        var until = now + seconds * 1000L;
        restBoostUntil = running && factor == restBoost ? Math.Max(until, restBoostUntil) : until;
        restBoost = factor;
        return true;
    }

    /// <summary>The rest-speed factor of this room now: 1.0 for none.</summary>
    public double QueryRestBoost() => restBoostUntil > TimeMs() ? restBoost : 1.0;

    /// <summary>Whole seconds left on the room's rest boost; 0 for none.</summary>
    public int QueryRestBoostLeft() => restBoostUntil > TimeMs() ? (int)((restBoostUntil - TimeMs() + 999) / 1000) : 0;

    public bool QueryNoWander() => NoWander;

    /// <summary>No wandering creature leaves by this exit. Call it in Create().</summary>
    protected void NoWanderExit(string direction)
    {
        if (!string.IsNullOrWhiteSpace(direction)) noWanderExits.Add(direction.Trim().ToLowerInvariant());
    }

    public bool QueryNoWanderExit(string direction) => noWanderExits.Contains((direction ?? "").ToLowerInvariant());

    /// <summary>The area object this room belongs to (its directory's area.cs), or null. For the population register.</summary>
    public ObjectRef? QueryAreaObject() => FindArea();

    /// <summary>How many a spawn ("s0") keeps, or 1 for an encounter ("e0"); 0 if there is none.</summary>
    public int QuerySpawnTotal(string key)
    {
        if (key == null || key.Length < 2 || !int.TryParse(key.Substring(1), out var i)) return 0;
        if (key[0] == 's') return i >= 0 && i < spawns.Count ? spawns[i].Count : 0;
        return key[0] == 'e' && i >= 0 && i < encounters.Count ? 1 : 0;
    }

    public bool IsRoom() => true;

    /// <summary>This room's own light before any lit source is added (the Light field).</summary>
    public int QueryBaseLight() => Light;

    public bool QueryWet() => Wet;

    public string QueryDarkDesc() => DarkDesc;

    private const string LightPath = "/secure/light";

    /// <summary>The light of this room now: -3 to 3. 1 or more is lit.</summary>
    public int QueryLight() => LoadObject(LightPath).Call<int>("QueryLevel", Self);

    /// <summary>"lit", "dim" or "dark" for this room now.</summary>
    public string QueryLightState() => LoadObject(LightPath).Call<string>("QueryState", Self) ?? "lit";

    /// <summary>
    /// The modifier of this room's light to a search check, in points (0 lit, -2 dim, -5 dark; byFeel: a thing found by touch or smell is not hindered).
    /// A self-contained rule for the search command to ask: TODO(search) the hook is not wired (docs/specs/search.md expects an overridable
    /// SearchModifier(searcher) on the room; at the merge, its default should return LightSearchModifier(searcher, false)).
    /// </summary>
    public int LightSearchModifier(ObjectRef searcher, bool byFeel) => LoadObject(LightPath).Call<int>("SearchModifier", QueryLight(), byFeel);

    public bool QueryNoTell() => NoTell;

    public bool QueryNoShout() => NoShout;

    public bool QueryLogoutRoom() => LogoutRoom;

    /// <summary>The ordinary exits. Hidden exits are not among them, found or not.</summary>
    public List<string> QueryExits() => Exits.Keys.ToList();

    /// <summary>The directions of the hidden exits of this room (for tools; a character sees only those they have found).</summary>
    public List<string> QueryHiddenExits() => hidden.Keys.ToList();

    /// <summary>Has this character found the hidden exit in this direction?</summary>
    public bool QueryExitFoundBy(ObjectRef who, string direction) => hidden.ContainsKey(direction) && Found(who, direction);

    /// <summary>
    /// The path this room is known by: its object's name. For a room made from its own file the name and the program's path are the same;
    /// a room made by the master for a path with no file of its own (a virtual room, such as a maze's cell) is named by that path while its
    /// program is another file's. A clone keeps its program's path, as before. The area, door keys and the Chronicle's places use this.
    /// </summary>
    private string Here => Self.IsClone ? Self.ProgramPath : Self.Name;

    private bool Found(ObjectRef who, string direction) => who.IsAlive && who.Call<bool>("QueryFoundExit", Self.Name, direction);

    private bool FoundThing(ObjectRef who, string id) => who.IsAlive && who.Call<bool>("QueryFound", Self.Name, "#" + id);

    /// <summary>The keys of everything this room hides besides its exits: "#id" for each item, node and clue, and "#" and the program path for each hidden find in it now. The character's record accepts only these.</summary>
    public List<string> QueryHiddenKeys()
    {
        var keys = hiddenThings.Keys.Select(k => "#" + k).ToList();
        foreach (var ob in AllInventory())
            if (ob.IsAlive && ob.Call<int>("QuerySearchDifficulty") > 0 && ob.Call<string>("QuerySearchKey") is { Length: > 0 } key) keys.Add(key);
        return keys;
    }

    /// <summary>
    /// Is this node (one of this room's, by its program path) one the room hides, and does the viewer see it? 0: it is no hidden node, or the viewer has found it
    /// (an ordinary node); 1: hidden from this viewer, who has not found it; 2: hidden, and the viewer is a wizard, who sees it marked. For the node's own Short, Id and TryGather.
    /// </summary>
    public int QueryNodeHiding(ObjectRef node, ObjectRef viewer)
    {
        if (node == null || viewer == null || !viewer.IsAlive || !viewer.Call<bool>("IsPlayerCharacter")) return 0;
        var thing = hiddenThings.Values.FirstOrDefault(t => t.Kind == "node" && t.Path == node.ProgramPath);
        if (thing == null || FoundThing(viewer, thing.Id)) return 0;
        return viewer.Call<int>("QueryWizLevel") >= 1 ? 2 : 1;
    }

    public int QueryBandLow() => bandSet ? bandLow : FindArea()?.Call<int>("QueryBandLow") ?? 0;

    public int QueryBandHigh() => bandSet ? bandHigh : FindArea()?.Call<int>("QueryBandHigh") ?? 0;

    /// <summary>The terrain of this room: its own, else its area's, else outdoors.</summary>
    public string QueryTerrain()
    {
        if (Terrain != "") return Terrain;
        var area = FindArea()?.Call<string>("QueryTerrain") ?? "";
        return area != "" ? area : "outdoors";
    }

    /// <summary>
    /// What the GMCP service (/secure/gmcp) may tell this viewer's client about this room: its name, area, terrain, the exits this
    /// character can see (a hidden exit only once they have found it, as in the exits line of the text) with the path each leads to, and
    /// the state of the doors on them. Nothing about creatures or objects. Only /secure/gmcp may ask; anyone else gets null.
    /// </summary>
    public Dictionary<string, object?>? GmcpRoomFacts(ObjectRef viewer)
    {
        var caller = PreviousObject();
        if (caller == null || caller.IsClone || caller.ProgramPath != "/secure/gmcp" || viewer == null || !viewer.IsAlive) return null;
        var ways = new Dictionary<string, string>();
        var states = new Dictionary<string, string>();
        var light = QueryLightState();
        // In the dark the map learns only what the text told the character: the way in and the ways they have used (docs/specs/light.md).
        var known = light == "dark" ? KnownWays(viewer) : null;
        foreach (var direction in Exits.Keys.Concat(hidden.Keys.Where(d => !Exits.ContainsKey(d) && Found(viewer, d))))
        {
            if (known != null && !known.Contains(direction)) continue;
            ways[direction] = Exits.TryGetValue(direction, out var path) ? path : hidden[direction].Path;
            if (doors.ContainsKey(direction)) states[direction] = QueryDoorState(direction);
        }
        return new Dictionary<string, object?> { ["name"] = ShortDesc, ["area"] = QueryAreaName(), ["environment"] = QueryTerrain(), ["exits"] = ways, ["doors"] = states, ["light"] = light };
    }

    /// <summary>The path of the room an exit leads to, or null.</summary>
    public string? QueryExitPath(string direction) => Exits.GetValueOrDefault(direction);

    /// <summary>
    /// The area this room belongs to is named by the file area.cs in the room's own directory (see /std/area), so the area
    /// and region names are written once per area. A room with no such file reports no area.
    /// </summary>
    private ObjectRef? FindArea()
    {
        if (areaRef is { IsAlive: true }) return areaRef;
        if (areaRef == null && areaLooked != 0 && Time() - areaLooked < 30) return null; // no area.cs: do not look again at every step
        areaLooked = Time();
        try { areaRef = LoadObject(AreaDirectory() + "/area"); }
        catch (MudRuntimeException) { areaRef = null; }
        return areaRef;
    }

    /// <summary>The directory whose area.cs names this room's area: the room's own. A maze's rooms (/std/maze_room) take the maze file's.</summary>
    protected virtual string AreaDirectory() => Here.Substring(0, Here.LastIndexOf('/'));

    public string QueryAreaName() => FindArea()?.Call<string>("QueryAreaName") ?? "";

    public string QueryRegionName() => FindArea()?.Call<string>("QueryRegionName") ?? "";

    public virtual string? QueryDetail(string name)
    {
        var key = Names(name).FirstOrDefault() ?? "";
        var text = details.GetValueOrDefault(key) ?? DoorDetail(name);
        if (text != null && searchHints.Count > 0 && ThisPlayer() is { } looker)
            foreach (var hint in searchHints)
                if (hint.After != "" && hint.Names.Contains(key) && HintSpent(hint, looker)) { text = hint.After; break; }
        if (text != null && gateDetails.Count > 0 && gateDetails.Contains(Names(name).FirstOrDefault() ?? "") && ThisPlayer() is { } who)
            foreach (var gate in gates.Values)
                if (LoadObject("/secure/hidden").Call<string>("GateLine", who, gate.Key, "look") is { Length: > 0 } extra) text += "\n" + extra;
        return text;
    }

    /// <summary>"look at door", "look at iron gate": what a door looks like and what state it is in. Only if no detail has the name.</summary>
    private string? DoorDetail(string name)
    {
        var matches = MatchDoors(name ?? "");
        if (matches.Count != 1) return null;
        var direction = matches[0];
        var door = doors[direction];
        var state = QueryDoorState(direction);
        return (door.Description != "" ? door.Description + " " : "") + $"The {door.Name} {DoorWhere(direction)} is {state}." + (state == "locked" ? " It has a lock." : state == "closed" && door.KeyId != "" ? " It has a lock, and it is not locked." : "");
    }

    public virtual string? QueryReadable(string name)
    {
        var key = Names(name).FirstOrDefault() ?? "";
        // A found clue reads only for the character who found it.
        if (hiddenThings.Count > 0 && ThisPlayer() is { } reader && hiddenThings.Values.FirstOrDefault(t => t.Kind == "clue" && t.ReadNames.Contains(key)) is { } clue)
            return FoundThing(reader, clue.Id) ? clue.Text : null;
        return readables.GetValueOrDefault(key);
    }

    /// <summary>May this creature use the exit right now (is it not locked against them)?</summary>
    public bool CanUseExit(ObjectRef who, string direction)
    {
        if (!Exits.ContainsKey(direction) && !(hidden.ContainsKey(direction) && Found(who, direction))) return false;
        if (DoorShut(direction) || !StandingAdmits(who, direction)) return false;
        return !locks.TryGetValue(direction, out var door) || (door.KeyId != "" && Present(door.KeyId, who) != null);
    }

    // ---- Doors: the state is the register's (/secure/doors), never this room's ----

    /// <summary>The directions of this room's doors.</summary>
    public List<string> QueryDoors() => doors.Keys.ToList();

    /// <summary>The state of the door in this direction: "open", "closed" or "locked"; "" if there is no door there.</summary>
    public string QueryDoorState(string direction)
    {
        if (direction == null || !doors.TryGetValue(direction, out var door)) return "";
        var v = DoorBits(door);
        return (v & 1) != 0 ? "open" : (v & 2) != 0 ? "locked" : "closed";
    }

    /// <summary>What players call the door in this direction ("door", "iron gate"); "" if none.</summary>
    public string QueryDoorName(string direction) => direction != null && doors.TryGetValue(direction, out var door) ? door.Name : "";

    private int DoorBits(DoorInfo door)
    {
        try
        {
            var v = LoadObject(DoorDaemon).Call<int>("State", door.Key, !door.StartClosed, door.StartClosed && door.KeyId != "");
            return v < 0 ? 0 : v; // a register that does not answer leaves the door closed
        }
        catch (MudRuntimeException) { return 0; }
    }

    private bool DoorShut(string direction) => doors.TryGetValue(direction, out var door) && (DoorBits(door) & 1) == 0;

    private static string DoorWhere(string direction) => direction == "up" ? "above" : direction == "down" ? "below" : "to the " + direction;

    private string DoorExitNote(string direction) => doors.ContainsKey(direction) ? $" ({QueryDoorState(direction)} {doors[direction].Name})" : "";

    private string DoorRefusal(string direction)
    {
        var door = doors[direction];
        return QueryDoorState(direction) == "locked" ? $"The {door.Name} {DoorWhere(direction)} is locked." : $"The {door.Name} {DoorWhere(direction)} is closed. ({{cmd}}open {door.Name}{{/}})";
    }

    /// <summary>
    /// The way a typed direction ("north", "n") goes for this creature, if it can be used right now (it exists for them, is not locked
    /// against them), else null. Hidden exits count only for a creature that has found them.
    /// </summary>
    public string? QueryUsableExit(ObjectRef who, string typed)
    {
        typed = typed.Trim().ToLowerInvariant();
        if (typed == "") return null;
        var ways = Exits.Keys.Concat(hidden.Keys.Where(d => Found(who, d))).Distinct().ToList();
        var direction = ways.Contains(typed) ? typed : typed.Length == 1 ? ways.FirstOrDefault(d => d.StartsWith(typed)) : null;
        return direction != null && CanUseExit(who, direction) ? direction : null;
    }

    /// <summary>Where an exit leads for this creature: an ordinary exit's room, or a hidden exit's if they have found it; else null.</summary>
    public string? QueryExitDestination(ObjectRef who, string direction) =>
        Exits.TryGetValue(direction ?? "", out var path) ? path : hidden.TryGetValue(direction ?? "", out var h) && Found(who, direction!) ? h.Path : null;

    /// <summary>
    /// The rooms behind the ways this creature cannot take right now: an exit locked against them (a closed door) and a hidden exit
    /// they have not found. For Tracking's sense of something close (docs/specs/skill-ranks.md); it reveals no direction and finds nothing.
    /// </summary>
    public List<string> QueryClosedDestinations(ObjectRef who)
    {
        var result = new List<string>();
        foreach (var direction in Exits.Keys.Concat(hidden.Keys).Distinct())
        {
            if (CanUseExit(who, direction)) continue;
            var path = Exits.TryGetValue(direction, out var p) ? p : hidden[direction].Path;
            if (!result.Contains(path)) result.Add(path);
        }
        return result;
    }

    /// <summary>Every exit this creature can use right now.</summary>
    public List<string> QueryUsableExits(ObjectRef who)
        => Exits.Keys.Concat(hidden.Keys.Where(d => Found(who, d))).Distinct().Where(d => CanUseExit(who, d)).ToList();

    /// <summary>The exit that leads to the room at a path, if this creature can use it right now, else null.</summary>
    public string? QueryExitTowards(ObjectRef who, string path)
    {
        if (path == "") return null;
        foreach (var direction in QueryUsableExits(who))
            if ((Exits.GetValueOrDefault(direction) ?? (hidden.TryGetValue(direction, out var h) ? h.Path : null)) == path) return direction;
        return null;
    }

    public string Stat()
    {
        var text = new StringBuilder($"{Self.Name}: {ShortDesc}\n  Safe {Safe}, logout room {LogoutRoom}, reset every {ResetSeconds}s\n  Light base {Light}, now {QueryLight()} ({QueryLightState()}){(Wet ? ", wet" : "")}\n");
        foreach (var spawn in spawns) text.Append($"  Spawn {(spawn.Paths.Length == 1 ? "" : "one of ")}{string.Join(", ", spawn.Paths)} x{spawn.Count}: {spawn.Handles.Count(h => h.IsAlive)} alive\n");
        foreach (var encounter in encounters) text.Append($"  Encounter {encounter.Path} {encounter.Percent}%\n");
        foreach (var exit in Exits) text.Append($"  Exit {exit.Key} -> {exit.Value}{(locks.ContainsKey(exit.Key) ? " (locked)" : "")}\n");
        foreach (var gate in gates) text.Append($"  Gated exit {gate.Key} -> {gate.Value.Path} (gate {gate.Value.Key})\n");
        foreach (var door in doors) text.Append($"  Door {door.Key}: {door.Value.Name}, {QueryDoorState(door.Key)}, key '{door.Value.KeyId}', closes on reset {door.Value.ClosesOnReset}\n");
        foreach (var exit in hidden) text.Append($"  Hidden exit {exit.Key} -> {exit.Value.Path} (difficulty {exit.Value.Difficulty}{(exit.Value.Difficulty > 0 ? $", {5 * (21 - Math.Clamp(exit.Value.Difficulty, 2, 20))}% for Insight 5" : ", by detail only")}{(exit.Value.Landmark ? ", landmark" : "")}, detail '{string.Join(",", exit.Value.Hints)}'{(locks.ContainsKey(exit.Key) ? ", locked" : "")})\n");
        foreach (var thing in hiddenThings.Values)
            text.Append($"  Hidden {thing.Kind} {thing.Id}{(thing.Path != "" ? " " + thing.Path : "")} (difficulty {thing.Difficulty}, names '{string.Join(",", thing.Names)}'{(thing.ByFeel ? ", by feel" : "")}{(thing.Kind == "item" ? (thing.Taken ? ", taken this period" : ", in place") : "")})\n");
        text.Append(QueryBandHigh() > 0 ? $"  Danger band {QueryBandLow()}-{QueryBandHigh()}{(bandSet ? "" : " (from the area)")}\n" : "  Danger band none\n");
        return text.ToString();
    }

    // ---- Movement ----

    public override void Init()
    {
        ArmReset();
        var who = ThisPlayer();
        if (who == null || !Interactive(who)) return;
        // A player has walked in: the population register wakes the ranges this room is in (one table lookup for a room in none).
        try { LoadObject("/secure/population").Call("PlayerIn"); }
        catch (MudRuntimeException) { }
        var bound = new HashSet<string>();
        foreach (var gate in gates.Values) foreach (var verb in gate.Verbs.Select(v => v.Split(' ')[0])) if (bound.Add(verb)) AddAction(verb, GateVerb);
        foreach (var direction in Exits.Keys.Concat(locks.Keys).Concat(hidden.Keys).Distinct().ToList())
        {
            AddAction(direction, GoExit);
            AddAction(direction.Substring(0, 1), GoExit); // "n" for "north", "u" for "up", "d" for "down"
            bound.Add(direction);
            bound.Add(direction.Substring(0, 1));
        }
        foreach (var word in Compass)
        {
            if (bound.Add(word)) AddAction(word, Grope);
            if (word.Length <= 5 && bound.Add(word.Substring(0, 1))) AddAction(word.Substring(0, 1), Grope);
        }
        if (doors.Count > 0)
        {
            AddAction("open", a => DoorCommand("open", a));
            AddAction("close", a => DoorCommand("close", a));
            AddAction("unlock", a => DoorCommand("unlock", a));
            AddAction("lock", a => DoorCommand("lock", a));
        }
        MaybeEncounter();
    }

    private bool GoExit(string args)
    {
        var player = ThisPlayer();
        var verb = QueryVerb();
        if (player == null) return false;
        // Hidden exits are bound for everyone, but only a character who has found one has it among their ways.
        var ways = Exits.Keys.Concat(locks.Keys).Concat(hidden.Keys.Where(d => Found(player, d))).Distinct().ToList();
        var direction = ways.Contains(verb) ? verb : verb.Length == 1 ? ways.FirstOrDefault(d => d.StartsWith(verb)) : null;
        if (direction == null)
        {
            // A wizard sees hidden exits listed and is told why this one will not open; to everyone else the word means nothing.
            var unfound = hidden.Keys.FirstOrDefault(d => d == verb || (verb.Length == 1 && d.StartsWith(verb)));
            if (unfound == null || player.Call<int>("QueryWizLevel") < 1) return false;
            TellObject(player, "That way is hidden, and you have not found it yet. (Wizard note: it is found by search or by looking at its detail; see stat here.)\n");
            return true;
        }
        if (player.Call<bool>("QueryInCombat"))
        {
            TellObject(player, "You are in the middle of a fight and cannot just walk away. Try {cmd}flee{/} (or {cmd}flee{/} DIRECTION).\n");
            return true;
        }
        if (!Exits.ContainsKey(direction) && !hidden.ContainsKey(direction)) TellObject(player, locks[direction].Refusal + "\n"); // blocked, and not listed
        else MoveThrough(player, direction);
        return true;
    }

    /// <summary>Move a creature of this room through an exit, with the usual messages. False if it could not go.</summary>
    public bool MoveThrough(ObjectRef who, string direction)
    {
        var secret = !Exits.ContainsKey(direction) && hidden.ContainsKey(direction);
        string? path = Exits.GetValueOrDefault(direction);
        if (path == null && gates.TryGetValue(direction, out var gate)) path = gate.Path;
        if (secret && Found(who, direction)) path = hidden[direction].Path;
        if (path == null || !who.IsAlive || Environment(who) != Self) return false;
        if (who.Call<int>("QueryMovementBarred") > 0) { TellObject(who, who.Call<string>("QueryMovementBarLine") + "\n"); return false; } // a binding effect holds it here
        if (!gates.ContainsKey(direction) && !CanUseExit(who, direction))
        {
            TellObject(who, (doors.ContainsKey(direction) && DoorShut(direction) ? DoorRefusal(direction) : !StandingAdmits(who, direction) ? standingExits[direction].Refusal : locks[direction].Refusal) + "\n");
            return false;
        }

        ObjectRef destination;
        try
        {
            destination = LoadObject(path);
        }
        catch (MudRuntimeException problem) when (problem.Message.StartsWith("No such file"))
        {
            TellObject(who, $"The way {direction} is not open yet.\n");
            return false;
        }

        // A sneaking character who is leaving: creatures that have not noticed them roll once more, and a room costs Endurance.
        if (Interactive(who) && !who.Call<bool>("SneakDeparts", destination)) return false;

        var name = who.Call<string>("QueryName") ?? "Someone";
        // In the dark nobody is named: a character is "Someone", a creature "Something" (docs/specs/light.md, section 5).
        var leaving = QueryLightState() == "dark";
        if (leaving) name = Interactive(who) ? "Someone" : "Something";
        var light = LoadObject(LightPath);
        light.Call("Touch", Self);
        light.Call("Touch", destination);
        if (Interactive(who)) who.Call("RememberWay", Self.Name, direction);
        if (secret)
        {
            // Only those who have found the way know which way it was.
            foreach (var other in AllInventory())
                if (other != who && Living(other) && SeenBy(other, who)) TellObject(other, $"{name} leaves {(Found(other, direction) ? direction : "somewhere")}.\n");
        }
        else TellRoomOf(who, leaving ? $"{name} leaves.\n" : $"{name} leaves {direction}.\n");
        try { MoveObject(who, destination); }
        catch (MudRuntimeException refusal)
        {
            // The master's boundary (docs/SANDBOX.md): "Only wizards can enter a wizard's workshop." and the like, in one line.
            TellObject(who, refusal.Message + "\n");
            return false;
        }
        if (Interactive(who)) who.Call("RecordArrival"); // so that flee can lead back the way they came
        light.Call("RoomChanged", Self);
        light.Call("RoomChanged", destination);
        var arriving = destination.Call<string>("QueryLightState") == "dark";
        TellRoomOf(who, arriving ? $"{(Interactive(who) ? "Someone" : "Something")} arrives.\n" : $"{who.Call<string>("QueryName") ?? "Someone"} arrives.\n", destination);
        who.Call("Look");
        if (arriving && Interactive(who)) TellObject(who, "{yellow}It is pitch black here. You will want a light.{/}" + (who.Call<string>("QueryUnlitLightHint") ?? "") + "\n");
        WarnIfDangerous(who, destination);
        return true;
    }

    /// <summary>Can this one in the room see that character (an invisible wizard is not seen by those below their level: docs/specs/who-and-visibility.md)?</summary>
    private bool SeenBy(ObjectRef viewer, ObjectRef who) => !Interactive(who) || LoadObject("/secure/roster").Call<bool>("Visible", viewer, who);

    /// <summary>A line about a character coming or going, told to the room (default: this one) except those who cannot see the character.</summary>
    private void TellRoomOf(ObjectRef who, string text, ObjectRef? room = null)
    {
        room ??= Self;
        foreach (var other in AllInventory(room))
            if (other != who && other.IsAlive && Living(other) && SeenBy(other, who)) TellObject(other, text);
    }

    /// <summary>A line about what a character does here, told to the others in the room; those who cannot see an invisible wizard read "Someone" for the name.</summary>
    private void TellDeed(ObjectRef who, string name, string text)
    {
        foreach (var other in AllInventory())
            if (other != who && other.IsAlive && Living(other)) TellObject(other, SeenBy(other, who) ? text : text.Replace(name, "Someone"));
    }

    /// <summary>Entering ground whose band starts two or more levels above the character, from ground that did not, earns one line.</summary>
    private void WarnIfDangerous(ObjectRef who, ObjectRef destination)
    {
        if (!Interactive(who)) return;
        var level = who.Call<int>("QueryLevel");
        if (destination.Call<int>("QueryBandLow") - level < 2 || QueryBandLow() - level >= 2) return;
        TellObject(who, "{yellow}You feel a chill of warning: this ground is more dangerous than you are ready for.{/}\n");
    }

    // ---- Doors: the commands ----

    /// <summary>The directions of the doors that the words name: a direction ("east", "e"), a name ("door", "iron gate", the last word of it), or both ("east door").</summary>
    private List<string> MatchDoors(string words)
    {
        words = words.Trim().ToLowerInvariant();
        foreach (var article in new[] { "the ", "a ", "an " })
            if (words.StartsWith(article)) { words = words.Substring(article.Length); break; }
        var result = new List<string>();
        if (words == "") return result;
        foreach (var (direction, door) in doors)
        {
            var last = door.Name.Contains(' ') ? door.Name.Substring(door.Name.LastIndexOf(' ') + 1) : door.Name;
            if (words == direction || (words.Length == 1 && direction.StartsWith(words)) || words == door.Name || words == last
                || words == direction + " " + door.Name || words == direction + " " + last || words == door.Name + " " + direction || words == last + " " + direction
                || words == DoorWhere(direction) + " " + door.Name) result.Add(direction);
        }
        return result;
    }

    private bool DoorCommand(string verb, string args)
    {
        var player = ThisPlayer();
        if (player == null || !Interactive(player) || Environment(player) != Self) return false;
        var words = args.Trim();
        string direction;
        if (words == "")
        {
            if (doors.Count != 1) { TellObject(player, $"{(verb == "open" ? "Open" : verb == "close" ? "Close" : verb == "lock" ? "Lock" : "Unlock")} which door? ({string.Join(", ", doors.Keys.Select(d => "{cmd}" + d + "{/}"))})\n"); return true; }
            direction = doors.Keys.First();
        }
        else
        {
            var matches = MatchDoors(words);
            if (matches.Count == 0) return false; // not one of this room's doors: another object's command may take it
            if (matches.Count > 1) { TellObject(player, $"Which one? ({string.Join(", ", matches.Select(d => "{cmd}" + verb + " " + d + "{/}"))})\n"); return true; }
            direction = matches[0];
        }
        var door = doors[direction];
        var state = QueryDoorState(direction);
        var name = player.Call<string>("QueryName") ?? "Someone";
        var where = DoorWhere(direction);
        var daemon = LoadObject(DoorDaemon);
        switch (verb)
        {
            case "open":
                if (state == "open") { TellObject(player, $"The {door.Name} {where} is already open.\n"); return true; }
                if (state == "locked") { TellObject(player, $"The {door.Name} {where} is locked.\n"); return true; }
                if (!daemon.Call<bool>("Open", door.Key)) { TellObject(player, $"The {door.Name} {where} will not open.\n"); return true; }
                TellObject(player, $"You open the {door.Name} {where}.\n");
                TellDeed(player, name, $"{name} opens the {door.Name} {where}.\n");
                TellPartner(door, "swings open");
                player.Call("Disturbed", "open"); // loud: it ends sneaking and wakes the room
                return true;
            case "close":
                if (state != "open") { TellObject(player, $"The {door.Name} {where} is already closed.\n"); return true; }
                if (!daemon.Call<bool>("Close", door.Key)) { TellObject(player, $"The {door.Name} {where} will not close.\n"); return true; }
                TellObject(player, $"You close the {door.Name} {where}.\n");
                TellDeed(player, name, $"{name} closes the {door.Name} {where}.\n");
                TellPartner(door, "is pushed shut");
                return true;
            case "unlock":
                if (door.KeyId == "") { TellObject(player, $"The {door.Name} {where} has no lock.\n"); return true; }
                if (state != "locked") { TellObject(player, $"The {door.Name} {where} is not locked.\n"); return true; }
                if (Present(door.KeyId, player) is not { } unlocking) { TellObject(player, $"You have nothing that fits the lock of the {door.Name} {where}.\n"); return true; }
                if (!daemon.Call<bool>("Unlock", door.Key)) { TellObject(player, $"The lock of the {door.Name} {where} will not turn.\n"); return true; }
                TellObject(player, $"You unlock the {door.Name} {where} with {unlocking.Call<string>("Short") ?? "the key"}.\n");
                TellDeed(player, name, $"{name} unlocks the {door.Name} {where}.\n");
                return true;
            default:
                if (door.KeyId == "") { TellObject(player, $"The {door.Name} {where} has no lock.\n"); return true; }
                if (state == "open") { TellObject(player, $"You cannot lock the {door.Name} {where} while it is open. Close it first.\n"); return true; }
                if (state == "locked") { TellObject(player, $"The {door.Name} {where} is already locked.\n"); return true; }
                if (Present(door.KeyId, player) is not { } locking) { TellObject(player, $"You have nothing that fits the lock of the {door.Name} {where}.\n"); return true; }
                if (!daemon.Call<bool>("Lock", door.Key)) { TellObject(player, $"The lock of the {door.Name} {where} will not turn.\n"); return true; }
                TellObject(player, $"You lock the {door.Name} {where} with {locking.Call<string>("Short") ?? "the key"}.\n");
                TellDeed(player, name, $"{name} locks the {door.Name} {where}.\n");
                return true;
        }
    }

    // ---- Hidden exits: finding them ----

    /// <summary>
    /// Search the room once, for this character, who must be the caller (the search command, when its 3 seconds are over). named is what they named
    /// ("sacking"), or "" for the whole room: a named search rolls only the hidden things whose names include it, with +3. Each hidden thing they have not found gets
    /// its own roll against its difficulty (docs/specs/search.md section 2). The finder is told for each; the others in the room are told only that they found something.
    /// Answers how many things were found; 0 for nothing; -1 when the character was told something already ("the place is empty") but it still counts as a try that
    /// found nothing, so the wait begins.
    /// </summary>
    public int Search(ObjectRef who, string named)
    {
        if (PreviousObject() != who || Environment(who) != Self || !who.IsAlive) return 0;
        named = (named ?? "").Trim().ToLowerInvariant();
        var rules = LoadObject(SearchDaemon);
        var count = 0;
        var empty = false;
        int Bonus(bool byFeel) => who.Call<int>("QuerySearchBonus") + (named != "" ? 3 : 0) + SearchModifier(who, byFeel);

        foreach (var exit in hidden.ToList())
            if (exit.Value.Difficulty > 0 && !Found(who, exit.Key) && (named == "" || exit.Value.Names.Contains(named)) && rules.Call<bool>("Succeeds", exit.Value.Difficulty, Bonus(false)) && Reveal(who, exit.Key)) count++;
        foreach (var thing in hiddenThings.Values.ToList())
        {
            if (thing.Kind != "item" && FoundThing(who, thing.Id)) continue; // an item is not recorded on the character: it may be found again each reset
            if (thing.Difficulty <= 0 || (named != "" && !thing.Names.Contains(named))) continue;
            if (!rules.Call<bool>("Succeeds", thing.Difficulty, Bonus(thing.ByFeel))) continue;
            if (thing.Kind == "item")
            {
                if (thing.Taken) { TellObject(who, "You find where something was kept, but the place is empty. Someone has been before you.\n"); empty = true; continue; }
                if (GiveHiddenItem(who, thing)) count++;
            }
            else if (Reveal(who, "#" + thing.Id)) count++;
        }
        foreach (var ob in AllInventory().ToList())
        {
            if (!ob.IsAlive) continue;
            var difficulty = ob.Call<int>("QuerySearchDifficulty");
            if (difficulty <= 0 || !ob.Call<bool>("QueryHiddenFrom", who)) continue;
            if (named != "" && !Names(ob.Call<string>("QuerySearchNames") ?? "").Contains(named)) continue;
            if (!rules.Call<bool>("Succeeds", difficulty, Bonus(ob.Call<bool>("QueryByFeel")))) continue;
            var key = ob.Call<string>("QuerySearchKey") ?? "";
            if (key == "" || !who.Call<bool>("RecordFound", key)) continue;
            TellObject(who, (ob.Call<string>("QueryFoundLine") is { Length: > 0 } line ? line : "You find something hidden here.") + "\n");
            count++;
        }
        if (count > 0) TellDeed(who, who.Call<string>("QueryName") ?? "Someone", $"{who.Call<string>("QueryName") ?? "Someone"} finds something.\n");
        return count > 0 ? count : empty ? -1 : 0;
    }

    /// <summary>The finder takes the once-per-reset item: a copy goes into their hands (at their feet if they cannot carry it) and nobody else finds it until the next timed reset.</summary>
    private bool GiveHiddenItem(ObjectRef who, Hidden thing)
    {
        ObjectRef? item = null;
        try
        {
            item = CloneObject(thing.Path);
            MoveObject(item, who);
            item = item.Call<ObjectRef>("Settle") ?? item;
        }
        catch (MudRuntimeException) { }
        if (item == null || !item.IsAlive) return false;
        thing.Taken = true;
        TellObject(who, thing.FoundLine + "\n");
        if (Environment(item) != who)
        {
            try { MoveObject(item, Self); TellObject(who, $"You cannot carry {item.Call<string>("Short") ?? "it"}; it falls at your feet.\n"); }
            catch (MudRuntimeException) { item.Call("Vanish"); }
        }
        try { ThingFound(who, thing.Id); }
        catch (MudRuntimeException) { }
        return true;
    }

    /// <summary>The character (the caller) has just looked at a detail of this room. A hidden exit that names it is found, for certain.</summary>
    public void Examined(ObjectRef who, string name)
    {
        if (PreviousObject() != who || hidden.Count == 0 || Environment(who) != Self) return;
        var key = Names(name).FirstOrDefault();
        if (key == null) return;
        foreach (var exit in hidden.ToList())
            if (exit.Value.Hints.Contains(key) && !Found(who, exit.Key)) Reveal(who, exit.Key);
    }

    /// <summary>Record that this character has found a hidden thing (an exit by its direction, anything else as "#id") and tell them.</summary>
    private bool Reveal(ObjectRef who, string key)
    {
        if (!who.Call<bool>("RecordFound", key)) return false; // the character keeps the record; false if already there or refused
        var isExit = !key.StartsWith('#');
        var thing = isExit ? hidden[key] : hiddenThings[key.Substring(1)];
        TellObject(who, thing.FoundLine + "\n");
        if (isExit)
        {
            try { ExitFound(who, key); }
            catch (MudRuntimeException)
            {
                // A fault in a room's discovery hook must not undo the discovery.
            }
            if (thing.Landmark) ReportHiddenFind(who, thing);
        }
        try { ThingFound(who, thing.Id); }
        catch (MudRuntimeException) { }
        return true;
    }

    /// <summary>A secret way marked as a landmark: the first time a character finds it is a Chronicle event (wizards are left out by the event service).</summary>
    private void ReportHiddenFind(ObjectRef who, Hidden exit)
    {
        try
        {
            LoadObject("/secure/events").Call<string>("Report", "discover.hidden_find", who, new List<ObjectRef> { who }, Self, "way-" + Self.Name.Replace('/', '-').Trim('-') + "-" + exit.Id,
                new Dictionary<string, string> { ["name"] = "a secret way from " + ShortDesc });
        }
        catch (MudRuntimeException) { }
    }

    // ---- Description ----

    public override string Long() => LongFor(ThisPlayer());

    /// <summary>The room as seen by one viewer, who is not listed among the occupants.</summary>
    public string LongFor(ObjectRef? viewer)
    {
        var text = new StringBuilder();
        var lightState = QueryLightState();
        if (lightState == "dark") return DarkLook(viewer);
        // The room name is a title; every exit is a command the player can type.
        text.Append("{title}").Append(ShortDesc).Append("{/}\n").Append(DescriptionFor(viewer)).Append('\n');
        var detailed = viewer != null && viewer.Call<double>("QueryMod", "exit_detail") > 0;
        var wizard = viewer != null && viewer.Call<int>("QueryWizLevel") >= 1;
        // Hidden exits are listed for a character who has found them; a wizard sees all of them, marked.
        var ways = Exits.Keys.Concat(hidden.Keys.Where(d => !Exits.ContainsKey(d) && viewer != null && (wizard || Found(viewer, d)))).ToList();
        foreach (var gate in gates) if (!ways.Contains(gate.Key) && GateAdmits(viewer, gate.Value.Key)) ways.Add(gate.Key);
        text.Append(ways.Count == 0 ? "There are no obvious exits.\n" : "Obvious exits: " + string.Join(", ", ways.Select(d => "{cmd}" + d + "{/}" + DoorExitNote(d) + (wizard && hidden.ContainsKey(d) && !Exits.ContainsKey(d) ? " (hidden)" : "") + (detailed ? ExitNote(d, viewer!) : ""))) + "\n");

        // Identical shorts are merged: "Two giant rats are here." Things lying about (not creatures) are listed the same way as
        // everywhere else: "A minor healing potion (x2) is here."
        var counts = new Dictionary<string, int>();
        var order = new List<string>();
        var floor = new Dictionary<string, (string single, int n)>();
        var sitting = new List<string>();
        var sentences = new List<string>();
        var roster = LoadObject("/secure/roster");
        foreach (var ob in AllInventory())
        {
            if (ob == viewer) continue;
            var desc = ob.Call<string>("Short");
            if (desc == null) continue;
            if (Interactive(ob) && !roster.Call<bool>("Visible", viewer, ob)) continue; // an invisible wizard is not in the room for those who cannot see them
            // A find that this viewer has taken from (or found empty) lists itself as a sentence of its own ("A long oilcloth wrapping lies folded open here.").
            if (!Living(ob) && ob.Call<string>("QueryHereLine") is { Length: > 0 } hereLine) { sentences.Add(hereLine); continue; }
            if (!Living(ob) && ob.Call<int>("QueryQuantity") > 0)
            {
                var single = ob.Call<int>("QueryAmount") > 0 || ob.Call<int>("QueryQuantity") == 1 ? desc : ob.Call<string>("DescribeCount", 1) ?? desc;
                var state = string.Join("&", (ob.Call<string>("QueryState") ?? "").Split('&', StringSplitOptions.RemoveEmptyEntries).Where(p => !p.StartsWith("n=")));
                var key = single + "|" + state;
                if (!floor.TryGetValue(key, out var g)) { g = (single, 0); order.Add("\u0001" + key); }
                floor[key] = (g.single, g.n + Math.Max(1, ob.Call<int>("QueryQuantity")));
                continue;
            }
            if (Living(ob) && ob.Call<bool>("QueryLinkDead")) { sentences.Add((ob.Call<string>("QueryName") ?? Cap(desc)) + " stands here, staring at nothing."); continue; } // a dropped player's body
            if (Living(ob) && ob.Call<bool>("QueryResting")) { sitting.Add(desc); continue; } // "Keith is resting here."
            if (!counts.ContainsKey(desc)) { counts[desc] = 0; order.Add(desc); }
            counts[desc]++;
        }
        foreach (var desc in order)
        {
            if (desc.Length > 0 && desc[0] == '\u0001')
            {
                var g = floor[desc.Substring(1)];
                // A pile of coins names its own count ("100 gold coins"): it reads as a plural.
                text.Append(Cap(g.n > 1 ? $"{g.single} (x{g.n})" : g.single) + (char.IsDigit(g.single[0]) ? " are here.\n" : " is here.\n"));
                continue;
            }
            var n = counts[desc];
            text.Append(n == 1 ? Cap(desc) : $"{(n < CountWords.Length ? CountWords[n] : n.ToString())} {Plural(desc)}");
            text.Append(n == 1 ? " is here.\n" : " are here.\n");
        }
        foreach (var desc in sitting) text.Append(Cap(desc)).Append(" is resting here.\n");
        foreach (var line in sentences) text.Append(line).Append('\n');
        if (lightState == "dim") text.Append("It is dim here.\n");
        return text.ToString();
    }

    // ---- Darkness (docs/specs/light.md, section 5) ----

    /// <summary>The ways a character knows in the dark: the way they came in, then every exit they have used from this room since they logged in.</summary>
    private List<string> KnownWays(ObjectRef? viewer)
    {
        var known = new List<string>();
        if (viewer == null || !viewer.IsAlive) return known;
        var from = viewer.Call<string>("QueryArrivedFrom") ?? "";
        if (from != "")
            foreach (var (direction, path) in Exits)
                if (path == from) { known.Add(direction); break; }
        foreach (var direction in viewer.Call<List<string>>("QueryUsedWays", Self.Name) ?? new List<string>())
            if ((Exits.ContainsKey(direction) || hidden.ContainsKey(direction)) && !known.Contains(direction)) known.Add(direction);
        return known;
    }

    /// <summary>The room as seen in the dark: its name, what the senses give, the exits the character knows. No creature and no thing is listed.</summary>
    private string DarkLook(ObjectRef? viewer)
    {
        var text = new StringBuilder();
        text.Append("{title}").Append(ShortDesc).Append(" (dark){/}\n");
        text.Append("It is too dark to see. ").Append(DarkDesc != "" ? DarkDesc : "Nothing can be made out.").Append('\n');
        var known = KnownWays(viewer);
        var from = viewer?.Call<string>("QueryArrivedFrom") ?? "";
        if (known.Count == 0) text.Append("You cannot tell the way out. Try a direction.\n");
        else if (known.Count == 1 && from != "" && Exits.GetValueOrDefault(known[0]) == from)
            text.Append($"You feel your way: the way you came in is {{cmd}}{known[0]}{{/}}. There may be others; try a direction.\n");
        else text.Append("You feel your way: you know of " + string.Join(", ", known.Select(d => "{cmd}" + d + "{/}")) + ". There may be others; try a direction.\n");
        if (viewer != null)
            for (var i = viewer.Call<int>("QueryEnemiesHere"); i > 0; i--) text.Append("Something is fighting you.\n");
        return text.ToString();
    }

    /// <summary>The compass words that are not exits of this room answer in the dark, so that no "What?" tells a character whether they mistyped. Lit or dim: they do nothing.</summary>
    private bool Grope(string args)
    {
        var player = ThisPlayer();
        if (player == null || Environment(player) != Self || QueryLightState() != "dark") return false;
        TellObject(player, "You grope along the wall and find only stone.\n");
        return true;
    }

    private static readonly string[] Compass = { "north", "south", "east", "west", "up", "down", "northeast", "northwest", "southeast", "southwest" };

    /// <summary>Where an exit leads, and whether it is locked against the viewer (Traveler's Instinct): " (to Village Square)".</summary>
    private string ExitNote(string direction, ObjectRef viewer)
    {
        var where = "unexplored";
        // A gated way is in neither list of exits; only a viewer it admits is ever shown it.
        var path = Exits.GetValueOrDefault(direction) ?? (hidden.TryGetValue(direction, out var secret) ? secret.Path : gates[direction].Path);
        try { where = LoadObject(path).Call<string>("Short") ?? where; }
        catch (MudRuntimeException) { }
        return $" (to {where}{(locks.ContainsKey(direction) && !CanUseExit(viewer, direction) ? ", locked" : "")})";
    }

    private static string Cap(string text) => text.Length == 0 ? text : char.ToUpper(text[0]) + text.Substring(1);

    /// <summary>"a giant rat" becomes "giant rats"; "the corpse of a large rat" becomes "corpses of large rats" (a name without an article stays as it is).</summary>
    private static string Plural(string desc)
    {
        foreach (var article in new[] { "a ", "an ", "the " })
            if (desc.StartsWith(article)) { desc = desc.Substring(article.Length); break; }
        var of = desc.IndexOf(" of ", StringComparison.Ordinal);
        if (of > 0)
        {
            var head = desc.Substring(0, of);
            var tail = desc.Substring(of);
            if (head == "corpse" && (tail.StartsWith(" of a ") || tail.StartsWith(" of an "))) return "corpses of " + Plural(tail.Substring(4));
            return Plural(head) + tail;
        }
        var cut = desc.LastIndexOf(' ') + 1;
        var front = desc.Substring(0, cut);
        var word = desc.Substring(cut);
        string[] same = { "deer", "sheep", "fish" };
        if (Array.IndexOf(same, word) >= 0) return desc;
        if (word == "mouse") return front + "mice";
        if (word == "goose") return front + "geese";
        if (word.EndsWith("man") && word != "human" && word != "german" && word != "roman") return front + word.Substring(0, word.Length - 2) + "en";
        foreach (var f in new[] { "wolf", "thief", "elf", "dwarf", "calf", "leaf", "loaf", "shelf" })
            if (word == f) return front + f.Substring(0, f.Length - 1) + "ves";
        foreach (var fe in new[] { "knife", "wife", "life" })
            if (word == fe) return front + fe.Substring(0, fe.Length - 2) + "ves";
        if (desc.EndsWith("s") || desc.EndsWith("x") || desc.EndsWith("ch") || desc.EndsWith("sh")) return desc + "es";
        return desc + "s";
    }

    private static List<string> Names(string names)
    {
        var result = new List<string>();
        foreach (var raw in names.Split(','))
        {
            var name = raw.Trim().ToLowerInvariant();
            foreach (var article in new[] { "the ", "a ", "an " })
                if (name.StartsWith(article)) { name = name.Substring(article.Length); break; }
            if (name != "") result.Add(name);
        }
        return result;
    }

    // ---- Reset, spawns and encounters ----

    /// <summary>Called every ResetSeconds. Tops up the spawns. Override it, and call base.Reset(), for more.</summary>
    public virtual void Reset()
    {
        if (timedReset) // only the room's own timed reset shuts its doors and puts its hidden items back: a call from another object cannot
        {
            ResetDoors();
            foreach (var thing in hiddenThings.Values) thing.Taken = false;
        }
        foreach (var spawn in spawns) Fill(spawn, false);
        foreach (var encounter in encounters)
        {
            if (encounter.Current is not { IsAlive: true } creature) continue;
            if (creature.Call<bool>("QueryInCombat")) continue;
            TellRoom(Self, $"{Cap(creature.Call<string>("Short") ?? "Someone")} wanders off.\n");
            creature.Call("WanderOff");
            encounter.Current = null;
        }
        foreach (var spawn in spawns)
            foreach (var handle in spawn.Handles)
                if (handle.IsAlive) handle.Call("OnReset");
    }

    private void ArmReset()
    {
        if (resetArmed) return;
        resetArmed = true;
        CallOut(ResetCall, Math.Max(1, ResetSeconds));
    }

    private void ResetCall()
    {
        resetArmed = false;
        ArmReset(); // first, so that an error in Reset() cannot stop the cycle
        timedReset = true;
        try { Reset(); }
        finally { timedReset = false; }
    }

    /// <summary>The reset shuts every door that closes on reset (and locks it again if it has a key). The side that shuts it tells both rooms.</summary>
    private void ResetDoors()
    {
        foreach (var (direction, door) in doors.ToList())
        {
            if (!door.ClosesOnReset) continue;
            bool shut;
            try { DoorBits(door); shut = LoadObject(DoorDaemon).Call<bool>("Reset", door.Key, door.KeyId != ""); }
            catch (MudRuntimeException) { continue; }
            if (!shut) continue;
            TellRoom(Self, $"The {door.Name} {DoorWhere(direction)} swings shut.\n");
            TellPartner(door, "swings shut");
        }
    }

    /// <summary>Tell the room on the other side of a door what has happened to it.</summary>
    private void TellPartner(DoorInfo door, string what)
    {
        try { LoadObject(door.Partner).Call("DoorHeard", Here, what); }
        catch (MudRuntimeException) { }
    }

    /// <summary>
    /// The room on the other side of a door says what has happened to the door, to this room. Only that room may say it, and it changes nothing
    /// (the state is the register's): it is a line for the people here.
    /// </summary>
    public void DoorHeard(string fromPath, string what)
    {
        var caller = PreviousObject();
        if (caller == null || caller.IsClone || caller.Name != fromPath || what is not ("swings open" or "is pushed shut" or "swings shut")) return;
        foreach (var (direction, door) in doors)
            if (door.Partner == fromPath) TellRoom(Self, $"The {door.Name} {DoorWhere(direction)} {what}.\n");
    }

    /// <summary>Replace spawned things that are gone: dead creatures, items that left the room.</summary>
    private void Fill(Spawn spawn, bool strict)
    {
        spawn.Handles.RemoveAll(h => !h.IsAlive || (!h.Call<bool>("IsCreature") && Environment(h) != Self));
        // A killed creature whose corpse still lies here still counts: it is not replaced until the corpse is gone.
        var key = "s" + spawns.IndexOf(spawn);
        var corpses = CorpsesHere(key);
        while (spawn.Handles.Count + corpses < spawn.Count)
        {
            try
            {
                var thing = CloneObject(spawn.Paths[spawn.Paths.Length == 1 ? 0 : Random(spawn.Paths.Length)]);
                MoveObject(thing, Self);
                if (thing.Call<bool>("IsMonster")) thing.Call("SetSpawnSlot", Self, key);
                if (thing.Call<bool>("IsMonster")) Counted(thing, key);
                spawn.Handles.Add(thing);
            }
            catch (MudRuntimeException) when (!strict)
            {
                return; // a later reset tries again
            }
        }
    }

    /// <summary>The population register counts every creature a room makes (docs/GAME_SYSTEMS.md, "Population"). Best effort.</summary>
    private void Counted(ObjectRef creature, string key)
    {
        try { LoadObject("/secure/population").Call("Spawned", creature, key); }
        catch (MudRuntimeException) { }
    }

    /// <summary>How many corpses of creatures from this spawn or encounter of this room lie in it (a player's corpse, a corpse from elsewhere or one carried out does not count).</summary>
    private int CorpsesHere(string key) =>
        AllInventory(Self).Count(o => o.Call<bool>("IsCorpse") && o.Call<ObjectRef>("QuerySpawnRoom") == Self && o.Call<string>("QuerySpawnKey") == key);

    private void MaybeEncounter()
    {
        if (encounters.Count == 0 || Time() - lastEncounter < 60) return;
        if (encounters.Any(e => e.Current is { IsAlive: true })) return;
        foreach (var encounter in encounters)
        {
            if (Random(100) >= encounter.Percent) continue;
            if (CorpsesHere("e" + encounters.IndexOf(encounter)) > 0) continue; // the last one's corpse still lies here
            try
            {
                var creature = CloneObject(encounter.Path);
                MoveObject(creature, Self);
                if (creature.Call<bool>("IsMonster")) creature.Call("SetSpawnSlot", Self, "e" + encounters.IndexOf(encounter));
                if (creature.Call<bool>("IsMonster")) Counted(creature, "e" + encounters.IndexOf(encounter));
                encounter.Current = creature;
                lastEncounter = Time();
                TellRoom(Self, $"{Cap(creature.Call<string>("Short") ?? "Something")} wanders in.\n");
            }
            catch (MudRuntimeException)
            {
                // A missing creature file must not stop a player from walking in.
            }
            return;
        }
    }
}
