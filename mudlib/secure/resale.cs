/// <summary>
/// The second-hand shelves of the shops (docs/GAME_SYSTEMS.md, "Second-hand shelves"). What a merchant with a trade (Shopkeeper.DealsIn)
/// buys from a player is kept here as a save record, not as an object, and is offered to the next customer. One shelf for each
/// merchant's file, saved in one file, so a shelf outlives its merchant, a reset and a restart.
///
/// A shelf is reached only by the merchant it belongs to: the key is always the program path of the calling object, never an
/// argument, and a sandbox object, or anything sandbox code is behind, is refused. So no wizard's object can add to, empty or
/// price a real shop's shelf.
///
/// Order of writes. A sale saves the seller first and the shelf second; a purchase saves the shelf first and the buyer second. A
/// driver killed between the two writes loses one thing and never makes two of it.
/// </summary>
public class ResaleDaemon : MudObject
{
    private const string SaveFile = "/secure/resale";

    /// <summary>The most entries one shelf holds. When it is full the oldest entry makes room.</summary>
    public const int MaxEntries = 20;
    /// <summary>The most units of one kind of thing in an entry. A merchant buys more than that, but does not keep them.</summary>
    public const int MaxUnits = 50;

    private const int MaxRecord = 4096;

    private static readonly string[] TrustedTrees = { "/std/", "/domains/" };

    /// <summary>A merchant's program path to the records on its shelf, oldest first: "path?q=2&amp;n=3&amp;p.key=value", as QueryState writes them.
    /// n is how many the entry holds, for things that do not stack as well.</summary>
    [Saved] private Dictionary<string, List<string>> shelves = new();

    /// <summary>Counts the changes of each shelf in this run, so that a merchant knows when its samples are out of date. Not saved.</summary>
    private readonly Dictionary<string, int> versions = new();

    private readonly List<string> logQueue = new();

    public override void Create()
    {
        if (Self.IsClone) return;
        RestoreObject(SaveFile);
        CallOut(FlushLog, 5);
    }

    /// <summary>The calling merchant's key, or null if the caller may not have a shelf.</summary>
    private string? Key()
    {
        var caller = PreviousObject();
        if (Self.IsClone || caller == null || !caller.IsAlive || caller.Domain != "" || RestrictedCaller() != null) return null;
        var path = caller.ProgramPath;
        if (path.Contains("..") || !TrustedTrees.Any(t => path.StartsWith(t, StringComparison.Ordinal))) return null;
        return caller.Call<bool>("IsShopkeeper") ? path : null;
    }

    // ---- Records ----

    private static string PathOf(string record)
    {
        var mark = record.IndexOf('?');
        return mark < 0 ? record : record.Substring(0, mark);
    }

    private static List<string> PartsOf(string record)
    {
        var mark = record.IndexOf('?');
        return mark < 0 ? new List<string>() : record.Substring(mark + 1).Split('&', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    private static string Build(string path, IEnumerable<string> parts)
    {
        var state = string.Join("&", parts);
        return state == "" ? path : path + "?" + state;
    }

    private static int UnitsOf(string record)
        => PartsOf(record).Where(p => p.StartsWith("n=")).Select(p => int.TryParse(p.Substring(2), out var n) ? n : 1).FirstOrDefault(1);

    private static string WithUnits(string record, int units)
    {
        var parts = PartsOf(record).Where(p => !p.StartsWith("n=")).ToList();
        if (units != 1) parts.Add("n=" + units);
        return Build(PathOf(record), parts);
    }

    private static long SpoilsOf(string record)
        => PartsOf(record).Where(p => p.StartsWith("p.spoils=")).Select(p => long.TryParse(p.Substring(9), out var at) ? at : 0).FirstOrDefault(0L);

    /// <summary>What makes two things the same entry: file, quality and properties, but not how many or when they spoil (the earliest time is kept, as in a stack).</summary>
    private static string Identity(string record)
        => Build(PathOf(record), PartsOf(record).Where(p => !p.StartsWith("n=") && !p.StartsWith("p.spoils=")));

    private static bool Sound(string? record)
        => !string.IsNullOrEmpty(record) && record.Length <= MaxRecord && record.StartsWith("/") && !record.StartsWith("/wiz/") && !PathOf(record).Contains("..") && UnitsOf(record) >= 1;

    // ---- What a merchant may ask ----

    /// <summary>A number that changes whenever the calling merchant's shelf does.</summary>
    public int QueryVersion() => Key() is { } key ? versions.GetValueOrDefault(key) : 0;

    /// <summary>The records on the calling merchant's shelf, oldest first.</summary>
    public List<string> QueryShelf() => Key() is { } key && shelves.TryGetValue(key, out var shelf) ? new List<string>(shelf) : new List<string>();

    /// <summary>
    /// Put what a sale brought on the calling merchant's shelf, and save it once. Things already there join their entry, up to
    /// MaxUnits; the rest of them are not kept. A new entry on a full shelf pushes the oldest out. Returns how many records found a place.
    /// </summary>
    public int Put(List<string> records)
    {
        if (Key() is not { } key || records == null) return 0;
        var before = QueryCopy(key);
        var shelf = new List<string>(before);
        var kept = 0;
        foreach (var record in records)
        {
            if (!Sound(record)) continue;
            kept++;
            var identity = Identity(record);
            var at = shelf.FindIndex(r => Identity(r) == identity);
            if (at < 0)
            {
                while (shelf.Count >= MaxEntries) shelf.RemoveAt(0);
                shelf.Add(WithUnits(record, Math.Min(MaxUnits, UnitsOf(record))));
                continue;
            }
            var earlier = SpoilsOf(record) > 0 && SpoilsOf(record) < SpoilsOf(shelf[at]) ? record : shelf[at];
            shelf[at] = WithUnits(earlier, (int)Math.Min(MaxUnits, (long)UnitsOf(shelf[at]) + UnitsOf(record)));
        }
        return kept > 0 && Store(key, shelf, before) ? kept : 0;
    }

    /// <summary>
    /// Take units of an entry off the calling merchant's shelf, before they are handed over. record is the entry as QueryShelf gave it. True
    /// only when the shelf held that many and is saved without them.
    /// </summary>
    public bool Take(string record, int units)
    {
        if (Key() is not { } key || units < 1) return false;
        var before = QueryCopy(key);
        var at = before.IndexOf(record ?? "");
        if (at < 0) return false;
        var left = UnitsOf(before[at]) - units;
        if (left < 0) return false;
        var shelf = new List<string>(before);
        if (left == 0) shelf.RemoveAt(at);
        else shelf[at] = WithUnits(shelf[at], left);
        return Store(key, shelf, before);
    }

    /// <summary>Drop an entry nobody can buy: it has spoiled, or its file no longer loads. why, if given, goes to the driver log.</summary>
    public bool Discard(string record, string why)
    {
        if (Key() is not { } key) return false;
        var before = QueryCopy(key);
        var shelf = new List<string>(before);
        if (!shelf.Remove(record ?? "")) return false;
        if (!string.IsNullOrEmpty(why)) Log($"resale: {key}: dropped {record}: {why}");
        return Store(key, shelf, before);
    }

    private List<string> QueryCopy(string key) => shelves.TryGetValue(key, out var shelf) ? new List<string>(shelf) : new List<string>();

    /// <summary>Set a shelf and save. If the save fails, the shelf is as it was before and the error goes on to the caller.</summary>
    private bool Store(string key, List<string> shelf, List<string> before)
    {
        Set(key, shelf);
        var saved = false;
        try { saved = SaveObject(SaveFile); }
        finally { if (!saved) Set(key, before); }
        if (saved) versions[key] = versions.GetValueOrDefault(key) + 1;
        return saved;
    }

    private void Set(string key, List<string> shelf)
    {
        if (shelf.Count == 0) shelves.Remove(key);
        else shelves[key] = shelf;
    }

    // A line for the driver log. Text goes there only when no player is the current one, so it waits for a call-out that began at boot.
    private void Log(string line)
    {
        logQueue.Add(line);
        while (logQueue.Count > 200) logQueue.RemoveAt(0);
    }

    private void FlushLog()
    {
        if (ThisPlayer() == null)
        {
            foreach (var line in logQueue) Write(line + "\n");
            logQueue.Clear();
        }
        CallOut(FlushLog, 5);
    }
}
