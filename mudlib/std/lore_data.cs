/// <summary>
/// The base of a table of what people know: a file under /lore whose Create() is nothing but rows. The lore daemon (/secure/lore) finds every
/// such file by listing /lore, as the crafting daemon finds /crafting, and reads its rows; there is no list to maintain. A table has no code of
/// its own. One file per area is the convention, plus one for what everyone knows. See docs/BUILDING.md, "What people know".
///
///   Subject("gilded pot,the inn")                     the words a row answers to, comma-separated
///       .About("/domains/town/tavern")                 the room or person it is about; the area of that place is the default reach
///       .Known(Area("Town"), Room("/domains/x/y"))     who knows it, by home: Room, Area, Region, World; several add up
///       .Except("child")  .Only("thief,guard")         closed to these groups / open only to these groups
///       .Answer("...")                                 the plain answer, in the speaker's voice, without quotation marks
///       .Where("...") .Who("...") .What("...") .How("...")   answers to the question words
///       .Heard(Region("Vale"), "...")  .Heard("region", "...")   the vaguer answer of those who have only heard of it
///       .Asker(standing: "x friendly", quest: "id 1", level: 5)  what the asker must have
///       .Refuse("...")                                 said to an asker who does not
///       .Quest("quest-id")                             the answer goes in the asker's quest journal
///       .Secret()                                      about a hidden place: allowed, and checked by the lint
///       .Line("id")                                    a stable id for tests and DoesNotKnow (default: the first key)
/// </summary>
public abstract class LoreData : MudObject
{
    /// <summary>One row, built by chaining calls on what Subject returns.</summary>
    public sealed class LoreRow
    {
        internal readonly Dictionary<string, string> Fields = new();
        internal readonly List<string> Scopes = new();
        internal readonly List<string> Heards = new();

        private LoreRow Set(string key, string value) { Fields[key] = value ?? ""; return this; }

        public LoreRow About(string path) => Set("about", path);
        public LoreRow Known(params string[] scopes) { foreach (var s in scopes ?? Array.Empty<string>()) if (!string.IsNullOrEmpty(s)) Scopes.Add(s); return this; }
        public LoreRow Except(string groups) => Set("except", groups);
        public LoreRow Only(string groups) => Set("only", groups);
        public LoreRow Answer(string line) => Set("answer", line);
        public LoreRow Where(string line) => Set("where", line);
        public LoreRow Who(string line) => Set("who", line);
        public LoreRow What(string line) => Set("what", line);
        public LoreRow How(string line) => Set("how", line);
        public LoreRow Refuse(string line) => Set("refuse", line);
        public LoreRow Quest(string ids) => Set("quest", ids);
        public LoreRow Secret() => Set("secret", "1");
        public LoreRow Line(string id) => Set("id", id);

        /// <summary>The second answer, for those who have only heard of it: scope "region" (the rest of the region) or a scope such as Area("Name").</summary>
        public LoreRow Heard(string scope, string line) { Heards.Add((scope ?? "") + "\u001e" + (line ?? "")); return this; }

        public LoreRow Asker(string standing = "", string quest = "", int level = 0)
        {
            Set("standing", standing);
            Set("askquest", quest);
            return Set("asklevel", level.ToString());
        }
    }

    private readonly List<LoreRow> rows = new();

    /// <summary>Start a row. keys: the words it answers to, comma-separated, matched as an NPC's topics are.</summary>
    protected LoreRow Subject(string keys)
    {
        var row = new LoreRow();
        row.Fields["keys"] = (keys ?? "").ToLowerInvariant();
        rows.Add(row);
        return row;
    }

    protected static string Room(string path) => "room:" + path;
    protected static string Area(string name) => "area:" + name;
    protected static string Region(string name) => "region:" + name;
    protected static string World() => "world:";

    /// <summary>The rows, for the lore daemon: each a dictionary of its fields; "known" and "heard" hold their entries separated by \u001f.</summary>
    public List<Dictionary<string, string>> QueryRows()
    {
        var list = new List<Dictionary<string, string>>();
        foreach (var row in rows)
        {
            var d = new Dictionary<string, string>(row.Fields)
            {
                ["known"] = string.Join("\u001f", row.Scopes),
                ["heard"] = string.Join("\u001f", row.Heards),
            };
            list.Add(d);
        }
        return list;
    }
}
