// @inherit /std/skin

/// <summary>
/// The meat of any creature, cut from a corpse with `butcher` (docs/BUILDING.md, "Perishable items"): one object for every beast, like
/// /std/skin, its kind held as the item property "kind" ("/std/meat?p.kind=rabbit"). Its name and value come from the beast table's meat
/// column; a beast with no pieces of meat makes a worthless scrap. Raw meat is perishable: it spoils half an hour after it is cut, real
/// time, and then is "spoiled rabbit meat", worth nothing, taken by no recipe, until it rots away a day later. It cannot be eaten raw.
/// </summary>
public class Meat : Skin
{
    protected override string Part => "meat";

    public Meat()
    {
        SpoilSeconds = 1800;
    }

    private string Kind() => (Name ?? "").EndsWith(" Meat") ? Name!.Substring(0, Name.Length - 5).ToLowerInvariant() : "meat";

    protected override string SpoiledName(string single) => "spoiled " + Kind() + " meat";

    protected override string SpoiledPlural() => "pieces of spoiled " + Kind() + " meat";

    public override string QueryUseRefusal(string verb)
    {
        var spoiled = base.QueryUseRefusal(verb);
        if (spoiled != "") return spoiled;
        return verb == "eat" ? "You would rather cook it first." : "";
    }
}
