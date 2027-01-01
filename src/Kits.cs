using Meitou.Simulation;
using Meitou.Simulation.Items;
using Meitou.Simulation.Player;

namespace HealthOverview;

/// <summary>
/// The medical kits a player faction has, in its storages and carried.
/// </summary>
static class Kits
{
    /// <summary>
    /// The characters one kit is enough for: below that they are running out.
    /// </summary>
    public const int PeoplePerKit = 4;

    public static KitsView Of(World world, PlayerFaction faction)
    {
        int aid = 0, splint = 0, robot = 0;
        void Count(IEnumerable<ItemInstance> items)
        {
            foreach (var item in items)
            {
                if (item.ItemFunction == ItemInfo.FirstAidKitFunction) aid += item.Quantity;
                else if (item.ItemFunction == ItemInfo.SplintKitFunction) splint += item.Quantity;
                else if (item.ItemFunction == ItemInfo.RobotKitFunction) robot += item.Quantity;
                if (item.Contents is { } bag) Count(bag.Items);
            }
        }

        foreach (var machine in world.Machines.All)
            if (machine.Storage is { } grid && world.Buildings.Find(machine.Site) is { Complete: true } site && site.Owner == faction.Index) Count(grid.Items);

        for (int slot = 0; slot < world.Characters.HighWater; slot++)
            if (world.Characters.Cold(slot) is { DiedTick: < 0, Inventory: { } own } cold && ReferenceEquals(world.Players.OfCharacter(cold), faction)) Count(own.Items);

        return new(faction.Index, aid, splint, robot);
    }
}
