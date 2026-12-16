/// <summary>
/// The credits daemon: the text of the player command `credit` (docs/BUILDING.md, "Credits"). An object says who made it with SetCredits() in Create();
/// an object that says nothing takes the credits of its area (the nearest area.cs, going up from its own directory, that sets some), and failing that
/// the world's (the world configuration's own SetCredits). Blueprint only; it holds nothing and saves nothing.
/// </summary>
public class CreditsDaemon : MudObject
{
    private const int MaxFiles = 600;

    private static string[] Fields(string raw)
    {
        var f = (raw ?? "").Split('\n');
        var r = new string[4];
        for (var i = 0; i < 4; i++) r[i] = i < f.Length ? f[i].Trim() : "";
        return r;
    }

    private ObjectRef? Load(string path)
    {
        try { return LoadObject(path); }
        catch (MudRuntimeException) { return null; }
    }

    private static string Parent(string dir) => dir.LastIndexOf('/') <= 0 ? "" : dir.Substring(0, dir.LastIndexOf('/'));

    /// <summary>The area record of a path: the nearest area.cs going up (its directory first), as (name, credits fields, directory of the file that named the area).</summary>
    private void WalkAreas(string path, out string areaName, out string areaDir, out string[] areaCredits)
    {
        areaName = ""; areaDir = ""; areaCredits = new string[4] { "", "", "", "" };
        var dir = Parent(path);
        while (dir.Length > 0)
        {
            var area = Load(dir + "/area");
            if (area != null)
            {
                if (areaName == "" && (area.Call<string>("QueryAreaName") ?? "") != "") { areaName = area.Call<string>("QueryAreaName") ?? ""; areaDir = dir; }
                if (areaCredits[0] == "") { var f = Fields(area.Call<string>("QueryCredits") ?? ""); if (f[0] != "") areaCredits = f; }
            }
            dir = Parent(dir);
        }
    }

    private string[] WorldCredits()
    {
        var world = LoadObject("/secure/world").Call<ObjectRef>("QueryConfig");
        return Fields(world?.Call<string>("QueryCredits") ?? "");
    }

    private static string Lines(string[] f, string indent)
    {
        var text = "";
        if (f[0] != "") text += indent + "Made by:  " + f[0] + "\n";
        if (f[1] != "") text += indent + "Source:   " + f[1] + "\n";
        if (f[2] != "") text += indent + "Period:   " + f[2] + "\n";
        if (f[3] != "") text += indent + "Note:     " + f[3] + "\n";
        return text;
    }

    /// <summary>What `credit` says about one thing: a room, a creature, a person or an item.</summary>
    public string Show(ObjectRef thing)
    {
        if (thing == null || !thing.IsAlive) return "There is nothing to credit.\n";
        var own = Fields(thing.Call<string>("QueryCredits") ?? "");
        WalkAreas(thing.IsClone ? thing.ProgramPath : thing.Name, out var areaName, out _, out var area); // a virtual room walks up from its own path
        var world = WorldCredits();
        var name = thing.Call<string>("Short") ?? thing.ProgramPath;
        var text = "Credits for " + name + ":\n";
        string[] shown; string basis;
        if (own[0] != "") { shown = own; basis = ""; }
        else if (area[0] != "") { shown = area; basis = areaName != "" ? "  (nobody is named for this one; this is the credit of " + areaName + ")\n" : "  (nobody is named for this one; this is the credit of its area)\n"; }
        else { shown = world; basis = "  (nobody is named for this one; this is the game's own credit)\n"; }
        text += shown[0] == "" ? "  Nobody is credited here.\n" : Lines(shown, "  ") + basis;
        if (areaName != "")
            text += "Part of " + areaName + (area[0] != "" ? ": " + area[0] + (area[2] != "" ? ", " + area[2] : "") : "") + ".\n";
        if (world[0] != "" && own[0] == "" && area[0] != "" && world[0] != area[0]) text += "The game: " + world[0] + ".\n";
        return text;
    }

    private void Count(string dir, Dictionary<string, int> counts, ref int seen, string[] areaCredits, string[] world)
    {
        var entries = GetDir(dir);
        if (entries == null) return;
        foreach (var e in entries)
        {
            if (seen >= MaxFiles) return;
            if (e.IsDirectory) { Count(dir + "/" + e.Name, counts, ref seen, areaCredits, world); continue; }
            if (!e.Name.EndsWith(".cs")) continue;
            seen++;
            var ob = Load(dir + "/" + e.Name.Substring(0, e.Name.Length - 3));
            if (ob == null) continue;
            var f = Fields(ob.Call<string>("QueryCredits") ?? "");
            if (f[0] == "") f = areaCredits[0] != "" ? areaCredits : world;
            foreach (var n in f[0].Split(','))
            {
                var who = n.Trim();
                if (who != "") counts[who] = counts.GetValueOrDefault(who) + 1;
            }
        }
    }

    /// <summary>`credits all`: everyone credited in the area of this room, once each with the number of files they made, sorted by name.</summary>
    public string Roll(ObjectRef room)
    {
        if (room == null || !room.IsAlive) return "There is no area here.\n";
        WalkAreas(room.IsClone ? room.ProgramPath : room.Name, out var areaName, out var areaDir, out var area); // the room's name: a virtual room's area is its path's
        if (areaDir == "") return "This place is not part of a named area.\n";
        var counts = new Dictionary<string, int>();
        var seen = 0;
        Count(areaDir, counts, ref seen, area, WorldCredits());
        var text = "Credits for " + areaName + ":\n";
        if (counts.Count == 0) return text + "  Nobody is credited here.\n";
        foreach (var kv in counts.OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase))
            text += "  " + kv.Key + ": " + kv.Value + (kv.Value == 1 ? " file" : " files") + "\n";
        if (seen >= MaxFiles) text += "  (only the first " + MaxFiles + " files were counted)\n";
        return text;
    }
}
