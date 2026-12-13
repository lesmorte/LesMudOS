// @inherit /std/item

/// <summary>
/// The shared machinery of a table game for several people in one room (docs/BUILDING.md, "A card table"): seats and a waiting list,
/// onlookers, taking out someone who has been gone for a minute, a turn clock, the data a client draws the table from (sent once per change,
/// throttled under the engine's limit), the helpers for a domain's keepsakes and store, the reporting of a first, a small random generator
/// a test can fix, and a level 10 test hook. It holds no rule of any game: a game inherits it, says what its seats may do, and builds its
/// own client data.
///
///   GameName = "Pairs";                    the game's name in the table's lines and in every package ("game")
///   MaxSeats = 5;                          seats at the table; those who join while a hand is on wait for the next
///   TableWords = { "pairs" };              words that name this table after a shared verb ("join pairs") where two tables share a room
///   PanelTable = "Table"; ...              the package names (Table, Hand, Over, Gone by default): Game.&lt;Domain&gt;.&lt;Name&gt;
///   HouseKey = "the house";                optional: a seat that is no person (a house player); it is sent nothing and never taken out
///
/// The game overrides HandInPlay (true while a hand is being played: a join then waits), BuildTable (the public state for one person) and,
/// if it sends one, BuildHand (one seated player's own data); and, as it needs them, JoinRefusal, Joined, UnjoinRefusal, Unjoined, TakenOut
/// (someone gone for a minute while seated in a hand), ClockRanOut, GameHook and GameReset. It calls Changed() whenever the table changes,
/// Note() with each line worth showing as the table's last event, Over() once when a hand ends, StartClock()/StopClock() for its pace, and
/// SeatWaiting() when a new hand begins. Its own commands are added in its Init, after base.Init().
/// </summary>
public abstract class CardTable : Item
{
    // ---- what a game sets ----
    protected string GameName = "cards";
    protected int MaxSeats = 6;
    protected string[] TableWords = Array.Empty<string>();
    protected string HouseKey = "";
    protected string HouseName = "the house";
    protected string PanelTable = "Table", PanelHand = "Hand", PanelOver = "Over", PanelGone = "Gone";

    // ---- the seats ----
    /// <summary>The seated, in the order they joined (the order of play).</summary>
    protected readonly List<string> Seated = new();
    /// <summary>Those who joined while a hand was on: SeatWaiting() brings them in.</summary>
    protected readonly List<string> Waiting = new();
    /// <summary>Onlookers who typed `watch`: they get the table's public data, never a hand.</summary>
    protected readonly HashSet<string> Watchers = new();

    private readonly Dictionary<string, long> awaySince = new();
    private int watchTimer;
    private double graceSeconds = 60.0;
    private double clockScale = 1.0;

    // ---- the turn clock ----
    private int clockId;
    private bool clockOn;
    private long clockDueMs;

    // ---- the random numbers: a small generator of the table's own, so that a test can fix it ----
    private uint rngState;

    // ---- the client data ----
    private long panelGapMs = 300;               // at least this long between two sends
    private const int PanelWindowMs = 1000;
    private int panelBudget = 8;                 // packages to one person in the window; the engine's limit is ten, for all content together
    private int panelSeq;
    private bool panelDirty, flushPending;
    private long nextFlushAt;
    private readonly Dictionary<string, List<long>> sentAt = new();
    private readonly List<string> panelEvents = new();
    private string lastEvent = "";
    private readonly List<string[]> goneQueue = new();
    private Dictionary<string, object?>? overData;

    public override void Create()
    {
        base.Create();
        rngState = (uint)Random(int.MaxValue) | 1u;
        // A table numbers its packages from its own start, so that a client moving from one table to another never meets a number it has seen.
        panelSeq = (int)((long)Time() % 2_000_000) * 1000;
    }

    /// <summary>Every table answers yes: a table sharing a room with another leaves the other's shared verbs alone.</summary>
    public bool IsCardTable() => true;

    public override bool CanGet() => false;

    public override void Init()
    {
        base.Init();
        var who = ThisPlayer();
        if (who == null || !Interactive(who)) return;
        AddAction("join", CmdJoin);
        AddAction("unjoin", CmdUnjoin);
        AddAction("watch", CmdWatch);
        AddAction("unwatch", CmdUnwatch);
    }

    // =====================================================================
    // What a game overrides
    // =====================================================================

    /// <summary>True while a hand is being played: someone who joins then waits for the next one, and the seated cannot simply stand up.</summary>
    protected virtual bool HandInPlay() => false;

    /// <summary>The public state of the table for one person (key "" for no one) sitting as "player", "waiting" or "watching".</summary>
    protected abstract Dictionary<string, object?> BuildTable(string forKey, string seat);

    /// <summary>One seated player's own data, sent to that player only; null sends no hand package.</summary>
    protected virtual Dictionary<string, object?>? BuildHand(string key) => null;

    /// <summary>Why this person may not sit down (a sentence), or null.</summary>
    protected virtual string? JoinRefusal(ObjectRef who, string key) => null;

    /// <summary>After someone took a seat (waiting: for the next hand).</summary>
    protected virtual void Joined(ObjectRef who, string key, bool waiting) { }

    /// <summary>Why a seated player may not stand up now (a sentence), or null.</summary>
    protected virtual string? UnjoinRefusal(string key) => HandInPlay() ? "You must wait until this hand is finished." : null;

    /// <summary>After someone stood up of their own accord or was taken out.</summary>
    protected virtual void Unjoined(string key) { }

    /// <summary>A seated player gone for the grace time while a hand is on: the game takes their part out of the hand. The seat is freed after.</summary>
    protected virtual void TakenOut(string key) { }

    /// <summary>The turn clock has run out.</summary>
    protected virtual void ClockRanOut() { }

    /// <summary>The game's own test hooks (the caller is already checked); "unknown" for none.</summary>
    protected virtual string GameHook(string what, string arg) => "unknown";

    /// <summary>The test hook "reset": put the game's own state back as new (the seats are already cleared).</summary>
    protected virtual void GameReset() { }

    // =====================================================================
    // Small helpers
    // =====================================================================

    protected ObjectRef? Room() => Environment();

    /// <summary>To everyone in the room, and remembered as the table's last event.</summary>
    protected void TellAll(string text)
    {
        var room = Room();
        if (room != null) TellRoom(room, text);
        Note(text);
    }

    /// <summary>A person's key: the character's name in lower case.</summary>
    protected static string KeyOf(ObjectRef who) => (who.Call<string>("QueryName") ?? "").ToLowerInvariant();

    /// <summary>A seat as named in the middle of a sentence ("Amy", or the house's name).</summary>
    protected string Nm(string key) => HouseKey != "" && key == HouseKey ? HouseName : Cap(key);

    protected bool IsHouse(string key) => HouseKey != "" && key == HouseKey;

    /// <summary>The character of that key in the table's room, or null (the house has none).</summary>
    protected ObjectRef? Body(string key)
    {
        if (key == "" || IsHouse(key)) return null;
        var room = Room();
        foreach (var u in Users())
            if (u.IsAlive && KeyOf(u) == key && (room == null || Environment(u) == room)) return u;
        return null;
    }

    protected bool IsSeated(string key) => Seated.Contains(key) || Waiting.Contains(key);

    /// <summary>The people at the table, seated first, then waiting, without the house.</summary>
    protected List<string> People() => Seated.Concat(Waiting).Where(k => !IsHouse(k)).Distinct().ToList();

    /// <summary>A uniform number in [0, n) from the table's own generator (the test hook "seed" fixes it).</summary>
    protected int Next(int n)
    {
        if (n <= 1) return 0;
        rngState ^= rngState << 13;
        rngState ^= rngState >> 17;
        rngState ^= rngState << 5;
        return (int)(rngState % (uint)n);
    }

    protected void Shuffle<T>(List<T> items)
    {
        for (var i = items.Count - 1; i > 0; i--)
        {
            var j = Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }

    // =====================================================================
    // Shared verbs where two tables share a room
    // =====================================================================

    /// <summary>
    /// Whether this table answers a verb that another table in the room may also have (join, watch, scores...). A first word that names this
    /// table (TableWords) is taken off args and the table answers; a first word that names another table in the room leaves it to that one;
    /// otherwise the table answers if the person is at it (atThis) or no other table is in the room.
    /// </summary>
    protected bool Addressed(ref string args, bool atThis)
    {
        var text = args.Trim();
        var lower = text.ToLowerInvariant();
        foreach (var word in TableWords.OrderByDescending(w => w.Length))
        {
            if (lower == word) { args = ""; return true; }
            if (lower.StartsWith(word + " ", StringComparison.Ordinal)) { args = text.Substring(word.Length + 1).Trim(); return true; }
        }
        var room = Room();
        var others = room == null ? new List<ObjectRef>() : AllInventory(room).Where(o => o.IsAlive && o != Self && IsTable(o)).ToList();
        if (others.Count == 0) return true;
        var first = lower.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        if (first != "" && others.Any(o => o.Call<bool>("Id", first))) return false;
        return atThis;
    }

    /// <summary>
    /// The answer to a shared verb this table was addressed by but refuses: written, and the command taken, so that another table's handler of the
    /// same verb (tried next when a handler returns false) cannot act on it instead.
    /// </summary>
    protected bool Refuse(string message)
    {
        Write(message.EndsWith("\n") ? message : message + "\n");
        return true;
    }

    /// <summary>Another game's table: a card table, or anything that answers to "game".</summary>
    private static bool IsTable(ObjectRef ob) => ob.Call<bool>("IsCardTable") || ob.Call<bool>("Id", "game");

    // =====================================================================
    // join, unjoin, watch, unwatch
    // =====================================================================

    private bool CmdJoin(string args)
    {
        var who = ThisPlayer();
        if (who == null) return false;
        var key = KeyOf(who);
        if (!Addressed(ref args, IsSeated(key) || Watchers.Contains(key))) return false;
        if (IsSeated(key)) return Refuse("You are at the " + GameName + " table already.");
        if (Seated.Count(k => !IsHouse(k)) + Waiting.Count >= MaxSeats) return Refuse("Every seat at the " + GameName + " table is taken.");
        var refusal = JoinRefusal(who, key);
        if (refusal != null) return Refuse(refusal);
        var room = Room();
        var later = HandInPlay();
        if (later)
        {
            Waiting.Add(key);
            Write("You take a seat at the " + GameName + " table.  You will play from the next hand.\n");
            if (room != null) TellRoom(room, Nm(key) + " takes a seat at the " + GameName + " table, to play from the next hand.\n", who);
        }
        else
        {
            Seated.Add(key);
            Write("You take a seat at the " + GameName + " table.\n");
            if (room != null) TellRoom(room, Nm(key) + " takes a seat at the " + GameName + " table.\n", who);
        }
        Note(Nm(key) + " sits down.");
        Watchers.Remove(key);
        StartWatch();
        Joined(who, key, later);
        Changed();
        return true;
    }

    private bool CmdUnjoin(string args)
    {
        var who = ThisPlayer();
        if (who == null) return false;
        var key = KeyOf(who);
        if (!Addressed(ref args, IsSeated(key))) return false;
        var room = Room();
        if (Waiting.Remove(key))
        {
            Write("You give up your seat at the " + GameName + " table.\n");
            if (room != null) TellRoom(room, Nm(key) + " gives up a seat at the " + GameName + " table.\n", who);
            Unjoined(key);
            Left(key, "unjoined");
            return true;
        }
        if (!Seated.Contains(key)) return Refuse("You are not at the " + GameName + " table.");
        var refusal = UnjoinRefusal(key);
        if (refusal != null) return Refuse(refusal);
        Seated.Remove(key);
        Write("You leave the " + GameName + " table.\n");
        if (room != null) TellRoom(room, Nm(key) + " leaves the " + GameName + " table.\n", who);
        Note(Nm(key) + " leaves the table.");
        Unjoined(key);
        Left(key, "unjoined");
        return true;
    }

    private bool CmdWatch(string args)
    {
        var who = ThisPlayer();
        if (who == null) return false;
        var key = KeyOf(who);
        if (!Addressed(ref args, IsSeated(key) || Watchers.Contains(key))) return false;
        if (IsSeated(key)) return Refuse("You are at the " + GameName + " table already.");
        if (!Watchers.Add(key)) return Refuse("You are already watching.");
        Write("You watch the " + GameName + " table.\n");
        StartWatch();
        Changed();
        return true;
    }

    private bool CmdUnwatch(string args)
    {
        var who = ThisPlayer();
        if (who == null) return false;
        var key = KeyOf(who);
        if (!Addressed(ref args, Watchers.Contains(key))) return false;
        if (!Watchers.Remove(key)) return Refuse("You are not watching.");
        Write("You stop watching the " + GameName + " table.\n");
        Left(key, "unwatched");
        return true;
    }

    /// <summary>A new hand begins: those waiting take their seats, if they are still here; those gone lose their place.</summary>
    protected void SeatWaiting()
    {
        while (Waiting.Count > 0)
        {
            var next = Waiting[0];
            Waiting.RemoveAt(0);
            if (Body(next) == null) { TellAll(Nm(next) + " is not here, and loses the seat.\n"); Unjoined(next); Left(next, "removed"); }
            else Seated.Add(next);
        }
        Changed();
    }

    // =====================================================================
    // Someone who has gone: left the room, quit, or is link-dead
    // =====================================================================

    private void StartWatch()
    {
        if (watchTimer != 0) return;
        watchTimer = CallOut(Watch, Math.Clamp(graceSeconds / 4, 0.2, 5.0));
    }

    private bool Here(string key)
    {
        var body = Body(key);
        return body != null && !body.Call<bool>("QueryLinkDead");
    }

    private void Watch()
    {
        watchTimer = 0;
        var now = TimeMs();
        foreach (var p in People())
        {
            if (Here(p)) { awaySince.Remove(p); continue; }
            if (!awaySince.TryGetValue(p, out var since)) { awaySince[p] = now; continue; }
            if (now - since >= graceSeconds * 1000) Remove(p);
        }
        foreach (var w in Watchers.ToList())
            if (Body(w) == null) Watchers.Remove(w);     // an onlooker who has walked away needs nothing more
        if (People().Count > 0 || Watchers.Count > 0) StartWatch();
    }

    /// <summary>Taken out after the grace time: off the waiting list, out of a seat, and out of a hand in play (the game's TakenOut).</summary>
    private void Remove(string key)
    {
        awaySince.Remove(key);
        if (Waiting.Remove(key))
        {
            TellAll(Nm(key) + " has gone, and loses the seat at the " + GameName + " table.\n");
        }
        else if (Seated.Contains(key))
        {
            TellAll(Nm(key) + " has gone, and is taken out of the " + GameName + " game.\n");
            if (HandInPlay()) TakenOut(key);
            Seated.Remove(key);
        }
        else return;
        Unjoined(key);
        Left(key, "removed");
    }

    // =====================================================================
    // The turn clock
    // =====================================================================

    /// <summary>Start (or restart) the table's one clock: ClockRanOut() is called when it runs out. The test hook "clock" scales every delay.</summary>
    protected void StartClock(double seconds)
    {
        StopClock();
        var wait = Math.Max(0.01, seconds * clockScale);
        clockOn = true;
        clockDueMs = TimeMs() + (long)(wait * 1000);
        clockId = CallOut(ClockFired, wait);
    }

    protected void StopClock()
    {
        if (clockOn) RemoveCallOut(clockId);
        clockOn = false;
        clockDueMs = 0;
    }

    /// <summary>Whole seconds left on the clock (scaled back to the game's own seconds), 0 when it is not running.</summary>
    protected int ClockLeft()
    {
        if (!clockOn) return 0;
        var ms = Math.Max(0, clockDueMs - TimeMs());
        return (int)Math.Ceiling(ms / 1000.0 / clockScale);
    }

    protected bool ClockRunning() => clockOn;

    private void ClockFired()
    {
        clockOn = false;
        clockDueMs = 0;
        ClockRanOut();
    }

    // =====================================================================
    // Keepsakes, the domain's store, and the Chronicle
    // =====================================================================
    // A keepsake and the store belong to the domain of the program that calls: that is the game's own file, which inherits this one, so
    // a game under /domains/parlour/ uses "parlour.*" keys and the parlour store (docs/BUILDING.md, "Keeping data").

    protected string ReadKeepsake(ObjectRef body, string key) => body.Call<string?>("QueryKeepsake", key) ?? "";

    protected bool WriteKeepsake(ObjectRef body, string key, string value) => body.Call<bool>("SetKeepsake", key, value);

    /// <summary>A keepsake read as n numbers separated by colons; zeros for one that is missing or of another shape.</summary>
    protected int[] ReadInts(ObjectRef body, string key, int n) => ParseInts(ReadKeepsake(body, key), n);

    protected bool WriteInts(ObjectRef body, string key, int[] values) => WriteKeepsake(body, key, string.Join(":", values));

    protected static int[] ParseInts(string? text, int n)
    {
        var t = new int[n];
        var parts = (text ?? "").Split(':');
        if (parts.Length == n) for (var i = 0; i < n; i++) int.TryParse(parts[i], out t[i]);
        return t;
    }

    protected string ReadStore(string key) => LoadObject("/secure/domaindata").Call<string?>("Query", key) ?? "";

    protected bool WriteStore(string key, string value) => LoadObject("/secure/domaindata").Call<bool>("Set", key, value);

    /// <summary>Report an event of the catalogue for one person at the table (a wizard makes no history: the service says so and records nothing).</summary>
    protected string ReportEvent(string key, string eventId, string subject)
    {
        var body = Body(key);
        var room = Room();
        if (body == null || room == null) return "";
        try { return LoadObject("/secure/events").Call<string>("Report", eventId, body, new List<ObjectRef> { body }, room, subject, new Dictionary<string, string>()) ?? ""; }
        catch (MudRuntimeException) { return ""; }
    }

    // =====================================================================
    // The test hook
    // =====================================================================

    /// <summary>
    /// For the tests only: a level 10 wizard's command (ThisPlayer() a level 10 wizard, no sandbox code on the stack).
    ///   seed N (the generator), grace MS (the time someone may be gone), clock PERCENT (every delay of the clock and of the watch, scaled),
    ///   panel GAP BUDGET (the client-data rate), seats (seated|waiting|watching), away NAME (seconds marked gone), clockleft, reset; anything else
    ///   is the game's own (GameHook).
    /// </summary>
    public string TestHook(string what, string arg)
    {
        if (!MayTest()) return "refused";
        switch (what)
        {
            case "seed": rngState = (uint)int.Parse(arg) | 1u; return "ok";
            case "grace":
                graceSeconds = int.Parse(arg) / 1000.0;
                if (watchTimer != 0) { RemoveCallOut(watchTimer); watchTimer = 0; StartWatch(); }
                return "ok";
            case "clock":
            {
                // a running clock keeps the game's own seconds left, at the new scale
                var left = clockOn ? Math.Max(0, clockDueMs - TimeMs()) / 1000.0 / clockScale : -1;
                clockScale = Math.Max(0.001, int.Parse(arg) / 100.0);
                if (left >= 0) StartClock(left);
                return "ok";
            }
            case "panel": { var w = arg.Split(' '); panelGapMs = int.Parse(w[0]); panelBudget = int.Parse(w[1]); return "ok"; }
            case "seats": return string.Join(",", Seated) + "|" + string.Join(",", Waiting) + "|" + string.Join(",", Watchers.OrderBy(x => x, StringComparer.Ordinal));
            case "clockleft": return ClockLeft().ToString();
            case "reset":
                foreach (var k in People().Concat(Watchers).Distinct().ToList()) Left(k, "closed");
                StopClock();
                Seated.Clear(); Waiting.Clear(); Watchers.Clear(); awaySince.Clear();
                overData = null; panelEvents.Clear(); lastEvent = "";
                panelGapMs = 300; panelBudget = 8; graceSeconds = 60.0; clockScale = 1.0;
                GameReset();
                Changed();
                return "ok";
        }
        return GameHook(what, arg);
    }

    private bool MayTest()
    {
        var caller = PreviousObject();
        var actor = ThisPlayer();
        if (caller == null || caller.Domain != "" || RestrictedCaller() != null || actor == null || !Interactive(actor)) return false;
        return LoadObject("/secure/wizlist").Call<int>("QueryLevel", actor.Call<string>("QueryName") ?? "") >= 10;
    }

    // =====================================================================
    // The client data (docs/BUILDING.md, "A card table")
    // =====================================================================
    //
    // Nothing here changes what the text game says or does. Whenever the table changes the game calls Changed(); the sending is done once, a
    // moment later, by Flush(): one table package to everyone who has asked for it (the seated, those waiting, and onlookers), one hand package
    // to each seated player (built from that player's own key and checked against the body it goes to just before it is sent), an over package
    // once when a hand ends, and a gone package to someone who is no longer at the table but still in the room. The engine allows ten content
    // packages a second to one player from all content together and drops the rest without a word: Flush() keeps at least panelGapMs between
    // its sends and, counting what it has sent each person in the last second, waits rather than pass panelBudget (then the whole current state
    // is sent: nothing is dropped and nothing is queued as a stream).

    /// <summary>Remember a line of what has just happened, as plain text, for the "event" of the next table package.</summary>
    protected void Note(string text)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = Plain(raw).Trim();
            if (line == "" || !NoteWorthy(line)) continue;
            panelEvents.Add(line);
            if (panelEvents.Count > 6) panelEvents.RemoveAt(0);
        }
    }

    /// <summary>Whether a line belongs in the table's last event; a game leaves out the lines that only say whose move it is.</summary>
    protected virtual bool NoteWorthy(string line) => true;

    /// <summary>The table's last event as the packages carry it.</summary>
    protected string LastEvent() => lastEvent;

    /// <summary>The table has changed: send the new state, once, shortly.</summary>
    protected void Changed()
    {
        panelDirty = true;
        ScheduleFlush(0.05);
    }

    /// <summary>A hand has ended: this goes out once, before the table, to everyone who gets the table; its line becomes the last event.</summary>
    protected void Over(Dictionary<string, object?> data, string line)
    {
        overData = data;
        overLine = line;
        Changed();
    }

    private string overLine = "";

    /// <summary>Someone is no longer at the table (or no longer watching) but may still be in the room: tell their client.</summary>
    protected void Left(string key, string reason)
    {
        if (IsHouse(key)) return;
        goneQueue.Add(new[] { key, reason });
        Changed();
    }

    /// <summary>Text without colour tags ({red}, {/}).</summary>
    protected static string Plain(string text)
    {
        var sb = new StringBuilder();
        var i = 0;
        while (i < text.Length)
        {
            if (text[i] == '{')
            {
                var close = text.IndexOf('}', i);
                if (close > i && close - i <= 12 && text.Substring(i + 1, close - i - 1).All(c => char.IsAsciiLetter(c) || c == '/')) { i = close + 1; continue; }
            }
            sb.Append(text[i]);
            i++;
        }
        return sb.ToString();
    }

    private void ScheduleFlush(double seconds)
    {
        if (flushPending) return;
        var wait = Math.Max(seconds, (nextFlushAt - TimeMs()) / 1000.0);
        flushPending = true;
        CallOut(Flush, wait);
    }

    private void SendPanel(ObjectRef to, string name, Dictionary<string, object?> data)
    {
        data["game"] = GameName;
        data["seq"] = ++panelSeq;
        LoadObject("/secure/gmcp").Call<bool>("Content", to, name, data);
    }

    private int PanelCount(string key, long now)
    {
        if (!sentAt.TryGetValue(key, out var times)) return 0;
        times.RemoveAll(t => t <= now - PanelWindowMs);
        return times.Count;
    }

    private void Sent(string key, long now)
    {
        if (!sentAt.TryGetValue(key, out var times)) sentAt[key] = times = new List<long>();
        times.Add(now);
        if (sentAt.Count > 64) foreach (var old in sentAt.Keys.Where(k => sentAt[k].Count == 0).ToList()) sentAt.Remove(old);
    }

    private void Flush()
    {
        flushPending = false;
        if (!panelDirty && goneQueue.Count == 0 && overData == null) return;
        var targets = new List<string[]>();     // { key, seat }
        var bodies = new List<ObjectRef>();
        foreach (var key in People())
        {
            var body = Body(key);
            if (body == null) continue;
            targets.Add(new[] { key, Seated.Contains(key) ? "player" : "waiting" });
            bodies.Add(body);
        }
        foreach (var key in Watchers.OrderBy(x => x, StringComparer.Ordinal))
        {
            var body = Body(key);
            if (body == null || IsSeated(key)) continue;
            targets.Add(new[] { key, "watching" });
            bodies.Add(body);
        }
        var goneTo = new List<string[]>();
        var goneBodies = new List<ObjectRef>();
        foreach (var g in goneQueue)
        {
            if (targets.Any(t => t[0] == g[0]) || goneTo.Any(t => t[0] == g[0])) continue;
            var body = Body(g[0]);
            if (body == null) continue;
            goneTo.Add(g);
            goneBodies.Add(body);
        }
        // the rate: wait rather than pass the budget of any one of them
        var now = TimeMs();
        long defer = 0;
        for (var i = 0; i < targets.Count; i++)
        {
            var need = 1 + (overData != null ? 1 : 0) + (targets[i][1] == "player" ? 1 : 0);
            if (PanelCount(targets[i][0], now) + need > panelBudget) defer = Math.Max(defer, sentAt[targets[i][0]][0] + PanelWindowMs - now + 20);
        }
        for (var i = 0; i < goneTo.Count; i++)
            if (PanelCount(goneTo[i][0], now) + 1 > panelBudget) defer = Math.Max(defer, sentAt[goneTo[i][0]][0] + PanelWindowMs - now + 20);
        if (defer > 0) { ScheduleFlush(defer / 1000.0); return; }

        if (overData != null) { lastEvent = overLine; panelEvents.Clear(); }
        else if (panelEvents.Count > 0)
        {
            lastEvent = string.Join("  ", panelEvents.Skip(Math.Max(0, panelEvents.Count - 2)));
            panelEvents.Clear();
        }
        panelDirty = false;
        var over = overData;
        overData = null;
        goneQueue.Clear();
        for (var i = 0; i < goneTo.Count; i++)
        {
            Sent(goneTo[i][0], now);
            SendPanel(goneBodies[i], PanelGone, new Dictionary<string, object?> { ["reason"] = goneTo[i][1] });
        }
        for (var i = 0; i < targets.Count; i++)
        {
            var key = targets[i][0];
            var body = bodies[i];
            if (over != null)
            {
                Sent(key, now);
                SendPanel(body, PanelOver, new Dictionary<string, object?>(over));
            }
            var table = BuildTable(key, targets[i][1]);
            table.TryAdd("you", key);
            table.TryAdd("seat", targets[i][1]);
            table["event"] = lastEvent;
            Sent(key, now);
            SendPanel(body, PanelTable, table);
            // A hand goes only to the player whose it is: built from that player's own key, and the body it goes to must be that same player.
            if (targets[i][1] == "player" && KeyOf(body) == key && BuildHand(key) is { } hand)
            {
                hand.TryAdd("you", key);
                Sent(key, now);
                SendPanel(body, PanelHand, hand);
            }
        }
        nextFlushAt = TimeMs() + panelGapMs;
    }
}
