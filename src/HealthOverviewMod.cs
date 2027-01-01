using Meitou.Modding;
using Meitou.Simulation;

namespace HealthOverview;

/// <summary>
/// The mod's entry point.
/// </summary>
public sealed class HealthOverviewMod : IMod
{
    /// <inheritdoc/>
    public void Initialize(ModContext context)
    {
        context.AddSystem("bases", _ => new ColonyWindow.BasesSystem(), SystemAnchor.End);
        context.RegisterSnapshotExtra("bases", new ColonyWindow.BasesViewCodec());
        context.AddSystem("health", _ => new HealthSystem(), SystemAnchor.End);
        context.RegisterCommand("care", new CareCodec(), (world, command) => world.Players.SeatOf(command) is not null);
        context.RegisterSnapshotExtra("health", new HealthViewCodec());
        new HealthWindow(context).Register();
    }
}
