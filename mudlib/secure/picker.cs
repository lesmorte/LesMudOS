/// <summary>
/// The picker: one numbered list for every choice the game offers a player (docs/BUILDING.md, "Offering a choice"). The shop's browse and a
/// trainer's ranks use it; so can anything else that asks a player to pick one of a few things.
///
/// What a player sees: a title, the options numbered from 1 with one line each, and how to answer. While a list is open for a player exactly
/// three things are taken by it: a bare number in range, "help N" and "cancel". Every other command runs as it always does and leaves the list
/// open. A list closes when an option is taken, on cancel, after PickerIdle seconds with no answer to it, when its player quits or loses the
/// link, and (if it was opened with a room) when the player leaves that room. One list is open per player; opening another closes the first.
/// An option that needs confirming is taken only when its number is typed a second time.
///
/// "choices" lists what a character has waiting and opens the first. A waiting choice is registered by trusted code with a function the
/// picker calls later to open its list again; it survives its list being closed or replaced, and is held in memory only (the code that
/// registers it registers it again at login).
///
/// Rules, all enforced here:
///  - Only the player body itself may ask for a number, help, cancel or choices to be handled (the verbs are bound in /std/player), and only
///    about itself.
///  - Only trusted code (a program outside every wizard's sandbox, in the engine's or a game's trees) may open a list on a player, or register
///    a waiting choice. A wizard's own object may do so only on that wizard, in their own workshop. A creature or an NPC is never offered a list.
///  - What is run when an option is taken is a public function of the object that opened the list, never of another object, so that no list can
///    be made to call into something its opener does not own. That function must check that the picker is calling it.
///  - Lists go to the client as Client.Choice (and Client.Choice.Close), as plain data; nothing a player types is sent.
/// Blueprint only. Nothing here is saved.
/// </summary>
public class PickerDaemon : MudObject
{
    /// <summary>Seconds a list stays open with no answer to it (a number, help N or a change of mind) before it closes by itself.</summary>
    public const int PickerIdle = 120;

    /// <summary>The most options in one list. The verbs 0 to 99 are the ones a player's body binds.</summary>
    public const int MaxOptions = 40;

    private const int MaxWaiting = 20;
    private const int MaxVerb = 99;
    private static readonly string[] Trees = { "/std/", "/secure/", "/domains/", "/classes/", "/skills/", "/events/" };
    private const string PlayerProgram = "/std/player";
    private const string Gmcp = "/secure/gmcp";

    private sealed class Option
    {
        public string Id = "", Label = "", Line = "", Help = "", Cost = "", Detail = "";
        public bool Confirm;
    }

    private sealed class Listing
    {
        public int Seq;
        public ObjectRef Opener = null!;
        public string Function = "";
        public string Title = "";
        public List<Option> Options = new();
        public ObjectRef? Room;
        public string ClosedLine = "";
        public long LastAt;
        public int Pending; // the number typed once that needs typing again, 0 for none
    }

    private sealed class Waiting
    {
        public string Id = "";
        public ObjectRef Provider = null!;
        public string Function = "";
    }

    private readonly Dictionary<ObjectRef, Listing> open = new();
    private readonly Dictionary<ObjectRef, List<Waiting>> waiting = new();
    private int sequence;
    private int idleSeconds = PickerIdle;
    private bool sweeping;

    // ------------------------------------------------------------------
    // Who may ask
    // ------------------------------------------------------------------

    /// <summary>A real player body: never a creature, an NPC or a sandbox copy of /std/player (docs/SANDBOX.md).</summary>
    private bool IsBody(ObjectRef? player)
        => player != null && player.IsAlive && player.IsClone && player.ProgramPath == PlayerProgram && player.Domain == "" && Interactive(player);

    /// <summary>The call comes from the player's own body about that same player, with no sandbox code anywhere on the stack.</summary>
    private bool FromBody(ObjectRef player)
    {
        var caller = PreviousObject();
        return !Self.IsClone && caller != null && caller == player && IsBody(player) && RestrictedCaller() == null;
    }

    /// <summary>May this caller offer this player things: trusted code anyone, a wizard's own object only that wizard in their own workshop.</summary>
    private bool MayOffer(ObjectRef caller, ObjectRef player)
    {
        if (Self.IsClone || caller == null || !caller.IsAlive || !IsBody(player)) return false;
        if (caller.Domain == "")
            return RestrictedCaller() == null && Trees.Any(t => caller.ProgramPath.StartsWith(t, StringComparison.Ordinal));
        var domain = caller.Domain;
        if (RestrictedCaller()?.Domain != domain || !domain.StartsWith("wiz:", StringComparison.Ordinal)) return false;
        return (player.Call<string>("QueryName") ?? "").ToLowerInvariant() == domain.Substring(4) && player.Call<bool>("QueryInWorkshop")
               && Environment(player)?.Domain == domain && player.Call<int>("QueryWizLevel") >= 1;
    }

    private bool MayTest()
    {
        var who = ThisPlayer();
        var caller = PreviousObject();
        return !Self.IsClone && caller != null && caller.Domain == "" && Trees.Any(t => caller.ProgramPath.StartsWith(t, StringComparison.Ordinal))
               && RestrictedCaller() == null && who != null && who.Call<int>("QueryWizLevel") >= 10;
    }

    /// <summary>For tests: how many seconds a list may stay unanswered (1 to PickerIdle; 0 puts it back). Only trusted code acting for a wizard of level 10 may.</summary>
    public bool SetTestIdle(int seconds)
    {
        if (!MayTest() || seconds < 0 || seconds > PickerIdle) return false;
        idleSeconds = seconds == 0 ? PickerIdle : seconds;
        return true;
    }

    // ------------------------------------------------------------------
    // Building and opening a list
    // ------------------------------------------------------------------

    private static string Cut(string? text, int length) => text == null ? "" : text.Length <= length ? text : text.Substring(0, length);

    /// <summary>Make one option for a list: its id (what is passed back when it is taken), its label, one line about it, the longer text of "help N" (or ""), whether it needs confirming, and what it costs in words (or "").</summary>
    public Dictionary<string, object?> MakeOption(string id, string label, string line, string help, bool confirms, string cost)
        => new() { ["id"] = id ?? "", ["label"] = label ?? "", ["line"] = line ?? "", ["help"] = help ?? "", ["confirm"] = confirms, ["cost"] = cost ?? "" };

    private static string Str(Dictionary<string, object?> map, string key) => map.TryGetValue(key, out var v) && v is string s ? s : "";

    /// <summary>
    /// Offer a player a choice. options are made with MakeOption (a map may also carry "detail": more lines shown under the option in the list,
    /// each indented). function is a public function of the calling object, run as function(player, optionId) when an option is taken: it returns
    /// true when the choice was made (the list closes) and false when it was refused (the list stays open, nothing pending). room, if given, must
    /// be the room the player stands in: the list closes when they leave it. closedLine is said when the list closes unanswered (after the idle
    /// time or on leaving the room). Returns false, showing nothing, when refused: the caller is not trusted, the player is not a player in play,
    /// there are no options or more than MaxOptions, or the room is not the player's.
    /// </summary>
    public bool Open(ObjectRef player, string title, List<Dictionary<string, object?>> options, string function, ObjectRef? room, string closedLine)
    {
        var caller = PreviousObject();
        if (caller == null || !MayOffer(caller, player)) return false;
        if (options == null || options.Count == 0 || options.Count > MaxOptions || string.IsNullOrEmpty(function) || function.Length > 40) return false;
        if (room != null && (!room.IsAlive || Environment(player) != room)) return false;
        var list = new Listing { Opener = caller, Function = function, Title = Cut(title, 160), Room = room, ClosedLine = Cut(closedLine, 200), LastAt = TimeMs() };
        var ids = new HashSet<string>();
        foreach (var map in options)
        {
            if (map == null) return false;
            var id = Cut(Str(map, "id"), 60);
            if (id == "") id = (list.Options.Count + 1).ToString();
            if (!ids.Add(id)) return false;
            list.Options.Add(new Option
            {
                Id = id, Label = Cut(Str(map, "label"), 80), Line = Cut(Str(map, "line"), 300), Help = Cut(Str(map, "help"), 2000),
                Cost = Cut(Str(map, "cost"), 200), Detail = Cut(Str(map, "detail"), 2000), Confirm = map.TryGetValue("confirm", out var c) && c is true,
            });
        }
        Close(player, "replaced");
        list.Seq = ++sequence;
        open[player] = list;
        TellObject(player, Render(list));
        SendOpen(player, list);
        StartSweep();
        return true;
    }

    private static string Plain(string text)
    {
        var result = new System.Text.StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '{' && i + 1 < text.Length && text[i + 1] == '{') { result.Append('{'); i++; continue; }
            if (text[i] == '{')
            {
                var end = text.IndexOf('}', i + 1, Math.Min(14, text.Length - i - 1));
                if (end > 0 && text.Substring(i + 1, end - i - 1).All(ch => char.IsAsciiLetter(ch) || ch == '/' || ch == ' ' || ch == '_')) { i = end; continue; }
            }
            result.Append(text[i]);
        }
        return result.ToString();
    }

    private static string Render(Listing list)
    {
        var count = list.Options.Count;
        var width = Math.Min(32, list.Options.Max(o => Plain(o.Label).Length));
        var numbers = count.ToString().Length;
        var text = new System.Text.StringBuilder();
        text.Append(list.Title.EndsWith(':') ? list.Title : list.Title + " Choose one:").Append('\n');
        for (var i = 0; i < count; i++)
        {
            var o = list.Options[i];
            var label = o.Label;
            var pad = new string(' ', Math.Max(2, width + 2 - Plain(label).Length));
            text.Append($"  {(i + 1).ToString().PadLeft(numbers)}. {label}{(o.Line == "" ? "" : pad + o.Line)}\n");
            foreach (var extra in o.Detail.Split('\n', StringSplitOptions.RemoveEmptyEntries)) text.Append("      ").Append(extra).Append('\n');
        }
        text.Append(count == 1 ? "Type {cmd}1{/} to choose it, or {cmd}help 1{/} to read more. {cmd}cancel{/} closes this.\n"
            : count == 2 ? "Type a number to choose, or {cmd}help 1{/} or {cmd}help 2{/} to read more. {cmd}cancel{/} closes this.\n"
            : "Type a number to choose, or {cmd}help N{/} to read more about one. {cmd}cancel{/} closes this.\n");
        return text.ToString();
    }

    // ------------------------------------------------------------------
    // Client data
    // ------------------------------------------------------------------

    private void SendOpen(ObjectRef player, Listing list)
    {
        if (!GmcpActive(player)) return;
        var options = new List<object?>();
        for (var i = 0; i < list.Options.Count; i++)
        {
            var o = list.Options[i];
            options.Add(new Dictionary<string, object?>
            {
                ["n"] = i + 1, ["label"] = Cut(Plain(o.Label), 80), ["line"] = Cut(Plain(o.Line), 300), ["confirm"] = o.Confirm, ["help"] = o.Help != "",
            });
        }
        try
        {
            GmcpSend(player, "Client.Choice", new Dictionary<string, object?> { ["id"] = list.Seq, ["title"] = Cut(Plain(list.Title), 160), ["options"] = options });
        }
        catch (MudRuntimeException) { }
    }

    private void SendClose(ObjectRef player, Listing list, string reason)
    {
        if (!GmcpActive(player)) return;
        try { GmcpSend(player, "Client.Choice.Close", new Dictionary<string, object?> { ["id"] = list.Seq, ["reason"] = reason }); }
        catch (MudRuntimeException) { }
    }

    /// <summary>Close a player's list, telling the client why ("taken", "cancelled", "idle", "left", "replaced"). True if there was one.</summary>
    private bool Close(ObjectRef player, string reason)
    {
        if (!open.Remove(player, out var list)) return false;
        SendClose(player, list, reason);
        return true;
    }

    // ------------------------------------------------------------------
    // The player's three words
    // ------------------------------------------------------------------

    /// <summary>The list this player has open, or null; a list whose player is gone, or has left its room, is closed here.</summary>
    private Listing? Current(ObjectRef player)
    {
        if (!open.TryGetValue(player, out var list)) return null;
        if (!IsBody(player) || !list.Opener.IsAlive) { open.Remove(player); return null; }
        if (list.Room != null && (!list.Room.IsAlive || Environment(player) != list.Room)) { Close(player, "left"); return null; }
        return list;
    }

    /// <summary>A bare number was typed. True if a list took it (in range, or out of range and said so); false if none is open, and the line is then what it was.</summary>
    public bool Number(ObjectRef player, int n)
    {
        if (!FromBody(player) || Current(player) is not { } list) return false;
        list.LastAt = TimeMs();
        if (n < 1 || n > list.Options.Count)
        {
            TellObject(player, $"There is no option {n}. Choose a number from 1 to {list.Options.Count}, or {{cmd}}cancel{{/}}.\n");
            return true;
        }
        var option = list.Options[n - 1];
        if (option.Confirm && list.Pending != n)
        {
            list.Pending = n;
            var cost = option.Cost.Trim();
            if (cost != "" && !cost.EndsWith('.') && !cost.EndsWith('!')) cost += ".";
            TellObject(player, $"You have chosen {option.Label}. {(cost == "" ? "" : cost + " ")}Type {{cmd}}{n}{{/}} again to confirm, or another number to change your mind.\n");
            return true;
        }
        list.Pending = 0;
        Take(player, list, option);
        return true;
    }

    private void Take(ObjectRef player, Listing list, Option option)
    {
        // Closed before the function runs, so that it may open another list; put back if it refuses and nothing else was opened.
        open.Remove(player);
        object? answer;
        try
        {
            if (!list.Opener.IsAlive) { SendClose(player, list, "taken"); return; }
            answer = list.Opener.Call(list.Function, player, option.Id);
        }
        catch (MudRuntimeException)
        {
            SendClose(player, list, "taken");
            TellObject(player, "That did not work.\n");
            return;
        }
        if (answer is false && !open.ContainsKey(player) && IsBody(player) && (list.Room == null || Environment(player) == list.Room))
        {
            list.LastAt = TimeMs();
            open[player] = list;
            return;
        }
        SendClose(player, list, "taken");
    }

    /// <summary>"help N" was typed. True if a list is open and N is a number (the option's help, or its line, or a word that there is none); false otherwise: help then runs as it always has.</summary>
    public bool Help(ObjectRef player, string args)
    {
        if (!FromBody(player)) return false;
        var word = (args ?? "").Trim();
        if (word.Length == 0 || word.Length > 4 || !word.All(char.IsAsciiDigit) || Current(player) is not { } list) return false;
        list.LastAt = TimeMs();
        var n = int.Parse(word);
        if (n < 1 || n > list.Options.Count)
        {
            TellObject(player, $"There is no option {n}. Choose a number from 1 to {list.Options.Count}, or {{cmd}}cancel{{/}}.\n");
            return true;
        }
        var o = list.Options[n - 1];
        TellObject(player, $"{n}. {o.Label}\n{(o.Help != "" ? o.Help : o.Line != "" ? o.Line : "There is nothing more to say about it.")}\n");
        return true;
    }

    /// <summary>"cancel" was typed. True if a list was open and is now closed.</summary>
    public bool Cancel(ObjectRef player)
    {
        if (!FromBody(player) || Current(player) == null) return false;
        Close(player, "cancelled");
        TellObject(player, "You close the list.\n");
        return true;
    }

    /// <summary>Is a list open for this player? (For the code that opened it and for tests.)</summary>
    public bool QueryOpen(ObjectRef player) => player != null && open.ContainsKey(player) && Current(player) != null;

    /// <summary>The title line of the list open for this player, or "".</summary>
    public string QueryOpenTitle(ObjectRef player) => player != null && Current(player) is { } list ? list.Title : "";

    // ------------------------------------------------------------------
    // Waiting choices
    // ------------------------------------------------------------------

    /// <summary>
    /// Register a choice this character has waiting, under an id of the caller's own. function is a public function of the calling object, run as
    /// function(player, id) when "choices" asks for it: it opens the list again (Open) and returns true, or returns false when the choice is no longer
    /// waiting, which forgets it. Registering the same id again replaces it. Only trusted code (see Open) may.
    /// </summary>
    public bool Register(ObjectRef player, string id, string function)
    {
        var caller = PreviousObject();
        if (caller == null || !MayOffer(caller, player) || string.IsNullOrEmpty(id) || id.Length > 60 || string.IsNullOrEmpty(function) || function.Length > 40) return false;
        if (!waiting.TryGetValue(player, out var list)) waiting[player] = list = new List<Waiting>();
        list.RemoveAll(w => w.Provider == caller && w.Id == id);
        if (list.Count >= MaxWaiting) return false;
        list.Add(new Waiting { Id = id, Provider = caller, Function = function });
        return true;
    }

    /// <summary>Take a waiting choice back (it was made some other way). Only the object that registered it may. True if there was one.</summary>
    public bool Unregister(ObjectRef player, string id)
    {
        var caller = PreviousObject();
        return caller != null && player != null && waiting.TryGetValue(player, out var list) && list.RemoveAll(w => w.Provider == caller && w.Id == id) > 0;
    }

    /// <summary>How many choices this character has waiting.</summary>
    public int QueryWaiting(ObjectRef player)
    {
        if (player == null || !waiting.TryGetValue(player, out var list)) return 0;
        list.RemoveAll(w => !w.Provider.IsAlive);
        return list.Count;
    }

    /// <summary>"choices" was typed: open the first choice waiting, or say there is none. Always true when the player's body asks.</summary>
    public bool Choices(ObjectRef player)
    {
        if (!FromBody(player)) return false;
        if (waiting.Count > 64) foreach (var gone in waiting.Keys.Where(k => !k.IsAlive).ToList()) waiting.Remove(gone);
        if (waiting.TryGetValue(player, out var list))
        {
            foreach (var w in list.ToList())
            {
                if (!w.Provider.IsAlive) { list.Remove(w); continue; }
                bool answer;
                try { answer = w.Provider.Call(w.Function, player, w.Id) is true; }
                catch (MudRuntimeException) { answer = false; }
                if (answer && open.TryGetValue(player, out var now) && now.Opener == w.Provider)
                {
                    var more = list.Count - 1;
                    if (more > 0) TellObject(player, more == 1 ? "One more choice is waiting.\n" : $"{more} more choices are waiting.\n");
                    return true;
                }
                list.Remove(w); // no longer waiting, or it would not open
            }
            if (list.Count == 0) waiting.Remove(player);
        }
        TellObject(player, "You have no choices waiting.\n");
        return true;
    }

    // ------------------------------------------------------------------
    // Closing what has been left
    // ------------------------------------------------------------------

    private void StartSweep()
    {
        if (sweeping) return;
        sweeping = true;
        CallOut(Sweep, 1);
    }

    private void Sweep()
    {
        sweeping = false;
        var now = TimeMs();
        foreach (var player in open.Keys.ToList())
        {
            if (!open.TryGetValue(player, out var list)) continue;
            if (!IsBody(player) || !list.Opener.IsAlive) { open.Remove(player); continue; } // gone, or the link was lost: nothing to say
            if (list.Room != null && (!list.Room.IsAlive || Environment(player) != list.Room)) { Close(player, "left"); continue; }
            if (now - list.LastAt >= idleSeconds * 1000L)
            {
                Close(player, "idle");
                TellObject(player, (list.ClosedLine != "" ? list.ClosedLine : "The list closed, as nothing was chosen.") + "\n");
            }
        }
        if (open.Count > 0) StartSweep();
    }
}
