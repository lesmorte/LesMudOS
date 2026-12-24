/// <summary>
/// A maze (docs/BUILDING.md, "A maze"): one file that holds a whole maze as data, and whose rooms are made from it. A maze at
/// /domains/x/warren.cs has its rooms at /domains/x/warren/r1c1 .. /domains/x/warren/r4c6, one for every cell of its grid that is not
/// solid rock; none of them has a file (the driver asks the master, and the register of mazes, /secure/mazes, says that the path is a
/// cell). Each room is an ordinary loaded room of its own name: exits, saved logins, goto, spawns, doors to it from real rooms and the
/// area all work by path. Its program is /std/maze_room, which a builder never inherits.
///
/// The grid is written in rows of numbers, one number a cell, each the sum of the cell's openings:
///     north 1, east 2, south 4, west 8, up 16, down 32;  0 is solid rock (no room is made)
/// Rows go from top (north) to bottom, numbers separated by commas. Up leads to the same row and column on the level above (the level
/// before it in the file), down to the level below. Every opening must be matched by the neighbour's opening back, unless the cell is
/// marked OneWay for it; an opening off the edge of the grid (or up from the first level, or down from the last) must be used by an
/// Entrance or an Exit, which joins the maze to a real room.
///
/// Cells are named r{row}c{col}, counting from 1; in a maze of more than one level the level comes first: l2r1c4.
///
///     // @inherit /std/maze
///     using LesMudOS.Mudlib;
///
///     public class Warren : Maze
///     {
///         protected override void Define()
///         {
///             Name("The Warren");
///             Level("6,12",
///                   "3,9");
///             Entrance(cell: "r1c1", dir: "west", room: "/domains/x/burrow");      the cell's number must have that opening (8 for west)
///             Shape("deadend", "A dead end", "The tunnel stops at packed earth.");
///             Detail("walls,wall", "Packed earth, scored by claws.");
///             Cell("r2c2").Short("The end of the warren").Item("/domains/x/obj/bone");
///             Spawn(2, "/domains/x/mob/rabbit");
///         }
///     }
///
/// A maze may be generated in place of being drawn: Generate(rows, cols, levels, seed) instead of Level, with Braid to open some dead ends
/// into loops and Reshape to give it new passages every so many days while nobody is in it. Every cell of a generated maze is a room and
/// every room can be reached from every other, whatever the seed, so its links and its Cell(...) notes hold for every shape it takes.
///
/// A maze is dark unless it says otherwise (Light), and never Safe (a cell may be). It takes its area from the directory its file is in.
/// The grid is checked when the file loads: rows of one length, levels of one size, numbers from 0 to 63, cells and directions that
/// exist (a mistake there stops the load, and no room of the maze can be made). The rest (openings that do not match, cells that cannot
/// be reached) does not stop it: QueryProblems lists them, and the lint (tests/lint_area.py) reports them as errors.
/// </summary>
public abstract class Maze : MudObject
{
    /// <summary>The value of each opening in a cell's number.</summary>
    public const int North = 1, East = 2, South = 4, West = 8, Up = 16, Down = 32;
    /// <summary>The largest grid a maze may have.</summary>
    public const int MaxRows = 30, MaxCols = 30, MaxLevels = 9;

    /// <summary>Seconds between the restocking of the maze's own spawns (Spawn, Wanderer), and the reset of each of its rooms.</summary>
    protected int ResetSeconds = 300;
    /// <summary>Changes where the maze's spawns appear: two mazes with the same grid and seed place them alike.</summary>
    protected int Seed;

    private static readonly string[] Directions = { "north", "east", "south", "west", "up", "down" };
    private static readonly int[] Bits = { North, East, South, West, Up, Down };
    private static readonly string[] Kinds = { "deadend", "corridor", "bend", "junction", "cross", "+up", "+down" };

    private sealed class Link { public string Cell = ""; public string Dir = ""; public string Room = ""; public bool IsExit; }
    private sealed class SpawnEntry { public string[] Paths = Array.Empty<string>(); public int Count; public bool Wanders; public List<ObjectRef> Handles = new(); }

    private string mazeName = "";
    private readonly List<List<List<int>>> levels = new();
    private readonly List<string> rowErrors = new();
    private int rows, cols;
    private readonly List<Link> links = new();
    private int light = -1;
    private readonly Dictionary<string, (string Short, List<string> Longs)> shapes = new();
    private readonly List<(string Names, string Text)> details = new();
    private string smell = "", sound = "";
    private readonly Dictionary<string, MazeCell> cellNotes = new();
    private readonly List<SpawnEntry> spawns = new();
    private readonly List<string> problems = new();
    private bool armed;
    private int resets;
    private sealed class Plan { public int Rows, Cols, Levels, Seed; }
    private Plan? plan;                // set by Generate
    private int? braid;                // set by Braid, a percentage
    private int reshapeDays;           // set by Reshape; 0 is never
    private long period;               // which stretch of reshapeDays days the present shape belongs to
    private long testDays;             // the clock's shift, for tests
    /// <summary>Seconds between two looks at whether a new shape is due (and the maze empty).</summary>
    private const int ReshapeCheckSeconds = 60;

    /// <summary>Write the maze here: its grid, its links, how its rooms read and what lives in it.</summary>
    protected abstract void Define();

    public override void Create()
    {
        if (Self.IsClone) return;
        Define();
        var errors = PlanErrors();
        if (errors.Count == 0)
        {
            if (plan != null) { period = PeriodNow(); Carve(); }
            errors = Structure();
        }
        if (errors.Count > 0)
            throw new MudRuntimeException($"{Self.Name}: " + string.Join("; ", errors.Take(5)) + (errors.Count > 5 ? $" (and {errors.Count - 5} more)" : ""));
        problems.AddRange(Openings());
        if (reshapeDays > 0) CallOut(ReshapeWatch, ReshapeCheckSeconds);
    }

    // ---- The builder's members ----

    /// <summary>The maze's own name, for wizards and the lint (players never see it).</summary>
    protected void Name(string name) => mazeName = (name ?? "").Trim();

    /// <summary>One level of the grid: its rows from top to bottom, numbers separated by commas. Call it once a level; the first is the top.</summary>
    protected void Level(params string[] lines)
    {
        var level = new List<List<int>>();
        foreach (var line in lines ?? Array.Empty<string>())
        {
            var row = new List<int>();
            foreach (var part in (line ?? "").Split(','))
            {
                if (int.TryParse(part.Trim(), out var n)) row.Add(n);
                else { rowErrors.Add($"level {levels.Count + 1}: '{part.Trim()}' is not a number"); row.Add(0); }
            }
            level.Add(row);
        }
        levels.Add(level);
    }

    /// <summary>
    /// A generated maze, in place of Level: a grid of this size with passages cut by a random walk from seed, the same maze for the same
    /// seed in every run of the driver. Any two rooms have exactly one way between them (Braid adds others), and no cell is solid rock.
    /// The openings of its Entrances and Exits are made for it. OneWay and Block are refused: they name an opening that may not be there.
    /// </summary>
    protected void Generate(int rows, int cols, int levels = 1, int seed = 1)
    {
        if (plan != null) rowErrors.Add("Generate is called twice");
        plan = new Plan { Rows = rows, Cols = cols, Levels = levels, Seed = seed };
    }

    /// <summary>
    /// Opens dead ends of a generated maze into loops: each dead end that is still one when its turn comes has this chance, in per cent, of
    /// being joined to a neighbour (to another dead end if there is one beside it, which then ends both). 0 is none, 100 leaves none.
    /// </summary>
    protected void Braid(int percent) => braid = percent;

    /// <summary>
    /// A generated maze takes new passages every so many real days (from midnight UTC), but only while no player is in it: if someone is,
    /// it waits until they have gone. The rooms stay, with all that is in them; only their openings and what the shape says change. The
    /// shape depends on the seed and the date alone, so it is the same after a restart.
    /// </summary>
    protected void Reshape(int days = 1)
    {
        if (days < 1) rowErrors.Add($"Reshape({days}): the days are at least 1");
        reshapeDays = Math.Max(1, days);
    }

    /// <summary>A way into the maze from a real room: the opening dir of the cell leads to room, and room must have its way back to the cell.</summary>
    protected void Entrance(string cell, string dir, string room) => links.Add(new Link { Cell = cell ?? "", Dir = (dir ?? "").Trim().ToLowerInvariant(), Room = (room ?? "").Trim() });

    /// <summary>The same as Entrance: a name for the one the builder thinks of as the far end.</summary>
    protected void Exit(string cell, string dir, string room) => links.Add(new Link { Cell = cell ?? "", Dir = (dir ?? "").Trim().ToLowerInvariant(), Room = (room ?? "").Trim(), IsExit = true });

    /// <summary>
    /// How the rooms of one shape read: kind is deadend, corridor, bend, junction or cross; each room of that shape takes the short and one
    /// of the longs, the same one every time (chosen by the maze and the cell). "+up" and "+down" give the sentence added to a room with a
    /// way up or down (the longs to choose from, or the short if there are none).
    /// </summary>
    protected void Shape(string kind, string shortDesc, params string[] longs)
        => shapes[(kind ?? "").Trim().ToLowerInvariant()] = (shortDesc ?? "", (longs ?? Array.Empty<string>()).Where(l => !string.IsNullOrWhiteSpace(l)).ToList());

    /// <summary>Scenery every room of the maze has (names comma-separated, as AddDetail). A cell's own Detail of the same name wins.</summary>
    protected void Detail(string names, string text) => details.Add((names ?? "", text ?? ""));

    /// <summary>What the nose and the ears give in the dark, in every room (the rooms' DarkDesc).</summary>
    protected void Smell(string text) => smell = (text ?? "").Trim();
    protected void Sound(string text) => sound = (text ?? "").Trim();

    /// <summary>Every room is dark (the default).</summary>
    protected void Dark() => light = -1;

    /// <summary>Every room has this light, as a room's Light: 1 lit, 0 dim, -1 dark, -2 black.</summary>
    protected void Light(int level) => light = Math.Clamp(level, -3, 1);

    /// <summary>One cell, to give it its own text and things: Cell("r2c3").Short("...").Long("...").Item("/domains/x/obj/key").</summary>
    protected MazeCell Cell(string id)
    {
        id = (id ?? "").Trim();
        if (!cellNotes.TryGetValue(id, out var cell)) cellNotes[id] = cell = new MazeCell();
        return cell;
    }

    /// <summary>Creatures anywhere in the maze: count of them, each one of the paths, kept topped up at each reset; each new one is put in a cell chosen by the seed and the reset.</summary>
    protected void Spawn(int count, params string[] paths) => AddMazeSpawn(count, paths, false);

    /// <summary>
    /// A creature that walks the whole maze: placed as Spawn's and kept topped up the same way. It wanders if its own file calls SetWander
    /// and leaves WanderRange empty (its range is then the rooms of the directory it stands in: the maze). range is the maze itself (Self), or null.
    /// </summary>
    protected void Wanderer(string path, ObjectRef? range = null, int count = 1)
    {
        if (range != null && range != Self) throw new MudRuntimeException($"{Self.Name}: a maze's wanderer walks the maze itself (range: Self)");
        AddMazeSpawn(count, new[] { path }, true);
    }

    private void AddMazeSpawn(int count, string[] paths, bool wanders)
    {
        var list = (paths ?? Array.Empty<string>()).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).ToArray();
        if (list.Length == 0 || count <= 0) return;
        spawns.Add(new SpawnEntry { Paths = list, Count = Math.Min(count, 50), Wanders = wanders });
    }

    // ---- The grid ----

    private bool MultiLevel => levels.Count > 1;

    private string IdOf(int l, int r, int c) => (MultiLevel ? $"l{l + 1}" : "") + $"r{r + 1}c{c + 1}";

    /// <summary>The level, row and column of a cell's name, if the name has the right form for this maze and is inside the grid.</summary>
    private bool Parse(string id, out int l, out int r, out int c)
    {
        l = r = c = -1;
        if (string.IsNullOrEmpty(id)) return false;
        var i = 0;
        var level = 1;
        if (id[0] == 'l') { if (!MultiLevel || !Number(id, ref i, 'l', out level)) return false; }
        else if (MultiLevel) return false;
        if (!Number(id, ref i, 'r', out var row) || !Number(id, ref i, 'c', out var col) || i != id.Length) return false;
        l = level - 1; r = row - 1; c = col - 1;
        return l < levels.Count && r < rows && c < cols;
    }

    private static bool Number(string s, ref int i, char letter, out int value)
    {
        value = 0;
        if (i >= s.Length || s[i] != letter) return false;
        i++;
        if (i >= s.Length || s[i] < '1' || s[i] > '9') return false;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9' && value < 1000) value = value * 10 + (s[i++] - '0');
        return i >= s.Length || s[i] < '0' || s[i] > '9';
    }

    private int At(int l, int r, int c) => l >= 0 && l < levels.Count && r >= 0 && r < rows && c >= 0 && c < cols ? levels[l][r][c] : 0;

    private static int Bit(string dir) { var k = Array.IndexOf(Directions, dir); return k < 0 ? 0 : Bits[k]; }

    private static int Back(int bit) => bit switch { North => South, South => North, East => West, West => East, Up => Down, Down => Up, _ => 0 };

    private static (int dl, int dr, int dc) Step(int bit) => bit switch
    {
        North => (0, -1, 0), South => (0, 1, 0), East => (0, 0, 1), West => (0, 0, -1), Up => (-1, 0, 0), Down => (1, 0, 0), _ => (0, 0, 0),
    };

    private bool Inside(int l, int r, int c) => l >= 0 && l < levels.Count && r >= 0 && r < rows && c >= 0 && c < cols;

    // ---- Generated mazes ----

    /// <summary>Mistakes in Generate, Braid and Reshape, which stop the maze from loading.</summary>
    private List<string> PlanErrors()
    {
        var errors = new List<string>();
        if (plan == null)
        {
            if (braid != null) errors.Add("Braid is only for a maze made with Generate");
            if (reshapeDays > 0) errors.Add("Reshape is only for a maze made with Generate");
            return errors;
        }
        errors.AddRange(rowErrors);
        if (levels.Count > 0) errors.Add("a maze has Level or Generate, not both");
        if (plan.Rows < 1 || plan.Rows > MaxRows || plan.Cols < 1 || plan.Cols > MaxCols) errors.Add($"Generate: {plan.Rows} by {plan.Cols} is not a size from 1 by 1 to {MaxRows} by {MaxCols}");
        if (plan.Levels < 1 || plan.Levels > MaxLevels) errors.Add($"Generate: {plan.Levels} is not a number of levels from 1 to {MaxLevels}");
        if (braid is < 0 or > 100) errors.Add($"Braid({braid}) is not a percentage from 0 to 100");
        foreach (var (id, cell) in cellNotes)
            if (cell.OneWays.Count + cell.Blocks.Count > 0) errors.Add($"Cell(\"{id}\"): OneWay and Block need a drawn maze (a generated one may have no such opening)");
        return errors;
    }

    /// <summary>The stretch of days we are in, counted from 1970; always 0 for a maze that keeps its shape.</summary>
    private long PeriodNow() => reshapeDays == 0 ? 0 : (Time() / 86400 + testDays) / reshapeDays;

    /// <summary>The number the present shape is made from: the maze's own seed, or for a maze that reshapes one worked out from it and the date.</summary>
    private int ShapeSeed() => plan == null ? 0 : reshapeDays == 0 ? plan.Seed : (int)(Hash($"{Self.Name}|{plan.Seed}|{period}") & 0x7fffffff);

    /// <summary>
    /// Cuts the passages of a generated maze into levels: a random walk that turns back when it is stuck, mostly along a level and now and
    /// then by a stair, then the braid. It goes step by step as the Maze Designer page's Generate does (the same random numbers, asked for in
    /// the same order), so that a seed gives the same maze in both; tests/maze_test.py holds two grids that the page made.
    /// </summary>
    private void Carve()
    {
        var (nl, nr, nc) = (plan!.Levels, plan.Rows, plan.Cols);
        levels.Clear();
        for (var l = 0; l < nl; l++) levels.Add(Enumerable.Range(0, nr).Select(_ => new List<int>(new int[nc])).ToList());
        rows = nr;
        cols = nc;
        var state = (uint)ShapeSeed();
        if (state == 0) state = 1;

        double Next() // mulberry32: from 0 up to 1
        {
            state += 0x6D2B79F5u;
            var t = (state ^ (state >> 15)) * (1u | state);
            t = (t + (t ^ (t >> 7)) * (61u | t)) ^ t;
            return (t ^ (t >> 14)) / 4294967296.0;
        }
        void Join(int l, int r, int c, int bit)
        {
            var (dl, dr, dc) = Step(bit);
            levels[l][r][c] |= bit;
            levels[l + dl][r + dr][c + dc] |= Back(bit);
        }

        // A cell with no opening yet has not been visited (the first one is on the path from the start, and gets its opening at once).
        var path = new Stack<(int l, int r, int c)>();
        path.Push((0, 0, 0));
        while (path.Count > 0)
        {
            var (l, r, c) = path.Peek();
            var flat = new List<int>();
            var stairs = new List<int>();
            foreach (var bit in Bits)
            {
                var (dl, dr, dc) = Step(bit);
                if (!Inside(l + dl, r + dr, c + dc) || levels[l + dl][r + dr][c + dc] != 0) continue;
                (dl == 0 ? flat : stairs).Add(bit);
            }
            if (flat.Count + stairs.Count == 0) { path.Pop(); continue; }
            var pool = flat.Count > 0 && (stairs.Count == 0 || Next() > 0.12) ? flat : stairs;
            var way = pool[(int)(Next() * pool.Count)];
            Join(l, r, c, way);
            var (wl, wr, wc) = Step(way);
            path.Push((l + wl, r + wr, c + wc));
        }

        if (braid > 0)
            for (var l = 0; l < nl; l++)
            for (var r = 0; r < nr; r++)
            for (var c = 0; c < nc; c++)
            {
                if (!SingleWay(At(l, r, c)) || Next() * 100 >= braid) continue;
                var closed = new List<int>();
                foreach (var bit in new[] { North, East, South, West })
                {
                    var (_, dr, dc) = Step(bit);
                    if ((At(l, r, c) & bit) == 0 && Inside(l, r + dr, c + dc)) closed.Add(bit);
                }
                if (closed.Count == 0) continue;
                var ends = closed.Where(bit => { var (_, dr, dc) = Step(bit); return SingleWay(At(l, r + dr, c + dc)); }).ToList();
                var from = ends.Count > 0 ? ends : closed;
                Join(l, r, c, from[(int)(Next() * from.Count)]);
            }

        // The ways in and out. A link that does not lead out of the grid is left alone: Openings reports it.
        foreach (var link in links)
        {
            var bit = Bit(link.Dir);
            var (dl, dr, dc) = Step(bit);
            if (bit != 0 && Parse(link.Cell, out var l, out var r, out var c) && !Inside(l + dl, r + dr, c + dc)) levels[l][r][c] |= bit;
        }
    }

    /// <summary>Exactly one opening, stairs counted.</summary>
    private static bool SingleWay(int n) => n != 0 && (n & (n - 1)) == 0;

    private void ReshapeWatch()
    {
        try { TryReshape(); }
        finally { CallOut(ReshapeWatch, ReshapeCheckSeconds); }
    }

    /// <summary>
    /// Takes the shape of the present date if it is due and nobody is in the maze: "reshaped", "occupied" (a new shape is due, but a player,
    /// or the body of one whose connection dropped, is inside), or "not due". The maze looks by itself every minute; asking does no harm.
    /// </summary>
    public string TryReshape()
    {
        if (Self.IsClone || plan == null || reshapeDays == 0 || PeriodNow() == period) return "not due";
        var inside = Self.Name + "/";
        var players = Users().Concat(LoadObject("/secure/linkdead").Call<List<ObjectRef>>("All") ?? new List<ObjectRef>()).ToList();
        if (players.Any(p => Environment(p) is { } room && room.Name.StartsWith(inside, StringComparison.Ordinal))) return "occupied";
        period = PeriodNow();
        Carve();
        foreach (var path in QueryVirtualRooms())
            if (FindObject(path) is { IsClone: false } room) room.Call("TakeShape");
        foreach (var p in players) p.Call("ForgetWays", inside); // what they learned in the dark is no longer so
        return "reshaped";
    }

    /// <summary>For tests (a level-10 wizard's tool): moves the maze's calendar forward by this many days (0 to 1000).</summary>
    public bool SetTestDays(int days)
    {
        var who = ThisPlayer();
        var caller = PreviousObject();
        if (Self.IsClone || caller == null || caller.Domain != "" || who == null || who.Call<int>("QueryWizLevel") < 10 || days < 0 || days > 1000) return false;
        testDays = days;
        return true;
    }

    /// <summary>Mistakes that stop the maze from loading: the shape of the grid, its numbers, and names of cells and directions that do not exist.</summary>
    private List<string> Structure()
    {
        var errors = new List<string>(rowErrors);
        if (levels.Count == 0) { errors.Add("no Level"); return errors; }
        if (levels.Count > MaxLevels) errors.Add($"{levels.Count} levels (at most {MaxLevels})");
        rows = levels[0].Count;
        cols = rows > 0 ? levels[0][0].Count : 0;
        if (rows == 0 || cols == 0) errors.Add("level 1 has no rows");
        if (rows > MaxRows || cols > MaxCols) errors.Add($"a level is {rows} by {cols} (at most {MaxRows} by {MaxCols})");
        for (var l = 0; l < levels.Count; l++)
        {
            if (levels[l].Count != rows) errors.Add($"level {l + 1} has {levels[l].Count} rows, level 1 has {rows}");
            for (var r = 0; r < levels[l].Count; r++)
            {
                if (levels[l][r].Count != cols) errors.Add($"level {l + 1} row {r + 1} has {levels[l][r].Count} numbers, not {cols}");
                foreach (var n in levels[l][r]) if (n < 0 || n > 63) errors.Add($"level {l + 1} row {r + 1}: {n} is not a number from 0 to 63");
            }
        }
        if (errors.Count > 0) return errors;
        foreach (var link in links)
        {
            if (!Parse(link.Cell, out var l, out var r, out var c) || At(l, r, c) == 0) errors.Add($"{(link.IsExit ? "Exit" : "Entrance")} names {link.Cell}, which is not a cell");
            if (Bit(link.Dir) == 0) errors.Add($"{(link.IsExit ? "Exit" : "Entrance")} at {link.Cell}: '{link.Dir}' is not a direction");
            if (link.Room == "") errors.Add($"{(link.IsExit ? "Exit" : "Entrance")} at {link.Cell} names no room");
        }
        foreach (var (id, cell) in cellNotes)
        {
            if (!Parse(id, out var l, out var r, out var c) || At(l, r, c) == 0) { errors.Add($"Cell(\"{id}\") is not a cell"); continue; }
            foreach (var dir in cell.OneWays.Keys.Concat(cell.Blocks.Keys))
                if (Bit(dir) == 0) errors.Add($"Cell(\"{id}\"): '{dir}' is not a direction");
        }
        foreach (var kind in shapes.Keys)
            if (!Kinds.Contains(kind)) errors.Add($"Shape '{kind}' is not one of {string.Join(", ", Kinds)}");
        return errors;
    }

    /// <summary>What does not stop the load but is wrong: openings that do not match, links on the wrong opening, cells that cannot be reached or left.</summary>
    private List<string> Openings()
    {
        var found = new List<string>();
        foreach (var link in links)
        {
            Parse(link.Cell, out var l, out var r, out var c);
            var bit = Bit(link.Dir);
            var (dl, dr, dc) = Step(bit);
            if ((At(l, r, c) & bit) == 0 && plan == null) found.Add($"{(link.IsExit ? "Exit" : "Entrance")} at {link.Cell}: the cell has no opening {link.Dir}");
            else if (Inside(l + dl, r + dr, c + dc)) found.Add($"{(link.IsExit ? "Exit" : "Entrance")} at {link.Cell}: {link.Dir} leads to {IdOf(l + dl, r + dr, c + dc)}, not out of the maze");
        }
        for (var l = 0; l < levels.Count; l++)
        for (var r = 0; r < rows; r++)
        for (var c = 0; c < cols; c++)
        {
            var n = At(l, r, c);
            if (n == 0) continue;
            var id = IdOf(l, r, c);
            foreach (var bit in Bits)
            {
                if ((n & bit) == 0) continue;
                var dir = Directions[Array.IndexOf(Bits, bit)];
                var (dl, dr, dc) = Step(bit);
                if (!Inside(l + dl, r + dr, c + dc))
                {
                    if (!links.Any(k => k.Cell == id && k.Dir == dir)) found.Add($"{id} opens {dir} out of the maze, and no Entrance or Exit uses it");
                    continue;
                }
                var other = At(l + dl, r + dr, c + dc);
                if (other == 0) found.Add($"{id} opens {dir} into solid rock ({IdOf(l + dl, r + dr, c + dc)} is 0)");
                else if ((other & Back(bit)) == 0 && !(cellNotes.TryGetValue(id, out var note) && note.OneWays.ContainsKey(dir)))
                    found.Add($"{id} opens {dir} into {IdOf(l + dl, r + dr, c + dc)}, which has no way back (mark it OneWay if that is meant)");
            }
        }
        // Reachable from an entrance, and an entrance reachable from every cell.
        var starts = links.Where(k => Parse(k.Cell, out _, out _, out _)).Select(k => k.Cell).Distinct().ToList();
        if (starts.Count == 0) { found.Add("no Entrance"); return found; }
        var forward = Reach(starts, false);
        var backward = Reach(starts, true);
        var oneWays = cellNotes.Values.Any(n => n.OneWays.Count > 0);
        foreach (var id in QueryCells())
        {
            if (!forward.Contains(id)) found.Add($"{id} cannot be reached from an entrance");
            else if (!backward.Contains(id)) found.Add($"{id} has no way back to an entrance" + (oneWays ? " (past a OneWay)" : ""));
        }
        return found;
    }

    private HashSet<string> Reach(List<string> starts, bool reverse)
    {
        var seen = new HashSet<string>(starts);
        var queue = new Queue<string>(starts);
        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            Parse(id, out var l, out var r, out var c);
            foreach (var bit in Bits)
            {
                var (dl, dr, dc) = Step(bit);
                var (nl, nr, nc) = (l + dl, r + dr, c + dc);
                if (!Inside(nl, nr, nc) || At(nl, nr, nc) == 0) continue;
                // Forward: this cell opens toward the neighbour. Backward: the neighbour opens toward this cell.
                var open = reverse ? (At(nl, nr, nc) & Back(bit)) != 0 : (At(l, r, c) & bit) != 0;
                if (open && seen.Add(IdOf(nl, nr, nc))) queue.Enqueue(IdOf(nl, nr, nc));
            }
        }
        return seen;
    }

    // ---- Text ----

    private static readonly Dictionary<string, (string Short, string Long)> DefaultShapes = new()
    {
        ["deadend"] = ("A dead end", "The passage ends here."),
        ["corridor"] = ("A passage", "The passage runs on."),
        ["bend"] = ("A bend", "The passage turns here."),
        ["junction"] = ("A fork", "Passages lead off three ways."),
        ["cross"] = ("A crossing", "Four passages meet here."),
        ["+up"] = ("", "A way leads up."),
        ["+down"] = ("", "A way leads down."),
    };

    /// <summary>The shape of a cell from its openings on its own level: one is a dead end, two opposite a corridor, two at a right angle a bend, three a junction, four a crossing.</summary>
    private static string ShapeOf(int n)
    {
        var flat = new[] { North, East, South, West }.Count(b => (n & b) != 0);
        return flat switch
        {
            <= 1 => "deadend",
            2 => (n & (North | South)) == (North | South) || (n & (East | West)) == (East | West) ? "corridor" : "bend",
            3 => "junction",
            _ => "cross",
        };
    }

    /// <summary>A number that is the same for the same text in every run of the driver (the C# string hash is not): FNV-1a, then a final mix.</summary>
    private static uint Hash(string text)
    {
        var h = 2166136261u;
        foreach (var ch in text) { h ^= ch; h *= 16777619u; }
        h ^= h >> 16; h *= 0x85ebca6bu; h ^= h >> 13; h *= 0xc2b2ae35u; h ^= h >> 16; // mix the end, so that names alike in their last letters spread
        return h;
    }

    private string Pick(string kind, string id, string salt)
    {
        var lines = shapes.TryGetValue(kind, out var s) && s.Longs.Count > 0 ? s.Longs
            : shapes.TryGetValue(kind, out s) && kind.StartsWith("+") && s.Short != "" ? new List<string> { s.Short }
            : new List<string> { DefaultShapes[kind].Long };
        return lines[(int)(Hash(Self.Name + "|" + id + "|" + salt) % (uint)lines.Count)];
    }

    // ---- Questions (for /secure/mazes, /std/maze_room, wizards and the tests; plain data) ----

    public bool IsMaze() => true;

    public string QueryMazeName() => mazeName;

    /// <summary>Is there a room for this cell name: the right form, inside the grid, not solid rock?</summary>
    public bool HasCell(string id) => Parse(id ?? "", out var l, out var r, out var c) && At(l, r, c) != 0;

    /// <summary>Every cell that has a room, level by level, row by row.</summary>
    public List<string> QueryCells()
    {
        var list = new List<string>();
        for (var l = 0; l < levels.Count; l++)
        for (var r = 0; r < rows; r++)
        for (var c = 0; c < cols; c++)
            if (At(l, r, c) != 0) list.Add(IdOf(l, r, c));
        return list;
    }

    /// <summary>The paths of all the maze's rooms (an `update` of the maze file rebuilds those that are loaded).</summary>
    public List<string> QueryVirtualRooms() => QueryCells().Select(id => Self.Name + "/" + id).ToList();

    public int QueryNumber(string id) => Parse(id ?? "", out var l, out var r, out var c) ? At(l, r, c) : 0;

    /// <summary>
    /// The grid as it is now, in the numbers of Level: one string a row, levels parted by an empty string. Pasted into a Level, or into the
    /// Maze Designer, it is this maze as a drawn one. For a generated maze it is the only place the shape can be read.
    /// </summary>
    public List<string> QueryRows()
    {
        var list = new List<string>();
        foreach (var level in levels)
        {
            if (list.Count > 0) list.Add("");
            list.AddRange(level.Select(row => string.Join(",", row)));
        }
        return list;
    }

    /// <summary>The number a generated maze's present shape was made from (Generate with this seed and no Reshape makes the same grid); 0 for a drawn maze.</summary>
    public int QueryShapeSeed() => ShapeSeed();

    public string QueryShape(string id) => HasCell(id) ? ShapeOf(QueryNumber(id)) : "";

    /// <summary>What does not stop the load but is wrong (the same as the lint's maze errors).</summary>
    public List<string> QueryProblems() => new(problems);

    /// <summary>The room's exits: every opening of the cell that leads to a cell that is not rock, or out of the maze by an Entrance or Exit.</summary>
    public Dictionary<string, string> QueryCellExits(string id)
    {
        var exits = new Dictionary<string, string>();
        if (!Parse(id ?? "", out var l, out var r, out var c) || At(l, r, c) == 0) return exits;
        var n = At(l, r, c);
        for (var k = 0; k < Bits.Length; k++)
        {
            if ((n & Bits[k]) == 0) continue;
            var (dl, dr, dc) = Step(Bits[k]);
            if (Inside(l + dl, r + dr, c + dc))
            {
                if (At(l + dl, r + dr, c + dc) != 0) exits[Directions[k]] = Self.Name + "/" + IdOf(l + dl, r + dr, c + dc);
            }
            else if (links.FirstOrDefault(x => x.Cell == id && x.Dir == Directions[k]) is { } link) exits[Directions[k]] = link.Room;
        }
        return exits;
    }

    public string QueryCellShort(string id)
    {
        if (!HasCell(id)) return "";
        if (cellNotes.TryGetValue(id, out var note) && note.ShortText != "") return note.ShortText;
        var kind = QueryShape(id);
        return shapes.TryGetValue(kind, out var s) && s.Short != "" ? s.Short : DefaultShapes[kind].Short;
    }

    public string QueryCellLong(string id)
    {
        if (!HasCell(id)) return "";
        var n = QueryNumber(id);
        var text = cellNotes.TryGetValue(id, out var note) && note.LongText != "" ? note.LongText : Pick(QueryShape(id), id, "long");
        if ((n & Up) != 0) text += " " + Pick("+up", id, "up");
        if ((n & Down) != 0) text += " " + Pick("+down", id, "down");
        return text;
    }

    /// <summary>The room's details: the maze's, then the cell's own (names comma-separated, as AddDetail).</summary>
    public Dictionary<string, string> QueryCellDetails(string id)
    {
        var all = new Dictionary<string, string>();
        foreach (var (names, text) in details) all[names] = text;
        if (cellNotes.TryGetValue(id ?? "", out var note)) foreach (var (names, text) in note.Details) all[names] = text;
        return all;
    }

    public Dictionary<string, string> QueryCellBlocks(string id) => cellNotes.TryGetValue(id ?? "", out var note) ? new(note.Blocks) : new();

    public Dictionary<string, string> QueryCellOneWays(string id) => cellNotes.TryGetValue(id ?? "", out var note) ? new(note.OneWays) : new();

    public List<string> QueryCellItems(string id) => cellNotes.TryGetValue(id ?? "", out var note) ? new(note.Items) : new();

    /// <summary>The cell's own spawns, each "count|path".</summary>
    public List<string> QueryCellSpawns(string id) => cellNotes.TryGetValue(id ?? "", out var note) ? note.Spawns.Select(s => s.Count + "|" + s.Path).ToList() : new();

    /// <summary>The cell's hidden things, each [id, path, difficulty, names, foundLine].</summary>
    public List<List<string>> QueryCellHidden(string id)
        => cellNotes.TryGetValue(id ?? "", out var note) ? note.Hidden.Select(h => new List<string> { h.Id, h.Path, h.Difficulty.ToString(), h.Names, h.FoundLine }).ToList() : new();

    public bool QueryCellSafe(string id) => cellNotes.TryGetValue(id ?? "", out var note) && note.IsSafe;

    public int QueryLight() => light;

    public int QueryResetSeconds() => Math.Max(30, ResetSeconds);

    /// <summary>What the rooms give in the dark: the maze's smell and sound.</summary>
    public string QueryDarkDesc() => string.Join(" ", new[] { smell, sound }.Where(s => s != ""));

    /// <summary>Entrances and exits, each "cell|dir|room|entrance" or "...|exit".</summary>
    public List<string> QueryLinks() => links.Select(k => $"{k.Cell}|{k.Dir}|{k.Room}|{(k.IsExit ? "exit" : "entrance")}").ToList();

    // ---- The maze's own spawns ----

    /// <summary>A room of this maze has loaded: the maze's own spawns start (once), and are topped up every ResetSeconds from then on.</summary>
    public void RoomLoaded()
    {
        if (Self.IsClone || armed || spawns.Count == 0) return;
        armed = true;
        CallOut(Restock, 0);
    }

    private void Restock()
    {
        var cells = QueryCells();
        resets++;
        for (var e = 0; e < spawns.Count; e++)
        {
            var entry = spawns[e];
            entry.Handles.RemoveAll(h => !h.IsAlive);
            for (var k = entry.Handles.Count; k < entry.Count; k++)
            {
                var h = Hash($"{Self.Name}|{Seed}|{resets}|{e}|{k}");
                var path = entry.Paths[(int)(h % (uint)entry.Paths.Length)];
                var cell = cells[(int)((h / 7) % (uint)cells.Count)];
                try
                {
                    var room = LoadObject(Self.Name + "/" + cell);
                    var ob = CloneObject(path);
                    MoveObject(ob, room);
                    entry.Handles.Add(ob);
                }
                catch (MudRuntimeException error) { if (problems.Count < 100) problems.Add($"spawn {path}: {error.Message}"); }
            }
        }
        CallOut(Restock, QueryResetSeconds());
    }

    /// <summary>The maze's own spawns that are alive, each "path@room", for wizards and the tests.</summary>
    public List<string> QuerySpawned()
        => spawns.SelectMany(s => s.Handles.Where(h => h.IsAlive).Select(h => h.ProgramPath + "@" + (Environment(h)?.Name ?? "nowhere"))).ToList();

    /// <summary>How many times the maze's spawns have been topped up.</summary>
    public int QueryResets() => resets;
}

/// <summary>One cell's own text and things, given in a maze's Define with Cell("r2c3").</summary>
public sealed class MazeCell
{
    internal string ShortText = "", LongText = "";
    internal readonly List<(string Names, string Text)> Details = new();
    internal readonly List<string> Items = new();
    internal readonly List<(string Path, int Count)> Spawns = new();
    internal readonly List<(string Id, string Path, int Difficulty, string Names, string FoundLine)> Hidden = new();
    internal readonly Dictionary<string, string> OneWays = new();
    internal readonly Dictionary<string, string> Blocks = new();
    internal bool IsSafe;

    private static string Dir(string dir) => (dir ?? "").Trim().ToLowerInvariant();

    /// <summary>The room's short description, in place of its shape's.</summary>
    public MazeCell Short(string text) { ShortText = text ?? ""; return this; }

    /// <summary>The room's long description, in place of its shape's (the stair sentence and the exits still follow).</summary>
    public MazeCell Long(string text) { LongText = text ?? ""; return this; }

    /// <summary>Scenery of this room only, as AddDetail.</summary>
    public MazeCell Detail(string names, string text) { Details.Add((names ?? "", text ?? "")); return this; }

    /// <summary>An item that lies here, put back at each reset if it is gone (as AddSpawn).</summary>
    public MazeCell Item(string path) { if (!string.IsNullOrWhiteSpace(path)) Items.Add(path.Trim()); return this; }

    /// <summary>Creatures that live in this room, as AddSpawn.</summary>
    public MazeCell Spawn(string path, int count = 1) { if (!string.IsNullOrWhiteSpace(path) && count > 0) Spawns.Add((path.Trim(), count)); return this; }

    /// <summary>A hidden item, found by search, as a room's HideItem.</summary>
    public MazeCell Hide(string id, string path, int difficulty, string names, string foundLine)
    {
        Hidden.Add((id ?? "", (path ?? "").Trim(), difficulty, names ?? "", foundLine ?? ""));
        return this;
    }

    /// <summary>The opening dir of this cell is one-way on purpose: its neighbour has no way back. because says why, for whoever reads the file.</summary>
    public MazeCell OneWay(string dir, string because = "") { OneWays[Dir(dir)] = because ?? ""; return this; }

    /// <summary>The opening dir is closed, with this line for whoever tries it (as BlockExit).</summary>
    public MazeCell Block(string dir, string message) { Blocks[Dir(dir)] = message ?? ""; return this; }

    /// <summary>No fighting in this room (a maze is never Safe as a whole).</summary>
    public MazeCell Safe() { IsSafe = true; return this; }
}

namespace LesMudOS.Mudlib
{
    /// <summary>The numbers of a maze's openings, under the namespace a maze file names with `using LesMudOS.Mudlib;` (the Maze class has them too).</summary>
    public static class MazeOpenings
    {
        public const int North = 1, East = 2, South = 4, West = 8, Up = 16, Down = 32;
    }
}
