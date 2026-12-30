using System.Numerics;
using Meitou.Data.Gameplay.Ai;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.FirstAid;
using Meitou.Simulation.Items;
using Meitou.Simulation.Production;

namespace HealthOverview;

/// <summary>
/// Sends the nearest medic to a patient, by the game's own first aid orders. Serial phases only.
/// </summary>
static class Medics
{
    /// <summary>
    /// The game's care orders with the kit each takes from the medic's own things.
    /// </summary>
    static readonly (TaskType Row, int Kit)[] Orders =
    [
        (TaskType.FirstAidOrder, ItemInfo.FirstAidKitFunction), (TaskType.FirstAidRobot, ItemInfo.RobotKitFunction),
        (TaskType.SplintOrder, ItemInfo.SplintKitFunction),
    ];

    /// <summary>
    /// Whether a care order is what the character does now.
    /// </summary>
    public static bool Treats(CharacterCold cold) => cold.OrderQueue.Front is { } order && Orders.Any(o => o.Row == order.Row);

    /// <summary>
    /// Sends medics for all the patient needs; answers the first one's slot, or -1 when nobody can help.
    /// </summary>
    public static int Send(World world, int patient, CharacterCold cold)
    {
        int first = -1;
        foreach (var (row, kit) in Orders)
        {
            if (!Needs(cold, row) || Nearest(world, patient, cold, kit) is not (>= 0 and var medic)) continue;

            // One already at a patient goes on to this one afterwards.
            var medicCold = world.Characters.Cold(medic)!;
            var target = world.Characters.IdOf(patient);
            if (!medicCold.OrderQueue.Any(o => o.Row == row && o.Target == target))
                world.GiveOrder(world.Characters.IdOf(medic), row, target: target, queued: Treats(medicCold));
            if (first < 0) first = medic;
        }

        return first;
    }

    /// <summary>
    /// Whether a medic with the right kit would find anything to do.
    /// </summary>
    public static bool Needs(CharacterCold cold) => Orders.Any(o => Needs(cold, o.Row));

    /// <summary>
    /// Whether the patient needs a care order, by the tests of the game's own menu.
    /// </summary>
    static bool Needs(CharacterCold cold, TaskType row)
    {
        if (cold is not { Medical: { Dead: false } medical, Race: { } race }) return false;
        if (row == TaskType.SplintOrder) return medical.NeedsSplint(race, 50);

        float capacity = MathF.Max(1, MedicalState.BloodCapacity(race, cold.Stats?.Strength ?? 50, medical.HasStatsObject, medical.ScaleK, medical.ScaleZ));
        var (organic, robot) = medical.FirstAidNeeds(race, capacity, medical.ExtraBloodLoss);

        return (row == TaskType.FirstAidRobot ? robot : organic) > MedicalState.AidNeedFloor;
    }

    /// <summary>
    /// The nearest character of the patient's faction that has the kit and is free to act, within the game's job range; the patient itself when
    /// nobody else can.
    /// </summary>
    static int Nearest(World world, int patient, CharacterCold cold, int kit)
    {
        var table = world.Characters;
        var at = table.Next[patient].Position;
        int best = -1;
        float nearest = ProductionSystem.JobRangeSq;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (slot == patient || table.Cold(slot) is not { DiedTick: < 0, Animal: null } medic) continue;
            if (world.Players.OfCharacter(medic) is not { } faction || faction != world.Players.OfCharacter(cold) || !Can(medic, kit)) continue;

            float distance = Vector3.DistanceSquared(table.Next[slot].Position, at);
            if (distance < nearest) (best, nearest) = (slot, distance);
        }

        return best >= 0 ? best : Can(cold, kit) ? patient : -1;
    }

    static bool Can(CharacterCold medic, int kit) =>
        medic is { Race: not null, Stats: not null, InCombat: false, IsImprisoned: false } && medic.Carrying.IsNone && !CharacterFacts.Down(medic)
            && FirstAidSystem.HasWorkingArm(medic) && FirstAidSystem.OwnKit(medic, kit) is not null;
}
