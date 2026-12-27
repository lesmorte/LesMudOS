// @inherit /std/living

/// <summary>
/// A non-player character. Peaceful by default; talks when spoken to, answers
/// questions, and does small idle actions while a player is watching.
/// </summary>
public class Npc : Living
{
    /// <summary>Peaceful creatures cannot be attacked.</summary>
    protected bool Peaceful = true;

    private readonly List<string> chat = new();
    private readonly List<string> topicKeys = new();
    private readonly List<string> topicLines = new();
    private readonly List<string> emoteLines = new();
    private readonly List<int> emotePercents = new();
    private readonly Dictionary<string, int> chatIndex = new();
    private readonly List<string> topicQuests = new(); // parallel to topicKeys: the quests (comma-separated ids) a topic's answer is part of, or ""
    private readonly List<string> chatQuests = new();  // parallel to chat
    private readonly Dictionary<string, Dictionary<string, string>> questDefs = new();
    private string questChatId = "";
    private string questChatLine = "";

    public Npc()
    {
        EnableCommands(); // creatures are living: they are offered commands and receive room messages
    }

    public override bool QueryPeaceful() => Peaceful;

    /// <summary>A line for "talk". Lines come in the order added and wrap round; the first is the main dialogue.</summary>
    /// <summary>quests (comma-separated quest ids) says the line is part of those quests: a character who has been spoken to keeps it in their quest journal.</summary>
    protected void AddChat(string line, string quests = "")
    {
        chat.Add(line);
        chatQuests.Add(quests);
    }

    /// <summary>The reply to "ask <npc> about <keyword>". keywords is comma-separated.</summary>
    /// <summary>quests (comma-separated quest ids) says the answer is part of those quests: it, and what was asked, go in the asker's quest journal.</summary>
    protected void AddTopic(string keywords, string line, string quests = "")
    {
        topicKeys.Add(keywords.ToLowerInvariant());
        topicLines.Add(line);
        topicQuests.Add(quests);
        topicNeeds.Add(("", ""));
    }

    /// <summary>The same for a topic that exists only for those who stand at this tier ("friendly") or better with a faction. To anyone else it is a topic like any other they get no answer to.</summary>
    protected void AddTopic(string keywords, string line, string faction, string tier)
    {
        AddTopic(keywords, line);
        topicNeeds[^1] = (faction, tier);
    }

    private bool TopicOpen(int i, ObjectRef who) => topicNeeds[i].Faction == "" || StandsAt(who, topicNeeds[i].Faction, topicNeeds[i].Tier);

    // ---- Factions (docs/BUILDING.md, "Factions and standing") ----

    private const string StandingLedger = "/secure/factions";
    private readonly List<(string Faction, string Tier)> topicNeeds = new(); // parallel to topicKeys

    /// <summary>One of the faction's people who knows the figures: asked about standing, says the exact number and what the next tier needs.</summary>
    protected bool StandingContact;
    /// <summary>A keeper of ledgers: asked about standing, gives the number with every faction the asker has met, except hidden ones.</summary>
    protected bool StandingClerk;
    /// <summary>Takes gifts of gold for its faction: `donate N gold to NAME`.</summary>
    protected bool TakesDonations;
    /// <summary>What it says as it takes a gift.</summary>
    protected string DonationThanks = "That is generous of you. It will be put to use.";
    /// <summary>What it says when the faction can take no more from this character for now.</summary>
    protected string DonationEnough = "You have done enough for one day. Keep your gold.";

    private static readonly string[] StandingWords = { "standing", "my standing", "reputation", "my reputation", "favor", "favour", "rank" };
    private readonly HashSet<string> remarked = new(); // who has had the faction's greeting this visit

    /// <summary>Does the character stand at this tier ("friendly") or better with the faction?</summary>
    protected bool StandsAt(ObjectRef who, string faction, string tier)
    {
        try { return LoadObject(StandingLedger).Call<bool>("AtLeast", who.Call<string>("QueryName") ?? "", faction, tier); }
        catch (MudRuntimeException) { return false; }
    }

    /// <summary>The faction's greeting for this character, before anything else is said, once a visit. Return another line to say that, or "" for none.</summary>
    protected virtual string FactionRemark(ObjectRef who, string line) => line;

    // To speak with one of a faction's people is to know that there is such a faction.
    private void MeetFaction(ObjectRef who)
    {
        if (Faction == "") return;
        try { LoadObject(StandingLedger).Call("Discover", who, Faction); }
        catch (MudRuntimeException) { }
    }

    private string Greeting(ObjectRef who)
    {
        var name = who.Call<string>("QueryName") ?? "";
        if (Faction == "" || !remarked.Add(name)) return "";
        try { return FactionRemark(who, LoadObject(StandingLedger).Call<string>("RemarkLine", name, Faction) ?? "") is { Length: > 0 } line ? Speech(line) + "\n" : ""; }
        catch (MudRuntimeException) { return ""; }
    }

    private string? StandingAnswer(ObjectRef who, string topic)
    {
        if (!(StandingClerk || (StandingContact && Faction != "")) || Array.IndexOf(StandingWords, topic) < 0) return null;
        try
        {
            var ledger = LoadObject(StandingLedger);
            var name = who.Call<string>("QueryName") ?? "";
            var line = StandingClerk ? ledger.Call<string>("LedgerText", name) : ledger.Call<string>("ExactText", name, Faction, "us");
            return string.IsNullOrEmpty(line) ? null : Speech(line);
        }
        catch (MudRuntimeException) { return null; }
    }

    private bool CmdDonate(string args)
    {
        var who = ThisPlayer();
        var words = (args ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        words.RemoveAll(w => w is "gold" or "coins" or "to" or "the");
        if (who == null || words.Count < 2 || !int.TryParse(words[0], out var gold) || gold < 1) { NotifyFail("Usage: {cmd}donate{/} N {cmd}gold to{/} NPC"); return false; }
        if (!Id(string.Join(" ", words.Skip(1)))) { NotifyFail("Donate to whom?"); return false; } // another here may answer to it
        Spoken(who);
        MeetFaction(who);
        if (who.Call<int>("QueryGold") < gold) { Write("You do not have that much gold.\n"); return true; }
        var ledger = LoadObject(StandingLedger);
        var price = ledger.Call<int>("QueryDonationPrice", who.Call<string>("QueryName") ?? "", Faction);
        if (price == 0) { Write(Speech(DonationEnough) + "\n"); return true; }
        if (gold < price) { Write(Speech($"A gift that small would cost more to write down. {price} gold is the least I can enter.") + "\n"); return true; }
        var taken = ledger.Call<int>("Donate", who, Faction, gold);
        if (taken < 1) { if (taken == 0) Write(Speech(DonationEnough) + "\n"); return true; }
        Write($"You give {Name} {taken} gold{(taken < gold ? ", which is all that is of use today" : "")}.\n");
        Write(Speech(DonationThanks) + "\n");
        who.Call("SaveAfterFind");
        return true;
    }

    // ---- Quests (docs/specs/quest-journal.md) ----

    /// <summary>
    /// Describe a quest this NPC gives, for the quest journal. title is what the quest log shows; area where it is given; completed and abandoned
    /// are one or two sentences in the game's voice for the journal's summary of a quest the character finished or gave up (without them a plain
    /// sentence is made); items are the program paths (comma-separated) of what the quest has the character carry, taken back when it is abandoned;
    /// objectives are lines "kill|PATH|text" (that creature kind has been killed) or "have|PATH|text|COUNT" (that many of that item carried),
    /// one per line; a quest that must not be given up sets abandonable false.
    /// </summary>
    protected void DefineQuest(string id, string title, string area, string completed, string abandoned, string items = "", string objectives = "", bool abandonable = true)
    {
        questDefs[id] = new Dictionary<string, string>
        {
            ["title"] = title, ["area"] = area, ["completed"] = completed, ["abandoned"] = abandoned, ["items"] = items, ["objectives"] = objectives,
            ["abandonable"] = abandonable ? "yes" : "no", ["giver"] = Name,
        };
    }

    /// <summary>One line about how far this character has got in an active quest of this giver, shown by the journal under the objectives; null for none.</summary>
    public virtual string? QueryProgressNote(string questId, ObjectRef who) => null;

    /// <summary>What this NPC says of one of its quests (title, area, completed, abandoned, items, objectives, abandonable, giver), or null. The journal reads it.</summary>
    public Dictionary<string, string>? QueryQuestDefinition(string id) => questDefs.TryGetValue(id, out var d) ? new Dictionary<string, string>(d) : null;

    /// <summary>Say a line to the room as this NPC, as part of quests (comma-separated ids) for one character: it is also written in that character's quest journal.</summary>
    protected void QuestSay(ObjectRef? who, string quests, string line)
    {
        if (Environment() is { } room) TellRoom(room, Speech(line) + "\n");
        if (who != null) RecordQuest(who, quests, "", line);
    }

    /// <summary>
    /// A line of narration (an action, not speech) as part of quests for one character: toYou is told to that character and written in their quest journal;
    /// toRoom, if given, is what everyone else here is told (the character is left out).
    /// </summary>
    protected void NarrateTo(ObjectRef who, string quests, string toYou, string toRoom = "")
    {
        TellObject(who, toYou + "\n");
        if (toRoom != "" && Environment() is { } room) TellRoom(room, toRoom + "\n", who);
        RecordQuest(who, quests, "", toYou);
    }

    /// <summary>Does the asked topic name one of these keys (comma-separated)? Equal to a key, or containing it.</summary>
    protected static bool TopicHas(string topic, string keys)
    {
        topic = (topic ?? "").ToLowerInvariant().Trim();
        foreach (var raw in keys.Split(','))
        {
            var key = raw.Trim();
            if (key != "" && (topic == key || topic.Contains(key))) return true;
        }
        return false;
    }

    /// <summary>The one place quest speech is written down: the quest journal of the character it was said to (never of anyone else who heard it).</summary>
    protected void RecordQuest(ObjectRef who, string quests, string asked, string line)
    {
        if (quests == "" || who == null || !who.IsAlive || !Interactive(who)) return;
        who.Call("QuestHeard", quests, asked, Name, line);
    }

    /// <summary>An idle action shown to the room, with this percent chance per heartbeat while a player is present.</summary>
    protected void AddEmote(string line, int percent)
    {
        emoteLines.Add(line);
        emotePercents.Add(percent);
    }

    /// <summary>
    /// Once a player has completed the quest (state 2), the main line (the first one added) is replaced
    /// for that player by this one, and the other chat lines stay as they are. For thanks after a quest.
    /// </summary>
    protected void AddChatAfterQuest(string questId, string line)
    {
        questChatId = questId;
        questChatLine = line;
    }

    /// <summary>Replaces the next chat line for this player (for example after a quest). Null for the normal line.</summary>
    protected virtual string? TalkOverride(ObjectRef who) => null;

    /// <summary>Called when someone talks to this NPC or asks it something. A patrol stops walking for a moment here.</summary>
    protected virtual void Spoken(ObjectRef who) { }

    /// <summary>Called when the room resets. Shopkeepers restock here.</summary>
    public virtual void OnReset() { }

    /// <summary>Leave the game quietly (used by rooms for encounters).</summary>
    public void WanderOff() => Destruct();

    protected string Speech(string line) => $"{Name} says: \"{line}\"";

    /// <summary>Called by the "talk" command. Returns what is shown to the player.</summary>
    public string? Talk(ObjectRef who)
    {
        spokenAtMs = TimeMs();
        Spoken(who);
        MeetFaction(who);
        var greeting = Greeting(who);
        var line = TalkOverride(who);
        if (line == null && chat.Count > 0)
        {
            var key = who.Call<string>("QueryName") ?? "";
            var index = chatIndex.GetValueOrDefault(key);
            line = chat[index % chat.Count];
            if (index % chat.Count == 0 && questChatId != "" && who.Call<int>("QueryQuest", questChatId) == 2) line = questChatLine;
            else RecordQuest(who, chatQuests[index % chat.Count], "", line);
            chatIndex[key] = index + 1;
        }
        return greeting + (line == null ? $"{Name} has nothing to say to you." : Speech(line));
    }

    /// <summary>Does one of this NPC's topics have exactly this word among its keys?</summary>
    protected bool HasTopic(string word)
    {
        word = (word ?? "").ToLowerInvariant().Trim();
        return word != "" && topicKeys.Any(keys => keys.Split(',').Any(k => k.Trim() == word));
    }

    /// <summary>Called by the "ask" command.</summary>
    public virtual string? Ask(ObjectRef who, string topic)
    {
        spokenAtMs = TimeMs();
        Spoken(who);
        MeetFaction(who);
        topic = topic.ToLowerInvariant().Trim();
        if (StandingAnswer(who, topic) is { } figures) return figures;
        // The best match wins, not the first: an exact key; else the longest key found in what was asked
        // ("oakenfell" before "oak"); else the first key that contains what was asked (three letters or more).
        var best = -1; var bestLength = 0; var loose = -1;
        for (var i = 0; i < topicKeys.Count; i++)
        {
            if (!TopicOpen(i, who)) continue;
            foreach (var raw in topicKeys[i].Split(','))
            {
                var key = raw.Trim();
                if (key == "") continue;
                if (key == topic) return Answer(who, topic, i);
                if (topic.Contains(key) && key.Length > bestLength) { best = i; bestLength = key.Length; }
                else if (loose < 0 && topic.Length >= 3 && key.Contains(topic)) loose = i;
            }
        }
        if (best >= 0) return Answer(who, topic, best);
        if (loose >= 0) return Answer(who, topic, loose);
        var asked = questionWord;
        questionWord = "";
        return LoreAnswer(who, topic, asked) ?? Shrugs();
    }

    // ---- What people know (docs/BUILDING.md, "What people know") ----

    private const string LoreDaemon = "/secure/lore";

    /// <summary>True for a person that answers only from its own topics, never from what people know (a gatekeeper with one line, a monster that talks).</summary>
    protected bool Taciturn;

    private readonly List<string> loreGroups = new();
    private readonly List<string> loreKnows = new();
    private readonly List<string> loreDoesNotKnow = new();
    private string loreHome = "", loreRole = "", loreShrug = "", firstRoom = "", questionWord = "";
    private List<string>? homeCache;
    private bool loreNoted;

    /// <summary>Groups this person belongs to (registered words, comma-separated; any number of calls): child, guard, merchant, thief, ...</summary>
    protected void Group(string groups)
    {
        foreach (var g in (groups ?? "").Split(',')) { var w = g.Trim().ToLowerInvariant(); if (w != "" && !loreGroups.Contains(w)) loreGroups.Add(w); }
    }

    /// <summary>Where this person's knowledge comes from: a room, or a domain folder. Default: the area of the first room it was placed in.</summary>
    protected void Home(string path) { loreHome = path ?? ""; homeCache = null; }

    /// <summary>This person knows this subject (a key or a line id of a lore row) whatever the row says of who may.</summary>
    protected void Knows(string keyOrId) { if ((keyOrId ?? "").Trim() != "") loreKnows.Add(keyOrId.Trim().ToLowerInvariant()); }

    /// <summary>This person does not know this subject (a key or a line id), whatever the row says.</summary>
    protected void DoesNotKnow(string keyOrId) { if ((keyOrId ?? "").Trim() != "") loreDoesNotKnow.Add(keyOrId.Trim().ToLowerInvariant()); }

    /// <summary>This person's own "I don't know", said as speech. Default: shrugs, "I can't tell you anything about that."</summary>
    protected void Shrug(string line) => loreShrug = line ?? "";

    /// <summary>How others describe this person, for the answers about people ("the blacksmith, in the smithy on the square"). Without it nobody can be asked about this one.</summary>
    protected void Role(string line) => loreRole = line ?? "";

    private string Shrugs() => loreShrug != "" ? Speech(loreShrug) : $"{Name} shrugs. \"I can't tell you anything about that.\"";

    public List<string> QueryGroups() => new(loreGroups);
    public List<string> QueryKnowsList() => new(loreKnows);
    public List<string> QueryDoesNotKnowList() => new(loreDoesNotKnow);
    public string QueryRole() => loreRole;
    public bool QueryTaciturn() => Taciturn;
    public bool QueryLoreAware() => true;

    /// <summary>
    /// Where this person's knowledge comes from, as room path, area name and region name (any may be ""). From Home, or else the room it was first
    /// placed in; kept for good once found, so a wanderer keeps the home it started in.
    /// </summary>
    public List<string> QueryHome()
    {
        if (homeCache != null) return new List<string>(homeCache);
        string at = loreHome, room = "";
        if (at == "") { if (firstRoom == "" && Environment() is { } here) firstRoom = here.Name; at = firstRoom; room = at; }
        if (at == "") return new List<string> { "", "", "" };
        List<string>? found = null;
        try { found = LoadObject(LoreDaemon).Call<List<string>>("ResolveHome", at); }
        catch (MudRuntimeException) { }
        homeCache = found ?? new List<string> { room, "", "" };
        return new List<string>(homeCache);
    }

    /// <summary>What this person would do if asked about a subject: "answer", "heard", "refuse" or "" (a shrug). For tests and the wizard command.</summary>
    public string QueryKnows(string subject)
    {
        if (Taciturn) return "";
        try { return LoadObject(LoreDaemon).Call<string>("QueryVerdict", Self, subject ?? "") ?? ""; }
        catch (MudRuntimeException) { return ""; }
    }

    public override void OnMoved(ObjectRef? from)
    {
        base.OnMoved(from);
        if (loreNoted || Environment() is not { } room) return;
        loreNoted = true;
        if (firstRoom == "") firstRoom = room.Name;
        try { LoadObject(LoreDaemon).Call("RegisterNpc", Self); }
        catch (MudRuntimeException) { }
    }

    /// <summary>Called by the "ask" command for the forms "ask NPC where is X" (word where, who, what or how). An NPC's own topics are matched on X alone, as for "about".</summary>
    public string? AskWord(ObjectRef who, string word, string subject)
    {
        questionWord = word ?? "";
        try { return Ask(who, subject); }
        finally { questionWord = ""; }
    }

    private string? LoreAnswer(ObjectRef who, string topic, string word)
    {
        if (Taciturn) return null;
        List<string>? r;
        try { r = LoadObject(LoreDaemon).Call<List<string>>("Lookup", Self, who, topic, word); }
        catch (MudRuntimeException) { return null; }
        if (r == null || r.Count < 3 || r[1] == "") return null;
        RecordQuest(who, r[2], $"ask {Name} about {topic.Replace("{", "{{")}", r[1]);
        return Speech(r[1]);
    }

    /// <summary>The reply to a topic. A topic that belongs to quests is also written, with the question, in the asker's quest journal.</summary>
    private string Answer(ObjectRef who, string topic, int i)
    {
        RecordQuest(who, topicQuests[i], $"ask {Name} about {topic.Replace("{", "{{")}", topicLines[i]);
        return Speech(topicLines[i]);
    }

    private bool PlayerPresent()
    {
        var room = Environment();
        return room != null && AllInventory(room).Any(o => Interactive(o));
    }

    protected override void Noticed(ObjectRef other)
    {
        if (emoteLines.Count > 0 && Interactive(other)) SetHeartBeat(true);
        if (Faction == "" || !Interactive(other)) return;
        remarked.Remove(other.Call<string>("QueryName") ?? ""); // a new visit
        if (TakesDonations) AddAction("donate", CmdDonate);
    }

    protected override bool NeedsHeartBeat() => emoteLines.Count > 0 && PlayerPresent();

    protected override void Tick()
    {
        if (emoteLines.Count == 0 || !PlayerPresent() || Environment() is not { } room) return;
        var i = Random(emoteLines.Count);
        if (Random(100) < emotePercents[i]) TellRoom(room, emoteLines[i] + "\n");
    }

    // ---- Recovery after a fight (docs/BUILDING.md, "Creatures recover") ----

    /// <summary>How long a creature must be out of a fight, with none of its enemies in its room, before it recovers fully.</summary>
    protected const int RecoverySeconds = 20;

    /// <summary>Set true in Create() for a creature that must keep its wounds, its spent resources and its helpers between fights.</summary>
    protected bool NoRecovery;

    private int recoveryTimer;
    private long quietSince;
    private readonly List<ObjectRef> helpers = new();
    private ObjectRef? summoner;

    /// <summary>Called when this creature recovers: clear whatever remembers the last fight (a flag that stops a call for help being made twice).</summary>
    protected virtual void Recovered() { }

    /// <summary>
    /// Register a creature this one called to its aid. When this creature recovers after a fight, its helpers leave. A helper is not touched
    /// if its summoner dies. Call it for each creature the summoner clones as a helper, after it is in the room.
    /// </summary>
    protected void AddHelper(ObjectRef helper)
    {
        if (helper == null || !helper.IsAlive || helper == Self) return;
        helpers.RemoveAll(h => !h.IsAlive);
        helpers.Add(helper);
        helper.Call("SetSummoner", Self);
    }

    /// <summary>The creature that called this one (set once, by that creature's AddHelper).</summary>
    public void SetSummoner(ObjectRef by)
    {
        if (summoner == null && PreviousObject() == by) summoner = by;
    }

    /// <summary>The summoner asks its helper to go. Nobody else can send it away.</summary>
    public void Dismiss()
    {
        if (summoner == null || PreviousObject() != summoner || Dead) return;
        Dead = true;
        ResetCombat();
        ClearEnemies();
        Destruct();
    }

    protected override void Engaged()
    {
        if (NoRecovery || Dead || recoveryTimer != 0) return;
        quietSince = 0;
        recoveryTimer = CallOut(RecoveryWatch, 1.0);
    }

    // Once a second while there is something to recover from: any enemy in the room restarts the count; after RecoverySeconds without one, recover.
    private void RecoveryWatch()
    {
        recoveryTimer = 0;
        if (Dead || !Self.IsAlive || NoRecovery) return;
        var now = TimeMs();
        if (QueryInCombat()) quietSince = 0;
        else if (quietSince == 0) quietSince = now;
        else if (now - quietSince >= RecoverySeconds * 1000L)
        {
            quietSince = 0;
            Recover();
            return;
        }
        recoveryTimer = CallOut(RecoveryWatch, 1.0);
    }

    private bool Lit(ObjectRef room) => room.Call<string>("QueryLightState") != "dark"; // nothing to see in the dark

    private void Recover()
    {
        var room = Environment();
        var wounded = RestoreAfterFight();
        var gone = helpers.Where(h => h.IsAlive && !h.Call<bool>("IsDead")).ToList();
        helpers.Clear();
        if (room != null && wounded && Lit(room)) TellRoom(room, $"{Cap(QueryLabel())}'s wounds have closed.\n");
        foreach (var helper in gone)
        {
            if (Environment(helper) is { } where && Lit(where)) TellRoom(where, $"{Cap(helper.Call<string>("QueryLabel") ?? "It")} slinks away.\n");
            helper.Call("Dismiss");
        }
        Recovered();
    }

    // ---- Walking (shared by patrols and wanderers) ----

    /// <summary>
    /// Walk through an exit: the room left reads the leaving line, the room entered the arriving line ({name}: the short description;
    /// {dir}: the exit; {from}: where it came from as the people there would say it). With lit, the dark reads "Something moves off." and
    /// "Something comes in." instead (TellRoomLit). The exit and the room must have been chosen already.
    /// </summary>
    protected void WalkThrough(ObjectRef here, string direction, ObjectRef destination, string leaveLine, string arriveLine, bool lit)
    {
        var label = Cap(QueryLabel());
        var leave = leaveLine.Replace("{name}", label).Replace("{dir}", direction) + "\n";
        if (lit) TellRoomLit(here, leave, "Something moves off.\n", Self); else TellRoom(here, leave, Self);
        MoveObject(Self, destination);
        var arrive = arriveLine.Replace("{name}", label).Replace("{from}", FromWords(destination, here.Name)) + "\n";
        if (lit) TellRoomLit(destination, arrive, "Something comes in.\n", Self); else TellRoom(destination, arrive, Self);
    }

    /// <summary>Where a walker came from, as the people in the new room would say it: "the south", "above", or "somewhere".</summary>
    protected string FromWords(ObjectRef room, string previous)
    {
        foreach (var d in room.Call<List<string>>("QueryExits") ?? new List<string>())
            if (room.Call<string>("QueryExitPath", d) == previous) return d == "up" ? "above" : d == "down" ? "below" : "the " + d;
        return "somewhere";
    }

    /// <summary>May a walker made from this file enter this room? One made under /wiz walks only in its own wizard's home; any other never enters /wiz.</summary>
    protected bool MayWalkInto(string path)
    {
        var mine = Self.ProgramPath.ToLowerInvariant();
        var there = path.ToLowerInvariant();
        if (!mine.StartsWith("/wiz/")) return !there.StartsWith("/wiz/");
        var parts = mine.Split('/');
        return parts.Length > 3 && there.StartsWith("/wiz/" + parts[2] + "/");
    }

    // ---- Wandering (docs/BUILDING.md, "Wandering creatures, ranges and generators") ----

    private const string PopulationRegister = "/secure/population";
    /// <summary>The range it wanders in: a range of its area ("meadow"), a full name ("/domains/x/y:meadow"), or "" for the rooms of the directory it appeared in. A generator gives its own.</summary>
    protected string WanderRange = "";
    /// <summary>A leash: never more than this many steps from where it appeared (0: none).</summary>
    protected int MaxSteps;
    /// <summary>The lines of a wandering step: {name}, {from} and {dir} as for a patrol.</summary>
    protected string WanderArrive = "{name} wanders in from {from}.";
    protected string WanderLeave = "{name} wanders off {dir}.";
    /// <summary>Seconds it stays still after someone talks to it or asks it something.</summary>
    protected int WanderTalkPause = 20;

    private int wanderMin, wanderMax, wanderPercent = 100;
    private string wanderKey = "";
    private string generatorPath = "";
    private string wanderHome = "";
    private string cameFrom = "";
    private readonly List<string> walk = new();
    private long spokenAtMs;
    private int wanderSteps;

    /// <summary>
    /// Make it wander: at each turn, after a random time between the two (10 seconds at least), it takes a step with this chance. Call it in
    /// Create(); it joins the population register once it stands in a room. Works for a creature from a generator, a room's spawn or anywhere.
    /// </summary>
    protected void SetWander(int minSeconds, int maxSeconds, int percent = 100)
    {
        if (maxSeconds <= 0) { wanderMin = wanderMax = 0; return; }
        wanderMin = Math.Max(10, minSeconds);
        wanderMax = Math.Max(wanderMin, maxSeconds);
        wanderPercent = Math.Clamp(percent, 1, 100);
        CallOut(JoinRegister, 0);
    }

    private void JoinRegister()
    {
        if (generatorPath != "" || wanderKey != "" || wanderMax <= 0 || Environment() is not { } room) return;
        try { wanderKey = LoadObject(PopulationRegister).Call<string>("Wander") ?? ""; }
        catch (MudRuntimeException) { wanderKey = ""; }
        if (wanderKey != "") StartWalk(room.Name);
    }

    private void StartWalk(string at)
    {
        wanderHome = at;
        walk.Clear();
        walk.Add(at);
        cameFrom = "";
    }

    /// <summary>The pace: min, max and percent (0, 0, 100 for a creature that does not wander).</summary>
    public List<int> QueryWanderPace() => new() { wanderMin, wanderMax, wanderPercent };

    public string QueryWanderRange() => WanderRange;

    /// <summary>Does it wander now (it has a pace and a range)?</summary>
    public bool QueryWanders() => wanderMax > 0 && wanderKey != "";

    /// <summary>The generator that made it, or "".</summary>
    public string QueryGenerator() => generatorPath;

    /// <summary>Steps from where it appeared, counted as the leash counts them.</summary>
    public int QueryStepsFromHome() => Math.Max(0, walk.Count - 1);

    private bool FromRegister()
    {
        var caller = PreviousObject();
        return caller != null && !caller.IsClone && caller.ProgramPath == PopulationRegister;
    }

    /// <summary>The register binds a creature it made for a generator: its range, its leash, and whether it may carry a summons. The register only.</summary>
    public void BindGenerator(string generator, string range, bool noSummons, int maxSteps)
    {
        if (!FromRegister() || generatorPath != "") return;
        generatorPath = generator ?? "";
        wanderKey = range ?? "";
        if (maxSteps > 0) MaxSteps = maxSteps;
        if (noSummons) NoSummonsFromRegister();
        if (Environment() is { } room) StartWalk(room.Name);
    }

    /// <summary>A generator's pace for what it makes. The register only.</summary>
    public void SetWanderFromRegister(int minSeconds, int maxSeconds, int percent, string range)
    {
        if (!FromRegister()) return;
        wanderMin = Math.Max(10, minSeconds);
        wanderMax = Math.Max(wanderMin, maxSeconds);
        wanderPercent = Math.Clamp(percent, 1, 100);
        wanderKey = range ?? wanderKey;
    }

    /// <summary>A creature of a fast generator never carries a hidden class's summons (decision 14 of the wandering spec). A monster overrides it.</summary>
    protected virtual void NoSummonsFromRegister() { }

    /// <summary>After a long sleep the register scatters wanderers over the rooms of their range, unseen. The register only.</summary>
    public void ScatterTo(ObjectRef room)
    {
        if (!FromRegister() || Dead || room == null || !room.IsAlive) return;
        MoveObject(Self, room);
        StartWalk(room.Name);
    }

    private bool PlayerIn(ObjectRef room) => AllInventory(room).Any(o => o.IsAlive && o.Call<bool>("IsPlayerCharacter") && (Interactive(o) || o.Call<bool>("QueryLinkDead")));

    private int StepsTo(string path)
    {
        var at = walk.IndexOf(path);
        return at >= 0 ? at : walk.Count;
    }

    /// <summary>Could a wanderer step into this loaded room? Not a NoWander room, not a Safe one for a monster, not a room that holds the crowd, and not a room where a player is fighting for an aggressive creature.</summary>
    private bool Suitable(ObjectRef room, bool monster, bool aggressive, int crowd)
    {
        if (room.Call<bool>("QueryNoWander")) return false;
        if (monster && room.Call<bool>("QuerySafe")) return false;
        if (AllInventory(room).Count(o => o != Self && o.IsAlive && o.Call<bool>("QueryWanders")) >= crowd) return false;
        if (aggressive && AllInventory(room).Any(o => o.IsAlive && o.Call<bool>("IsPlayerCharacter") && o.Call<bool>("QueryInCombat"))) return false;
        return true;
    }

    /// <summary>
    /// One turn of a wanderer, run by the population register's clock (the register only). Returns 0 if it stayed, 1 if it stepped, 2 if it
    /// stepped and loaded a room to do it, 3 if it loaded a room and then did not step. It stays if it is dead, fighting or still has an enemy,
    /// hurt, held, spoken to in the last WanderTalkPause seconds, or if the roll fails; otherwise it takes one ordinary exit it can use, in its
    /// range and inside its leash, never a hidden one, never back the way it came unless that is the only way, at random.
    /// </summary>
    public int WanderTurn(string range, bool mayLoad)
    {
        if (!FromRegister() || Dead || !Self.IsAlive || Environment() is not { } here) return 0;
        var register = PreviousObject()!;
        wanderKey = range ?? wanderKey;
        if (!register.Call<bool>("InRange", wanderKey, here.Name))
        {
            // Outside its range (the range was edited, a wizard moved it): it does not walk, and is put back, unseen, when nobody is here.
            if (!PlayerIn(here) && wanderHome != "" && register.Call<bool>("InRange", wanderKey, wanderHome) && FindObject(wanderHome) is { } home)
            {
                MoveObject(Self, home);
                StartWalk(wanderHome);
            }
            return 0;
        }
        if (QueryInCombat() || Enemies().Count > 0) return 0;
        if (Vitality < QueryMaxVitality()) return 0;
        if (QueryMovementBarred() > 0) return 0;
        if (TimeMs() - spokenAtMs < WanderTalkPause * 1000L) return 0;
        if (wanderPercent < 100 && Random(100) >= wanderPercent) return 0;
        var monster = Self.Call<bool>("IsMonster");
        var aggressive = Self.Call<bool>("QueryAggressive");
        var crowd = register.Call<int>("QueryCrowd", wanderKey);
        var choices = new List<(string Dir, string Path)>();
        foreach (var dir in here.Call<List<string>>("QueryUsableExits", Self) ?? new List<string>())
        {
            if (here.Call<bool>("QueryNoWanderExit", dir)) continue;
            var path = here.Call<string>("QueryExitPath", dir); // ordinary exits only: a hidden exit has no path here
            if (string.IsNullOrEmpty(path) || path == here.Name || !register.Call<bool>("InRange", wanderKey, path) || !MayWalkInto(path)) continue;
            if (MaxSteps > 0 && StepsTo(path) > MaxSteps) continue;
            var room = FindObject(path);
            if (room == null) { if (mayLoad) choices.Add((dir, path)); continue; }
            if (Suitable(room, monster, aggressive, crowd)) choices.Add((dir, path));
        }
        if (choices.Count > 1) choices.RemoveAll(c => c.Path == cameFrom);
        if (choices.Count == 0) return 0;
        var (direction, target) = choices[Random(choices.Count)];
        var loaded = false;
        var destination = FindObject(target);
        if (destination == null)
        {
            try { destination = LoadObject(target); loaded = true; }
            catch (MudRuntimeException) { return 0; }
            if (!Suitable(destination, monster, aggressive, crowd)) return 3;
        }
        cameFrom = here.Name;
        WalkThrough(here, direction, destination, WanderLeave, WanderArrive, true);
        var at = walk.IndexOf(target);
        if (at >= 0) walk.RemoveRange(at + 1, walk.Count - at - 1); else walk.Add(target);
        wanderSteps++;
        return loaded ? 2 : 1;
    }

    public override string Stat()
    {
        var text = base.Stat();
        if (wanderMax <= 0 && generatorPath == "") return text;
        string note;
        try { note = LoadObject(PopulationRegister).Call<string>("QueryCreatureNote", Self) ?? ""; }
        catch (MudRuntimeException) { note = ""; }
        return text + $"  Wander: range '{wanderKey}', {QueryStepsFromHome()} step(s) from home{(MaxSteps > 0 ? $" (leash {MaxSteps})" : "")}, {wanderSteps} step(s) taken{(generatorPath != "" ? ", generator " + generatorPath : "")}{(note != "" ? "; " + note : "")}\n";
    }
}
