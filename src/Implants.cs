using System.Numerics;
using ColonyWindow;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Items;
using Meitou.Simulation.Population;
using Meitou.Simulation.Production;

namespace HealthOverview;

/// <summary>
/// Finds implants for missing limbs, in a character's pack and in its faction's storages within the game's job range, and puts them on. Serial phases
/// only.
/// </summary>
sealed class Implants(World world, PopulationData data)
{
    /// <summary>
    /// World units in the metre the interface shows.
    /// </summary>
    const float UnitsPerMetre = 10;

    /// <summary>
    /// The most offers for a limb.
    /// </summary>
    const int Most = 8;

    /// <summary>
    /// The implants for the character's missing limbs: alike ones as one, from the nearest storage, the best first.
    /// </summary>
    public List<OfferView> Offers(int slot, CharacterCold cold)
    {
        var offers = new List<OfferView>();
        if (cold.Medical is not { Dead: false } medical || !Enumerable.Range(0, 4).Any(limb => Missing(medical, limb))) return offers;

        var from = world.Characters.Next[slot].Position;
        foreach (var limb in Found(slot, cold).GroupBy(f => f.Limb).OrderBy(g => g.Key))
            offers.AddRange(limb.GroupBy(f => (f.Item.Record, f.Item.Level))
                .Select(alike =>
                {
                    var near = alike.First();
                    int count = alike.Where(f => f.Site == near.Site).Sum(f => f.Item.Quantity);

                    return new OfferView(limb.Key, near.Item.Record, near.Item.ShownName(), near.Item.Level, count, near.Site,
                        near.Site.Length == 0 ? 0 : (int)(Vector3.Distance(near.At, from) / UnitsPerMetre));
                })
                .OrderByDescending(o => o.Level).ThenBy(o => o.Metres).ThenBy(o => o.Record, StringComparer.Ordinal).Take(Most));

        return offers;
    }

    static bool Missing(MedicalState medical, int limb) => medical.LimbPart(limb) is { Limb: LimbState.Stump };

    /// <summary>
    /// Every implant the character can put on now: its own first, then the storages' from the nearest.
    /// </summary>
    IEnumerable<(int Limb, ItemInstance Item, Inventory Grid, string Site, Vector3 At)> Found(int slot, CharacterCold cold)
    {
        foreach (var grid in new[] { cold.Inventory, cold.Inventory?.Backpack?.Contents })
            foreach (var item in grid?.Items ?? [])
                if (InventoryCommands.IsGridSection(item.Section) && LimbFor(item, cold) is >= 0 and var limb) yield return (limb, item, grid!, "", default);

        foreach (var store in Stores(slot, cold))
            foreach (var item in store.Storage!.Items)
                if (LimbFor(item, cold) is >= 0 and var limb) yield return (limb, item, store.Storage, store.Site, store.Position);
    }

    /// <summary>
    /// The missing limb an item is for; -1 when it is no implant (the game keeps cut-off limbs and stumps under the same type), the limb is there, or the
    /// race cannot have it.
    /// </summary>
    int LimbFor(ItemInstance item, CharacterCold cold) =>
        item.Type == FcsRecordType.LimbReplacement && data.Items.Limb(item.Record) is { LimbSlot: >= 0 and <= 3 and var limb }
            && data.Db.Find(item.Record) is { } record && LimbReplacement.IsProsthetic(record) && Missing(cold.Medical!, limb)
            && item.WearableBy(cold.Race?.StringId, cold.Animal is not null) ? limb : -1;

    /// <summary>
    /// The faction's open storages in range, nearest first, of its own base alone when it has one. One the player forbids taking from is left alone.
    /// </summary>
    IEnumerable<Machine> Stores(int slot, CharacterCold cold)
    {
        var from = world.Characters.Next[slot].Position;

        return world.Machines.All
            .Where(m => m is { Storage: not null, Closed: false } && m.TakePriority != StoragePriority.Forbidden
                && world.Buildings.Find(m.Site) is { Complete: true } site
                && (site.Owner == cold.Faction || world.Players.OfCharacter(cold)?.Index == site.Owner)
                && Vector3.DistanceSquared(m.Position, from) < ProductionSystem.JobRangeSq && Bases.Serves(world, cold, m.Site))
            .OrderBy(m => Vector3.DistanceSquared(m.Position, from)).ThenBy(m => m.Site, StringComparer.Ordinal);
    }

    /// <summary>
    /// Takes one implant from where it is and puts it on; false, with everything as it was, when it is gone or does not fit.
    /// </summary>
    public bool Fit(int slot, CharacterCold cold, Care wanted)
    {
        var found = Found(slot, cold).FirstOrDefault(f => f.Site == wanted.Site && f.Item.Record == wanted.Implant && f.Item.Level == wanted.Level);
        if (found.Item is not { } item) return false;

        bool whole = item.Quantity == 1;
        var (section, x, y) = (item.Section, item.X, item.Y);
        var unit = whole ? item : item.WithQuantity(1);
        if (whole) found.Grid.Items.Remove(item);
        else item.Quantity--;

        if (LimbSurgery.Fit(world, data, world.Characters.IdOf(slot), unit)) return true;

        (item.Section, item.X, item.Y) = (section, x, y);
        if (whole) found.Grid.Items.Add(item);
        else item.Quantity++;

        return false;
    }
}
