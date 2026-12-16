/// <summary>
/// The register of mazes (docs/BUILDING.md, "A maze"): which paths with no file of their own are rooms. A maze is one file that
/// inherits /std/maze, say /domains/x/warren.cs; its rooms are /domains/x/warren/r1c1, /domains/x/warren/r2c3 and so on, one for every
/// cell of its grid that is not solid rock, and none of them has a file. When the driver is asked to load such a path it asks the master
/// (IMaster.VirtualProgram), and the master asks here: the answer is /std/maze_room for a cell of a maze that loads, and null for
/// everything else, so that every other missing file fails to load exactly as before.
///
/// A path is a cell only if all of these hold: its last part is a cell's name (r2c3, or l2r1c4 in a maze of several levels); the rest of
/// it names a file under /domains (never a wizard's home: sandbox space has no virtual rooms) that loads and inherits /std/maze; and that
/// maze says the cell exists (inside its grid, not 0). Only the master may ask. Blueprint only; it keeps nothing.
/// </summary>
public class Mazes : MudObject
{
    private const string MazeRoom = "/std/maze_room";
    /// <summary>Where a maze may be: the world's own places. Never a wizard's home, /std or /secure.</summary>
    private const string MazeTree = "/domains/";

    /// <summary>The program that makes the room at this path, or null. The master only.</summary>
    public string? VirtualProgram(string path)
    {
        var caller = PreviousObject();
        if (Self.IsClone || caller == null || caller.IsClone || caller.Domain != "" || caller.ProgramPath != "/secure/master") return null;
        var maze = MazeOf(path, out var cell);
        return maze != null && maze.Call<bool>("HasCell", cell) ? MazeRoom : null;
    }

    /// <summary>Is this the name of a cell: r{row}c{col} or l{level}r{row}c{col}, each number from 1, with no leading zero?</summary>
    private static bool IsCellName(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 16) return false;
        var i = 0;
        if (name[0] == 'l' && !Number(name, ref i, 'l')) return false;
        return Number(name, ref i, 'r') && Number(name, ref i, 'c') && i == name.Length;
    }

    private static bool Number(string s, ref int i, char letter)
    {
        if (i >= s.Length || s[i] != letter) return false;
        i++;
        if (i >= s.Length || s[i] < '1' || s[i] > '9') return false;
        while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
        return true;
    }

    /// <summary>The maze a cell's path belongs to, loaded, and the cell's name; null if the path cannot be a cell of a maze.</summary>
    private ObjectRef? MazeOf(string path, out string cell)
    {
        cell = "";
        if (string.IsNullOrEmpty(path) || path.Contains("..") || path.Contains("//")) return null;
        var slash = path.LastIndexOf('/');
        if (slash <= 0) return null;
        cell = path.Substring(slash + 1);
        var mazePath = path.Substring(0, slash);
        if (!IsCellName(cell) || !mazePath.StartsWith(MazeTree, StringComparison.Ordinal) || mazePath.Length <= MazeTree.Length) return null;
        ObjectRef maze;
        try { maze = LoadObject(mazePath); }
        catch (MudRuntimeException) { return null; } // no such file, or a maze that does not compile: no rooms
        if (maze.IsClone || maze.Domain != "" || !maze.Call<bool>("IsMaze")) return null;
        return maze;
    }
}
