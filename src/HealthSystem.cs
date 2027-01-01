using System.Text;
using Meitou.Data.Gameplay.Ai;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Localisation;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Items;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Player;
using Meitou.Simulation.Population;
using Meitou.Simulation.Production;

namespace HealthOverview;

/// <summary>
/// Publishes the health of the players' characters and sees their care orders through. Changed in the serial phases only.
/// </summary>
sealed class HealthSystem : IPausedCommandHandler, ISnapshotSource, IModSaveData, IStateHashed
{
    /// <summary>
    /// The version of the save data's layout.
    /// </summary>
    const int SaveVersion = 1;

    /// <summary>
    /// Ticks between two looks at the characters: half a second of game time.
    /// </summary>
    const int LookEvery = 15;

    /// <summary>
    /// Ticks between two counts of the medical kits: five seconds of game time.
    /// </summary>
    const int CountEvery = 150;

    /// <summary>
    /// The looks for a bed after a load before it gives up: ten seconds of game time.
    /// </summary>
    const int MaxTries = 20;

    /// <summary>
    /// The share of a part's maximum, and of the blood, a rested character has.
    /// </summary>
    const float Well = 0.98f;

    /// <summary>
    /// A character with an order of this mod, or how its last one went.
    /// </summary>
    sealed class Patient
    {
        public Doing Doing;
        public Outcome Last;

        /// <summary>
        /// The medic last sent.
        /// </summary>
        public CharacterId Medic = CharacterId.None;

        /// <summary>
        /// The implant it fetches, and the walk there; null before it set out.
        /// </summary>
        public Care? Implant;
        public OrderEntry? Walk;

        /// <summary>
        /// Whether it comes from a save, which keeps no order to use a bed: a resting one gets it again.
        /// </summary>
        public bool Loaded;

        /// <summary>
        /// The looks for a bed since the load.
        /// </summary>
        public int Tries;
    }

    /// <summary>
    /// By the characters' lasting ids.
    /// </summary>
    readonly SortedDictionary<ulong, Patient> _patients = [];

    /// <summary>
    /// Commands that came while no lasting id could be given (between a save made in pause and the next tick), applied at the next inputs.
    /// </summary>
    readonly List<Care> _waiting = [];

    /// <summary>
    /// The view last published; null when something may have changed since.
    /// </summary>
    HealthView? _view;

    /// <summary>
    /// The kits as last counted; null when that was too long ago.
    /// </summary>
    IReadOnlyList<KitsView>? _kits;

    /// <inheritdoc/>
    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        Care[] all = [.. _waiting, .. commands.OfType<Care>()];
        _waiting.Clear();
        foreach (var command in all) Apply(world, command);

        if (world.Tick % LookEvery == 0) _view = null;
        if (world.Tick % CountEvery == 0) _kits = null;
        SeeThrough(world);
    }

    #region Orders

    void Apply(World world, Care command)
    {
        _view = null;
        if (world.Players.SeatOf(command) is not { } seat || !world.Characters.TryResolveNext(command.Character, out int slot)
            || world.Characters.Cold(slot) is not { DiedTick: < 0 } cold || !seat.Faction.Includes(cold)) return;

        if (cold.LastingId.Value == 0 && !GiveId(world, command.Character))
        {
            _waiting.Add(command);
            return;
        }

        if (!_patients.TryGetValue(cold.LastingId.Value, out var patient)) _patients[cold.LastingId.Value] = patient = new();
        switch (command.Kind)
        {
            case CareKind.Treat when !Medics.Needs(cold):
                patient.Last = Outcome.None;
                break;
            case CareKind.Treat:
                int medic = Medics.Send(world, slot, cold);
                (patient.Last, patient.Medic) = medic < 0 ? (Outcome.NoMedic, CharacterId.None) : (Outcome.MedicSent, world.Characters.IdOf(medic));
                break;
            case CareKind.Rest:
                End(patient, Rest(world, slot, cold));
                if (patient.Last == Outcome.None) patient.Doing = Doing.Resting;
                break;
            case CareKind.Fetch:
                End(patient, Able(cold) ? Outcome.None : Outcome.Unable);
                if (patient.Last == Outcome.None) (patient.Doing, patient.Implant) = (Doing.Fetching, command);
                break;
            case CareKind.Stop when patient.Doing != Doing.None:
                PlayerOrders.Stop(world, slot, cold);
                End(patient, Outcome.Stopped);
                break;
        }
    }

    static void End(Patient patient, Outcome how) => (patient.Doing, patient.Last, patient.Implant, patient.Walk) = (Doing.None, how, null, null);

    static bool GiveId(World world, CharacterId character)
    {
        try
        {
            world.LastingIds.GetOrGive(character);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether the character can walk off for its own care.
    /// </summary>
    static bool Able(CharacterCold cold) =>
        cold is { InCombat: false, IsImprisoned: false, Inventory: not null } && !CharacterFacts.Down(cold);

    /// <summary>
    /// Sends the character to the bed the game's own search finds for it, after the treatment it gives itself; answers what is in the way.
    /// </summary>
    static Outcome Rest(World world, int slot, CharacterCold cold)
    {
        if (!Able(cold)) return Outcome.Unable;

        var bed = cold.InSomething == HeldState.Bed ? world.Fixtures.Find(cold.InWhat ?? "") : world.SystemOf<BedSystem>()?.FindFor(world, slot);
        if (bed is null) return Outcome.NoBed;

        var check = world.GiveOrder(world.Characters.IdOf(slot), TaskType.UseBed, site: bed.Id, point: bed.Position, queued: Medics.Treats(cold));
        return check.Verdict == OrderVerdict.Gone ? Outcome.NoBed : Outcome.None;
    }

    void SeeThrough(World world)
    {
        foreach (var (id, patient) in _patients)
        {
            if (patient.Doing == Doing.None || Resolve(world, id) is not var (slot, cold)) continue;

            var end = patient.Doing == Doing.Resting ? Rested(world, slot, cold, patient) : Fetched(world, slot, cold, patient);
            if (end is not { } how) continue;

            End(patient, how);
            _view = null;
        }
    }

    /// <summary>
    /// Gets the character up once it is well; answers how the rest ended, or null while it lasts. Knocked out it stays in the bed.
    /// </summary>
    static Outcome? Rested(World world, int slot, CharacterCold cold, Patient patient)
    {
        if (patient.Loaded && !CharacterFacts.Down(cold) && cold.OrderQueue.Front is null) return RestAgain(world, slot, cold, patient);

        patient.Loaded &= CharacterFacts.Down(cold);
        if (!patient.Loaded && !cold.OrderQueue.Any(o => o.Row == TaskType.UseBed)) return Outcome.Stopped;
        if (cold.InSomething != HeldState.Bed || CharacterFacts.Down(cold) || !IsWell(cold)) return null;

        PlayerOrders.Stop(world, slot, cold);
        return Outcome.Rested;
    }

    /// <summary>
    /// Gives a loaded character its bed order again. The beds are not all there in the first moments after a load, so it tries for a while.
    /// </summary>
    static Outcome? RestAgain(World world, int slot, CharacterCold cold, Patient patient)
    {
        if (world.Tick % LookEvery != 0) return null;

        var how = Rest(world, slot, cold);
        if (how == Outcome.NoBed && ++patient.Tries < MaxTries) return null;

        patient.Loaded = false;
        return how == Outcome.None ? null : how;
    }

    /// <summary>
    /// Whether rest has nothing left to heal: a robotic part takes repairs, a stump or a crushed limb never heals.
    /// </summary>
    static bool IsWell(CharacterCold cold)
    {
        if (cold is not { Medical: { } medical, Race: { } race }) return true;

        foreach (var part in medical.Parts)
            if (!part.IsRobotic(race) && part.Limb is not (LimbState.Stump or LimbState.Crushed) && part.Flesh - part.Stun < part.MaxHp * Well) return false;

        return medical.Blood >= Capacity(cold, medical, race) * Well;
    }

    static float Capacity(CharacterCold cold, MedicalState medical, RaceData race) =>
        MathF.Max(1, MedicalState.BloodCapacity(race, cold.Stats?.Strength ?? 50, medical.HasStatsObject, medical.ScaleK, medical.ScaleZ));

    /// <summary>
    /// Walks to the implant and puts it on; answers how that ended, or null while it lasts. The walk is a move order of the game's, so any other
    /// order calls it off.
    /// </summary>
    static Outcome? Fetched(World world, int slot, CharacterCold cold, Patient patient)
    {
        if (patient.Implant is not { } wanted || world.SystemOf<PopulationSystem>()?.Data is not { } data) return Outcome.NoImplant;
        if (!Able(cold)) return Outcome.Unable;

        if (wanted.Site.Length == 0 || Reaches(world, slot, wanted.Site))
        {
            bool fitted = new Implants(world, data).Fit(slot, cold, wanted);
            if (fitted && patient.Walk is not null && ReferenceEquals(cold.OrderQueue.Front, patient.Walk)) PlayerOrders.Stop(world, slot, cold);
            return fitted ? Outcome.Fitted : Outcome.NoImplant;
        }

        if (patient.Walk is not null) return ReferenceEquals(cold.OrderQueue.Front, patient.Walk) ? null : Outcome.Stopped;
        if (ContainerAccess.PlaceOf(world, wanted.Site) is not { } place) return Outcome.NoImplant;

        var from = world.Characters.Next[slot].Position;
        var goal = ContainerAccess.IsMachine(world, wanted.Site) ? world.SystemOf<ProductionSystem>()?.MachineGoal(world, wanted.Site, from)
            : ContainerAccess.WalkSpot(world, wanted.Site, from);
        world.GiveOrder(world.Characters.IdOf(slot), TaskType.MoveCusOrdered, point: goal ?? world.Machines.Find(wanted.Site)?.Position ?? from);
        patient.Walk = cold.OrderQueue.Front;

        return patient.Walk is { Row: TaskType.MoveCusOrdered } ? null : Outcome.Stopped;
    }

    static bool Reaches(World world, int slot, string site) =>
        ContainerAccess.PlaceOf(world, site) is { } place && ContainerAccess.InReach(world, slot, site, world.Characters.Next[slot].Position, place);

    /// <summary>
    /// The character of a lasting id while it is in the world.
    /// </summary>
    static (int Slot, CharacterCold Cold)? Resolve(World world, ulong lasting) =>
        world.LastingIds.Find(new(lasting)) is { IsNone: false } id && world.Characters.TryResolveNext(id, out int slot)
            && world.Characters.Cold(slot) is { DiedTick: < 0 } cold ? (slot, cold) : null;

    #endregion

    #region View

    /// <inheritdoc/>
    public object? Publish(World world) => _view ??= View(world);

    HealthView View(World world)
    {
        var implants = world.SystemOf<PopulationSystem>()?.Data is { } data ? new Implants(world, data) : null;
        var constants = world.SystemOf<BodySystem>()?.Constants;
        var patients = new List<PatientView>();
        for (int slot = 0; slot < world.Characters.HighWater; slot++)
        {
            if (world.Characters.Cold(slot) is not { DiedTick: < 0, Medical: { } medical, Race: { } race } cold || world.Players.OfCharacter(cold) is null) continue;

            var patient = _patients.GetValueOrDefault(cold.LastingId.Value);
            float ko = constants is null || cold.Stats is not { } stats ? 0 : MedicalState.KoPoint(constants, stats.ScaledToughness);
            bool medicAtWork = patient?.Last == Outcome.MedicSent && world.Characters.TryResolveNext(patient.Medic, out int medic)
                && world.Characters.Cold(medic) is { } its && Medics.Treats(its);
            patients.Add(new(world.Characters.IdOf(slot), race.Name, race.IsRobot, medical.Blood, Capacity(cold, medical, race), medical.Bleeding, ko, medical.Fed,
                Parts(medical, race), implants?.Offers(slot, cold) ?? [], patient?.Doing ?? Doing.None,
                patient?.Last == Outcome.MedicSent && !medicAtWork ? Outcome.None : patient?.Last ?? Outcome.None,
                medicAtWork ? world.ShownName(patient!.Medic, ShownPlace.Notice) : "",
                Medics.Needs(cold)));
        }

        return new(patients, _kits ??= [.. world.Players.Factions.SelectMany(f => Kits.Of(world, f))]);
    }

    /// <summary>
    /// The body parts, each in its column; those of an animal with other parts take the columns left.
    /// </summary>
    static List<PartView> Parts(MedicalState medical, RaceData race)
    {
        var parts = new List<PartView>();
        var free = Enumerable.Range(0, Columns.Count).ToList();
        foreach (var part in medical.Parts.OrderBy(p => p.Template.LimbSlot < 0 ? 0 : 1))
        {
            int limb = part.Template.LimbSlot;
            int wanted = limb >= 0 ? Columns.FirstLimb + limb : part.Template.Type == BodyPartType.Head ? 0 : free.Find(c => c is 1 or 2);
            if (!free.Remove(wanted))
            {
                wanted = free.Count > 0 ? free[^1] : -1;
                free.Remove(wanted);
            }

            var view = new HealthPartView(part.Template.StringId, ShownText.Record(part.Template.StringId, part.Template.Name), part.Flesh, part.Stun,
                part.Bandage, part.Rig, part.MaxHp, part.IsRobotic(race))
            {
                Limb = part.Limb,
                Vital = part.Template.Vital,
                Type = part.Template.Type,
                Wear = part.Wear,
            };
            var item = part.ReplacementItem;
            parts.Add(new(view, wanted, part.Limb == LimbState.Replaced ? item?.ShownName() ?? part.Replacement?.Name ?? "" : "", item?.Level ?? 0));
        }

        return parts;
    }

    #endregion

    #region Save and hash

    /// <inheritdoc/>
    public void Write(Stream stream)
    {
        using var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        var busy = _patients.Where(p => p.Value.Doing != Doing.None).ToArray();
        writer.Write(SaveVersion);
        writer.Write(busy.Length);
        foreach (var (id, patient) in busy)
        {
            writer.Write(id);
            writer.Write((byte)patient.Doing);
            writer.Write(patient.Implant?.Implant ?? "");
            writer.Write(patient.Implant?.Level ?? 0);
            writer.Write(patient.Implant?.Site ?? "");
        }
    }

    /// <inheritdoc/>
    public void Read(Stream stream)
    {
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        int version = reader.ReadInt32();
        if (version != SaveVersion) throw new InvalidDataException($"Health Overview save data of version {version}; this mod reads {SaveVersion}");

        _patients.Clear();
        (_view, _kits) = (null, null);

        // One fetching sets out again from where it stands.
        for (int left = reader.ReadInt32(); left > 0; left--)
        {
            ulong id = reader.ReadUInt64();
            var doing = (Doing)reader.ReadByte();
            var implant = new Care(CharacterId.None, CareKind.Fetch, reader.ReadString(), reader.ReadInt32(), reader.ReadString());
            _patients[id] = new() { Loaded = true, Doing = doing, Implant = doing == Doing.Fetching ? implant : null };
        }
    }

    /// <inheritdoc/>
    public void Hash(ref StateHasher hasher)
    {
        foreach (var (id, patient) in _patients)
        {
            hasher.Add(id);
            hasher.Add((int)patient.Doing);
        }
    }

    #endregion
}
