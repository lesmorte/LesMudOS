/// <summary>
/// The standing ledger: what each faction of the world thinks of each character (docs/BUILDING.md, "Factions and standing"). One number for
/// each character and faction, kept by the character's name and apart from their save file, and the tiers, discoveries, repeats, donations
/// and titles that follow from it.
///
/// A faction is a file in /factions that inherits /std/faction; a world with no such directory has no factions and nothing here does anything.
/// The numbers (tiers, shares, limits) come from /factions/config, each with a default here, so a world changes only what it wants to.
///
/// Standing changes only through Adjust, AdjustOnly, Donate and the reports of the engine's own objects, all of which refuse sandbox code and
/// anything outside the trusted trees. Wizards gain and lose none. Anything may ask the questions.
/// </summary>
public class FactionLedger : MudObject
{
    private const string SaveFile = "/secure/factions";
    private const string Dir = "/factions";
    private const long Day = 86400;

    private static readonly string[] TrustedTrees = { "/std/", "/secure/", "/domains/", "/classes/", "/skills/", "/events/" };
    private static readonly string[] Names = { "Unknown", "Hostile", "Suspicious", "Neutral", "Friendly", "Trusted", "Honored", "Exalted", "Legendary" };
    private static readonly int[] DefaultFloors = { 0, -1000, -500, 0, 1000, 3000, 6000, 10000, 20000 };
    private const int Hostile = 1, Suspicious = 2, Neutral = 3, Friendly = 4, Trusted = 5, Honored = 6;

    /// <summary>Character to the points held with each faction they have dealt with. A faction that is not there is undiscovered, or known from the start and at 0.</summary>
    [Saved] private Dictionary<string, Dictionary<string, int>> standings = new();
    /// <summary>"name|r|faction|key" (repeats) and "name|d|faction" (donated points) to "start count": what was done in the day that began then.</summary>
    [Saved] private Dictionary<string, string> counters = new();
    /// <summary>Character to what has been paid for once and for all: quests ("quest-id") and the start ("*start").</summary>
    [Saved] private Dictionary<string, List<string>> paid = new();

    private bool persistent = true;
    private readonly HashSet<string> told = new();                 // wizards told, this session, that they win no standing
    private readonly Dictionary<string, long> struck = new();      // "name|creature" to when that blow was last counted

    public override void Create()
    {
        if (Self.IsClone) return;
        try { RestoreObject(SaveFile); }
        catch (MudRuntimeException) { persistent = false; }
        foreach (var old in counters.Where(c => Time() - CounterOf(c.Value).Start >= Day).Select(c => c.Key).ToList()) counters.Remove(old);
    }

    private void Save()
    {
        if (!persistent) return;
        try { SaveObject(SaveFile); }
        catch (MudRuntimeException) { persistent = false; }
    }

    public bool QueryPersistent() => persistent;

    // ---- The factions and the numbers ----

    private static bool ValidId(string? id) => id is { Length: > 0 and <= 40 } && id.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_');

    /// <summary>The faction with this id, or null: no such file, or one that does not compile.</summary>
    private ObjectRef? Find(string? id)
    {
        if (!ValidId(id)) return null;
        try { return LoadObject(Dir + "/" + id) is { } f && f.Call<string>("QueryId") == id ? f : null; }
        catch (MudRuntimeException) { return null; }
    }

    private List<string> Ids()
    {
        var found = new List<(int Order, string Id)>();
        foreach (var entry in GetDir(Dir) ?? new List<DirEntry>())
        {
            if (entry.IsDirectory || !entry.Name.EndsWith(".cs")) continue;
            var id = entry.Name.Substring(0, entry.Name.Length - 3);
            if (Find(id) is { } f) found.Add((f.Call<int>("QuerySortOrder"), id));
        }
        return found.OrderBy(f => f.Order).ThenBy(f => f.Id, StringComparer.Ordinal).Select(f => f.Id).ToList();
    }

    private ObjectRef? Config()
    {
        try { return LoadObject(Dir + "/config"); }
        catch (MudRuntimeException) { return null; }
    }

    private int Setting(string name, int otherwise) => Config()?.Call<int?>("Query" + name) ?? otherwise;

    private int Floor(int tier) => Setting("TierMin" + Names[tier], DefaultFloors[tier]);

    private static string Key(string? name) => (name ?? "").Trim().ToLowerInvariant();

    /// <summary>The faction's name in the middle of a sentence: "the Anvil Company".</summary>
    private static string Mid(ObjectRef faction)
    {
        var name = faction.Call<string>("QueryName") ?? "";
        return name.StartsWith("The ") ? "the " + name.Substring(4) : name;
    }

    /// <summary>The verb for a faction: "think" for one spoken of as many, "thinks" for one spoken of as one.</summary>
    private static string Verb(ObjectRef faction, string plural) => faction.Call<bool>("QueryPlural") ? plural : plural + "s";

    // ---- Questions ----

    private int TierOf(int points)
    {
        for (var tier = Names.Length - 1; tier > Hostile; tier--) if (points >= Floor(tier)) return tier;
        return Hostile;
    }

    /// <summary>Has this character met the faction (or did everyone start knowing it)?</summary>
    public bool Knows(string name, string faction)
        => Find(faction) is { } f && (f.Call<bool>("QueryStartsKnown") || (standings.TryGetValue(Key(name), out var held) && held.ContainsKey(faction)));

    /// <summary>The character's points with a faction; 0 if they have not met it.</summary>
    public int Points(string name, string faction) => standings.TryGetValue(Key(name), out var held) ? held.GetValueOrDefault(faction ?? "") : 0;

    /// <summary>The tier: 0 Unknown, 1 Hostile, 2 Suspicious, 3 Neutral, 4 Friendly, 5 Trusted, 6 Honored, 7 Exalted, 8 Legendary.</summary>
    public int Tier(string name, string faction) => Knows(name, faction) ? TierOf(Points(name, faction)) : 0;

    public string TierName(string name, string faction) => Names[Tier(name, faction)];

    private static int TierNumber(string? tier) => Array.FindIndex(Names, n => n.Equals((tier ?? "").Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Is this a tier's name ("trusted")? For checks of data.</summary>
    public bool IsTier(string tier) => TierNumber(tier) > 0;

    /// <summary>Does the character stand at this tier ("trusted") or better? A faction not met, not there, or a word that is no tier: no.</summary>
    public bool AtLeast(string name, string faction, string tier) => TierNumber(tier) is > 0 and var need && Tier(name, faction) >= need;

    /// <summary>"Trusted with the Anvil Company", or words that name nothing if the faction is hidden and this character has not met it.</summary>
    public string RequirementText(string name, string faction, string tier)
    {
        var need = TierNumber(tier);
        if (Find(faction) is not { } f || need < 1 || (f.Call<bool>("QueryHidden") && !Knows(name, faction))) return "known to those it was made for";
        return Names[need] + " with " + Mid(f);
    }

    /// <summary>"0|" or "1|" and the progress line for a requirement of standing: a number of points, or a tier's name. No points are told. "" for one that is not well made.</summary>
    public string RequirementState(string name, string faction, string need)
    {
        if (Find(faction) is not { } f) return "";
        var byPoints = int.TryParse(need, out var points);
        if (byPoints ? points < 0 : !IsTier(need)) return "";
        var met = Knows(name, faction) && (byPoints ? Points(name, faction) >= points : AtLeast(name, faction, need));
        if (f.Call<bool>("QueryHidden") && !Knows(name, faction)) return "0|The good opinion of people you have not met";
        return (met ? "1|" : "0|") + $"Standing with {Mid(f)}: " + (met ? "done" : byPoints ? "they do not think well enough of you yet" : $"{Names[TierNumber(need)]} (you are {TierName(name, faction)})");
    }

    /// <summary>What a shop of this faction adds to its prices for the character, in percent: below 0 is a discount.</summary>
    public int QueryTradePercent(string name, string faction) => Tier(name, faction) switch
    {
        Hostile or Suspicious => Setting("TradeSuspicious", 25),
        Friendly => Setting("TradeFriendly", -5),
        Trusted => Setting("TradeTrusted", -10),
        >= Honored => Setting("TradeHonored", -15),
        _ => 0,
    };

    /// <summary>Is the character Hostile to the faction, so that its shops will not serve them?</summary>
    public bool QueryShunned(string name, string faction) => Tier(name, faction) == Hostile;

    /// <summary>What one of the faction's people says first to this character; "" for nothing.</summary>
    public string RemarkLine(string name, string faction) => Find(faction)?.Call<string>("QueryRemark", Tier(name, faction)) ?? "";

    /// <summary>The factions this character may be told of, in the world's order.</summary>
    private List<ObjectRef> Known(string name) => Ids().Where(id => Knows(name, id)).Select(id => Find(id)!).ToList();

    /// <summary>
    /// What the `standing` command shows: every faction the character has met, with the tier as a word and no numbers; or, given the name of one of
    /// them, that one with its motto and where its people are found. A faction that is not known is answered as one that does not exist.
    /// </summary>
    public string StandingText(string name, string which)
    {
        var known = Known(name);
        which = Key(which);
        if (known.Count == 0) return "Nobody of consequence has formed a view of you.\n";
        if (which == "")
        {
            var text = new StringBuilder("What the powers of the land think of you:\n");
            foreach (var f in known) text.Append($"  {f.Call<string>("QueryName"),-30}{TierName(name, f.Call<string>("QueryId")!)}\n");
            return text.ToString();
        }
        if (which.StartsWith("the ")) which = which.Substring(4);
        var one = known.FirstOrDefault(f => f.Call<string>("QueryId") == which || Bare(f.Call<string>("QueryName")) == which || Bare(f.Call<string>("QueryShortName")) == which)
                  ?? (which.Length < 3 ? null : known.FirstOrDefault(f => Bare(f.Call<string>("QueryName")).Contains(which)));
        if (one == null) return "You know of nobody by that name.\n";
        var where = one.Call<string>("QueryWhereFound") ?? "";
        return $"{one.Call<string>("QueryName")}: {TierName(name, one.Call<string>("QueryId")!)}.\n\"{one.Call<string>("QueryMotto")}\"\n{(where == "" ? "" : where + "\n")}";
    }

    private static string Bare(string? name) { var n = Key(name); return n.StartsWith("the ") ? n.Substring(4) : n; }

    /// <summary>The exact number, as one of the faction's own people would say it: "The Company holds you at 3,240. Another 2,760 and you will be Honored among us."</summary>
    public string ExactText(string name, string faction, string among)
    {
        if (Find(faction) is not { } f || !Knows(name, faction)) return "";
        var points = Points(name, faction);
        var tier = TierOf(points);
        var next = tier + 1 < Names.Length ? $" Another {Num(Floor(tier + 1) - points)} and you will be {Names[tier + 1]} among {among}." : " There is no higher place to give.";
        return $"{Cap(f.Call<string>("QueryShortName") ?? "")} {Verb(f, "hold")} you at {Num(points)}: {Names[tier]}.{next}";
    }

    /// <summary>The exact number with every faction the character has met, the hidden ones left out: what a keeper of ledgers can say.</summary>
    public string LedgerText(string name)
        => string.Join(" ", Known(name).Where(f => !f.Call<bool>("QueryHidden")).Select(f =>
        {
            var points = Points(name, f.Call<string>("QueryId")!);
            return $"{Cap(f.Call<string>("QueryShortName") ?? "")}: {Num(points)}, {Names[TierOf(points)]}.";
        }));

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

    /// <summary>3,240: with the comma whatever language the machine speaks.</summary>
    private static string Num(int n)
    {
        var digits = Math.Abs((long)n).ToString();
        for (var at = digits.Length - 3; at > 0; at -= 3) digits = digits.Insert(at, ",");
        return (n < 0 ? "-" : "") + digits;
    }

    // ---- Who may report ----

    private static bool IsBody(ObjectRef? ob)
        => ob != null && ob.IsAlive && ob.IsClone && ob.Domain == "" && ob.ProgramPath == "/std/player" && !string.IsNullOrEmpty(ob.Call<string>("QueryName"));

    /// <summary>Why the caller may not change anything, or null. The caller is a real object of a trusted tree with no sandbox code behind it.</summary>
    private string? Refusal(ObjectRef? caller)
    {
        if (Self.IsClone) return "not the ledger";
        if (caller == null || caller.Domain != "" || RestrictedCaller() != null) return "sandbox code cannot change a standing";
        var path = caller.ProgramPath;
        return path.Contains("..") || path.Contains("//") || !TrustedTrees.Any(t => path.StartsWith(t, StringComparison.Ordinal)) ? path + " is not in a trusted tree" : null;
    }

    private bool Wizard(ObjectRef who)
    {
        var name = who.Call<string>("QueryName") ?? "";
        if (LoadObject("/secure/wizlist").Call<int>("QueryLevel", name) < 1) return false;
        if (told.Add(Key(name))) TellObject(who, "Wizards neither win nor lose standing.\n");
        return true;
    }

    // ---- Changes ----

    /// <summary>
    /// Change a character's standing with a faction. reason ends the line they read ("for clearing the road"), or is "". key names the source for
    /// the rule of repeats ("bounty.wolves"): the more often it is paid in a day, the less it is worth; "" is never diminished. A gain of
    /// SpilloverThreshold or more also moves the factions related to this one. Returns what happened: "ok +100 Friendly", "ignored: ..." or "refused: ...".
    /// </summary>
    public string Adjust(ObjectRef who, string faction, int amount, string reason, string key) => Report(PreviousObject(), who, faction, amount, reason, key, true);

    /// <summary>The same with no effect on any other faction, for a story that says so.</summary>
    public string AdjustOnly(ObjectRef who, string faction, int amount, string reason, string key) => Report(PreviousObject(), who, faction, amount, reason, key, false);

    private string Report(ObjectRef? caller, ObjectRef who, string faction, int amount, string reason, string key, bool spill)
    {
        if (Refusal(caller) is { } why) return "refused: " + why;
        if (!IsBody(who)) return "refused: not a player";
        if (Find(faction) is not { } f) return "refused: no faction '" + faction + "'";
        if (Wizard(who)) return "ignored: wizard";
        if (amount == 0) return "ignored: nothing";
        var name = Key(who.Call<string>("QueryName"));
        if (amount > 0 && !string.IsNullOrEmpty(key)) amount = Repeated(name, faction, key, amount);
        var moved = Change(who, name, f, amount, reason ?? "", spill, Floor(Hostile));
        Save();
        return $"ok {(moved < 0 ? "" : "+")}{moved} {TierName(name, faction)}";
    }

    private static (long Start, int Count) CounterOf(string text)
    {
        var parts = text.Split(' ');
        return parts.Length == 2 && long.TryParse(parts[0], out var start) && int.TryParse(parts[1], out var count) ? (start, count) : (0, 0);
    }

    /// <summary>The count under a key in the day that is running, and when that day began (now, if none is).</summary>
    private (long Start, int Count) Today(string key)
    {
        var now = Time();
        return counters.TryGetValue(key, out var text) && CounterOf(text) is var c && now - c.Start < Day ? c : (now, 0);
    }

    private int Repeated(string name, string faction, string key, int amount)
    {
        var counter = name + "|r|" + faction + "|" + key;
        var (start, count) = Today(counter);
        counters[counter] = start + " " + (count + 1);
        var full = Setting("RepeatFullCount", 3);
        var percent = count < full ? Setting("RepeatFullPercent", 100) : count < full + Setting("RepeatHalfCount", 3) ? Setting("RepeatHalfPercent", 50) : Setting("RepeatTailPercent", 10);
        return Math.Max(Setting("RepeatMinimum", 1), amount * percent / 100);
    }

    /// <summary>
    /// Move one standing, tell the character, and settle what follows from it: discovery, a tier crossed, titles, the Chronicle, and (with spill) the
    /// related factions. It never goes below floor, but one already below it stays where it is. Returns how far it moved.
    /// </summary>
    private int Change(ObjectRef who, string name, ObjectRef f, int amount, string reason, bool spill, int floor)
    {
        var id = f.Call<string>("QueryId")!;
        Meet(who, name, f);
        var before = Points(name, id);
        var after = (int)Math.Clamp((long)before + amount, Math.Min(floor, before), int.MaxValue);
        var moved = after - before;
        if (moved == 0) return 0;
        standings[name][id] = after;
        // A small change that came by way of another faction is not worth a line; a tier crossed always is.
        if (reason != "" || Math.Abs(moved) >= Setting("QuietBelow", 10))
            TellObject(who, $"{f.Call<string>("QueryName")} {Verb(f, "think")} {(moved > 0 ? "better" : "less")} of you{(reason == "" ? "" : " " + reason)}.\n");
        Crossed(who, name, f, TierOf(before), TierOf(after));
        if (spill && moved >= Setting("SpilloverThreshold", 50))
            foreach (var (other, percent) in f.Call<Dictionary<string, int>>("QueryRelations") ?? new())
                // Only those the character has met: a number that moves must not give away that somebody exists.
                if (other != id && Knows(name, other) && (int)((long)moved * percent / 100) is not 0 and var share)
                    Change(who, name, Find(other)!, share, "", false, Setting("SpilloverFloor", 0));
        return moved;
    }

    /// <summary>The character has met the faction: it has a place in their ledger from now on, and they are told if it is news.</summary>
    private bool Meet(ObjectRef who, string name, ObjectRef f)
    {
        var id = f.Call<string>("QueryId")!;
        if (!standings.TryGetValue(name, out var held)) standings[name] = held = new Dictionary<string, int>();
        if (!held.TryAdd(id, 0)) return false;
        if (!f.Call<bool>("QueryStartsKnown")) TellObject(who, $"You have learned of {Mid(f)}.\n");
        return true;
    }

    private void Crossed(ObjectRef who, string name, ObjectRef f, int before, int after)
    {
        if (before == after) return;
        TellObject(who, after > before ? $"{{yellow}}You are now {Names[after]} with {Mid(f)}.{{/}}\n"
            : $"{{yellow}}{f.Call<string>("QueryName")} now {Verb(f, "regard")} you as {Names[after]}.{{/}}\n");
        for (var tier = Honored; tier < Names.Length; tier++)
        {
            var title = f.Call<string>("QueryTitle" + Names[tier]) ?? "";
            if (tier > before && tier <= after)
            {
                if (title != "" && LoadObject("/secure/renown").Call<bool>("GrantTitle", name, title)) TellObject(who, $"You have earned the title {title}. ({{cmd}}titles{{/}} chooses the one you use.)\n");
                Chronicle(who, f, "faction." + Names[tier].ToLowerInvariant());
            }
            else if (tier <= before && tier > after && title != "" && LoadObject("/secure/renown").Call<bool>("RevokeTitle", name, title))
                TellObject(who, $"You may no longer call yourself {title}.\n");
        }
    }

    // History is best-effort, and a world may keep none of these three events.
    private void Chronicle(ObjectRef who, ObjectRef f, string eventId)
    {
        try
        {
            var events = LoadObject("/secure/events");
            if (events.Call<bool>("QueryDefined", eventId))
                events.Call<string>("Report", eventId, who, new List<ObjectRef> { who }, Environment(who), f.Call<string>("QueryId"), new Dictionary<string, string> { ["name"] = Mid(f) });
        }
        catch (MudRuntimeException) { }
    }

    /// <summary>The character learns that a faction exists: they have met one of its people, or read of it. True if it is news.</summary>
    public bool Discover(ObjectRef who, string faction)
    {
        if (Refusal(PreviousObject()) != null || !IsBody(who) || Find(faction) is not { } f || Knows(who.Call<string>("QueryName")!, faction) || Wizard(who)) return false;
        Meet(who, Key(who.Call<string>("QueryName")), f);
        Save();
        return true;
    }

    // ---- Donations ----

    /// <summary>
    /// A gift of gold to a faction, by the character's own command, through the one who takes it (the caller, in their room). GoldPerPoint gold is a
    /// point; the day's first DonationFullBand points come at that price, the next DonationHalfBand at twice it, and no more; and none above
    /// DonationCapPoints. Takes only the gold that buys something. Returns the gold taken, 0 if none could be, or -1 if refused.
    /// </summary>
    public int Donate(ObjectRef who, string faction, int gold)
    {
        var taker = PreviousObject();
        if (Refusal(taker) != null || !IsBody(who) || who != ThisPlayer() || Environment(who) == null || Environment(who) != Environment(taker!) || Find(faction) is not { } f || gold < 1 || Wizard(who)) return -1;
        var name = Key(who.Call<string>("QueryName"));
        var counter = name + "|d|" + faction;
        var (start, given) = Today(counter);
        int price = Math.Max(1, Setting("GoldPerPoint", 10)), full = Setting("DonationFullBand", 50), all = full + Setting("DonationHalfBand", 50);
        var room = Setting("DonationCapPoints", 2999) - Points(name, faction);
        int points = 0, cost = 0;
        while (points < room && given + points < all && cost + (given + points < full ? price : 2 * price) is var next && next <= gold) { cost = next; points++; }
        if (points == 0 || !who.Call<bool>("AddGold", -cost)) return 0;
        counters[counter] = start + " " + (given + points);
        Change(who, name, f, points, "for your gift", true, Floor(Hostile));
        Save();
        return cost;
    }

    /// <summary>What the next point of a gift costs this character today, or 0 if the faction can take no more from them.</summary>
    public int QueryDonationPrice(string name, string faction)
    {
        var given = Today(Key(name) + "|d|" + faction).Count;
        int price = Math.Max(1, Setting("GoldPerPoint", 10)), full = Setting("DonationFullBand", 50);
        return Points(name, faction) >= Setting("DonationCapPoints", 2999) || given >= full + Setting("DonationHalfBand", 50) ? 0 : given < full ? price : 2 * price;
    }

    // ---- Reports of the engine's own objects ----

    /// <summary>The calling character has chosen to attack this creature. A blow at a faction's own costs standing, once for a fight.</summary>
    public void Struck(ObjectRef victim)
    {
        var who = PreviousObject();
        if (Refusal(who) != null || !IsBody(who) || Member(victim) is not { } f || Wizard(who!)) return;
        var name = Key(who!.Call<string>("QueryName"));
        var fight = name + "|" + victim.Name;
        if (struck.TryGetValue(fight, out var when) && Time() - when < Setting("AttackMemory", 120)) return;
        if (struck.Count > 500) struck.Clear();
        struck[fight] = Time();
        Change(who, name, f, Setting("AttackPenalty", -100), "for raising a hand against one of their own", false, Floor(Hostile));
        Save();
    }

    /// <summary>The calling creature has died, and these characters shared in it: the standing its own faction takes from them, and its enemies give.</summary>
    public void Slain(List<ObjectRef> by)
    {
        var victim = PreviousObject();
        if (Refusal(victim) != null || !victim!.Call<bool>("IsCreature") || by == null) return;
        var own = Member(victim);
        var enemies = victim.Call<List<string>>("QueryFactionEnemies") ?? new List<string>();
        if (own == null && enemies.Count == 0) return;
        foreach (var who in by.Where(IsBody).Distinct().ToList())
        {
            if (Wizard(who)) continue;
            var name = Key(who.Call<string>("QueryName"));
            if (own != null)
            {
                // At least down to the top of Suspicious, whatever they were before.
                var fall = Math.Min(Setting("KillPenalty", -500), Floor(Neutral) - 1 - Points(name, own.Call<string>("QueryId")!));
                Change(who, name, own, fall, "for killing one of their own", false, Floor(Hostile));
            }
            foreach (var row in enemies)
            {
                var parts = row.Split('|');
                if (parts.Length != 3 || !int.TryParse(parts[1], out var amount) || amount < 1 || Find(parts[0]) is not { } f) continue;
                if (parts[2] != "") amount = Repeated(name, parts[0], parts[2], amount);
                // The hundredth wolf of the day is entered, and nobody makes a speech about it.
                Change(who, name, f, amount, amount < Setting("QuietBelow", 10) ? "" : "for ridding them of " + (victim.Call<string>("QueryLabel") ?? "an enemy"), true, Floor(Hostile));
            }
        }
        Save();
    }

    /// <summary>The faction a creature belongs to and would be missed by, or null.</summary>
    private ObjectRef? Member(ObjectRef? creature)
        => creature == null || !creature.IsAlive || creature.Domain != "" || creature.Call<bool>("QueryFactionOutcast") ? null : Find(creature.Call<string>("QueryFaction"));

    /// <summary>The calling character enters the game: a new one gets the standing their start gives, and one who finished quests before the world paid standing for them is paid.</summary>
    public void Enter()
    {
        var who = PreviousObject();
        if (Refusal(who) != null || !IsBody(who) || Config() is not { } config) return;
        var name = Key(who!.Call<string>("QueryName"));
        told.Remove(name);
        if (LoadObject("/secure/wizlist").Call<int>("QueryLevel", name) > 0) return;
        var start = config.Call<string>("QueryStartBumpFaction") ?? "";
        if (Setting("StartBumpAmount", 0) is var bump && bump != 0 && Find(start) is { } f && Pay(name, "*start")) Change(who, name, f, bump, "", false, Floor(Hostile));
        foreach (var quest in (config.Call<Dictionary<string, string>>("QueryQuestStanding") ?? new()).Keys)
            if (who.Call<int>("QueryQuest", quest) == 2) PayQuest(who, name, quest);
        Save();
    }

    /// <summary>The calling character's journal says that a quest is finished: what the world's config says it is worth, once, after the giver has finished speaking.</summary>
    public void QuestDone(string quest)
    {
        var who = PreviousObject();
        if (Refusal(who) != null || !IsBody(who) || Config()?.Call<Dictionary<string, string>>("QueryQuestStanding")?.ContainsKey(quest ?? "") != true) return;
        CallOut(() =>
        {
            if (!who!.IsAlive || Wizard(who)) return;
            PayQuest(who, Key(who.Call<string>("QueryName")), quest!);
            Save();
        }, 0);
    }

    /// <summary>Mark something as paid for this character. False if it was already.</summary>
    private bool Pay(string name, string what)
    {
        if (!paid.TryGetValue(name, out var list)) paid[name] = list = new List<string>();
        if (list.Contains(what)) return false;
        list.Add(what);
        return true;
    }

    // A quest's worth: "faction amount" or "faction amount only" (no spillover), several with ";" between them, then "|" and the reason.
    private void PayQuest(ObjectRef who, string name, string quest)
    {
        var row = Config()?.Call<Dictionary<string, string>>("QueryQuestStanding")?.GetValueOrDefault(quest) ?? "";
        if (row == "" || !Pay(name, quest)) return;
        var bar = row.IndexOf('|');
        var reason = bar < 0 ? "" : row.Substring(bar + 1).Trim();
        foreach (var award in (bar < 0 ? row : row.Substring(0, bar)).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var words = award.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length >= 2 && Find(words[0]) is { } f && int.TryParse(words[1], out var amount)) Change(who, name, f, amount, reason, words.Length < 3 || words[2] != "only", Floor(Hostile));
        }
    }
}
