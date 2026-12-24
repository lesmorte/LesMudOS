// @inherit /std/room
/// <summary>
/// A room of a maze (docs/BUILDING.md, "A maze"). Never inherited and never written by a builder: the driver makes one for a path that
/// has no file when the register of mazes says the path is a cell (/secure/mazes), names it by that path, and tells it the path before
/// Create (SetupVirtual). It then reads everything from its maze, the file one directory up: short and long description, exits (the
/// neighbouring cells, and the real rooms of the maze's entrances and exits), blocked openings, details, light and what the dark gives,
/// items, creatures and hidden things. It takes its area from the directory of the maze file.
///
/// Updating the maze file rebuilds its loaded rooms (the `update` command); `update` of one of its rooms rebuilds that room.
/// Loaded as itself (/std/maze_room, not under a cell's path) it is an empty room with no exits.
/// </summary>
public class MazeRoom : Room
{
    private string virtualPath = "";
    private string mazePath = "";
    private string cell = "";

    protected override void SetupVirtual(string path) => virtualPath = path ?? "";

    public override void Create()
    {
        if (Self.IsClone || virtualPath == "" || virtualPath != Self.Name)
        {
            ShortDesc = "An empty maze room";
            LongDesc = "Nothing has been made of this room: it belongs to no maze.";
            return;
        }
        var slash = virtualPath.LastIndexOf('/');
        mazePath = virtualPath.Substring(0, slash);
        cell = virtualPath.Substring(slash + 1);
        var maze = LoadObject(mazePath);
        if (!maze.Call<bool>("IsMaze") || !maze.Call<bool>("HasCell", cell))
            throw new MudRuntimeException($"{virtualPath} is not a cell of a maze");

        ResetSeconds = maze.Call<int>("QueryResetSeconds");
        ReadShape(maze);
        Light = maze.Call<int>("QueryLight");
        DarkDesc = maze.Call<string>("QueryDarkDesc") ?? "";
        Safe = maze.Call<bool>("QueryCellSafe", cell);
        foreach (var (direction, message) in maze.Call<Dictionary<string, string>>("QueryCellBlocks", cell) ?? new Dictionary<string, string>())
            if (Exits.ContainsKey(direction)) BlockExit(direction, message);
        foreach (var (names, text) in maze.Call<Dictionary<string, string>>("QueryCellDetails", cell) ?? new Dictionary<string, string>())
            AddDetail(names, text);
        foreach (var hidden in maze.Call<List<List<string>>>("QueryCellHidden", cell) ?? new List<List<string>>())
            if (hidden.Count == 5 && int.TryParse(hidden[2], out var difficulty)) HideItem(hidden[0], hidden[1], difficulty, hidden[3], hidden[4]);
        foreach (var item in maze.Call<List<string>>("QueryCellItems", cell) ?? new List<string>())
            AddSpawn(item);
        foreach (var spawn in maze.Call<List<string>>("QueryCellSpawns", cell) ?? new List<string>())
        {
            var bar = spawn.IndexOf('|');
            if (bar > 0 && int.TryParse(spawn.Substring(0, bar), out var count)) AddSpawn(spawn.Substring(bar + 1), count);
        }
        var credits = (maze.Call<string>("QueryCredits") ?? "").Split('\n');
        if (credits.Length == 4 && credits[0] != "") SetCredits(credits[0], credits[1], credits[2], credits[3]);
        maze.Call("RoomLoaded");
    }

    /// <summary>What the cell's openings decide: the exits, and the text of a cell with none of its own.</summary>
    private void ReadShape(ObjectRef maze)
    {
        ShortDesc = maze.Call<string>("QueryCellShort", cell) ?? "";
        LongDesc = maze.Call<string>("QueryCellLong", cell) ?? "";
        Exits.Clear();
        foreach (var (direction, path) in maze.Call<Dictionary<string, string>>("QueryCellExits", cell) ?? new Dictionary<string, string>())
            Exits[direction] = path;
    }

    /// <summary>A generated maze has taken a new shape (Reshape): this room takes its new openings, and keeps everything that is in it. Only its own maze may say so.</summary>
    public void TakeShape()
    {
        var caller = PreviousObject();
        if (mazePath == "" || caller == null || caller.IsClone || caller.Name != mazePath) return;
        ReadShape(caller);
    }

    /// <summary>The maze file's directory, not the room's own (which is named after the maze and holds no files).</summary>
    protected override string AreaDirectory() => mazePath == "" ? base.AreaDirectory() : mazePath.Substring(0, mazePath.LastIndexOf('/'));

    /// <summary>The maze this room belongs to ("" if none), and its cell's name.</summary>
    public string QueryMaze() => mazePath;
    public string QueryCell() => cell;
}
