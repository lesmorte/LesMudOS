// @inherit /std/thing

/// <summary>
/// A faction's own book of who has done what for it: whoever reads it finds their exact standing with that faction. A game's file inherits it, sets
/// FactionId, the name and the description, and a room of the faction puts it out with MoveObject(CloneObject(...), Self).
/// </summary>
public class ReputationLedger : Thing
{
    /// <summary>The faction whose book it is (a file in /factions).</summary>
    protected string FactionId = "";
    /// <summary>What a reader finds who is not in it.</summary>
    protected string NotEntered = "You turn the pages, and do not find your name.";

    public override void Create()
    {
        Name = "ledger";
        ShortDesc = "a ledger on a stand";
        LongDesc = "A heavy book, ruled in columns: names, and what each is thought to be worth. You could {cmd}read{/} it, and look for your own.";
        Ids.AddRange(new[] { "ledger", "book", "stand" });
    }

    /// <summary>`read ledger` (the player's read command asks for this).</summary>
    public string? QueryReadText()
    {
        var line = LoadObject("/secure/factions").Call<string>("ExactText", ThisPlayer()?.Call<string>("QueryName") ?? "", FactionId, "them") ?? "";
        return (line == "" ? NotEntered : "You find your own name, and what is written beside it.\n" + line) + "\n";
    }
}
