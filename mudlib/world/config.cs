// @inherit /std/world

/// <summary>
/// The world configuration of the demo world (docs/GAMES.md, "The world configuration"): the settings the engine reads from the world.
/// A game has its own /world/config; every field not set keeps the engine's default (/std/world). This demo world is the Town: four files
/// under /domains/town, one calling (/classes/adventurer) and one skill (/skills/second_wind).
/// </summary>
public class WorldConfig : World
{
    public override void Create()
    {
        SetCredits("The LesMudOS demo authors", from: "the engine's demo world", note: "an example world for builders");
        GameName = "the LesMudOS demo world";
        WorldName = "the Town";
        StartRoom = "/domains/town/square";
        RespawnText = "You wake on the cobblestones of the square, bruised but alive. Someone has helped themselves to {lost} of your gold.\n";
        Preload = new List<string> { "/domains/town/square" };
        LostPropertyText = "The tavern keeper hands you a bundle: your belongings, kept safe while the town was shut.\n";
    }
}
