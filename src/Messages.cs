using System.Diagnostics.CodeAnalysis;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Network;

namespace HealthOverview;

/// <summary>
/// What <see cref="Care"/> asks for.
/// </summary>
public enum CareKind : byte
{
    /// <summary>
    /// The nearest medic that can treats the character: first aid, repairs and splints, whatever it needs.
    /// </summary>
    Treat,

    /// <summary>
    /// The character lies in a bed until it is well.
    /// </summary>
    Rest,

    /// <summary>
    /// The character fetches an implant and puts it on.
    /// </summary>
    Fetch,

    /// <summary>
    /// The character stops resting or fetching.
    /// </summary>
    Stop,
}

/// <summary>
/// Orders care for a character of the giver's faction; for <see cref="CareKind.Fetch"/> also the implant: its record, level and storage (empty: the
/// character's own pack).
/// </summary>
[method: SetsRequiredMembers]
public sealed record Care(CharacterId Character, CareKind Kind, string Implant = "", int Level = 0, string Site = "") : SimCommand, IPausedCommand;

/// <summary>
/// What a character is doing for its health by this mod's orders.
/// </summary>
public enum Doing : byte
{
    None,
    Resting,
    Fetching,
}

/// <summary>
/// How the last order for a character went.
/// </summary>
public enum Outcome : byte
{
    None,

    /// <summary>
    /// A medic is on its way or at work.
    /// </summary>
    MedicSent,

    /// <summary>
    /// Nobody near who is free to act has the kit it takes.
    /// </summary>
    NoMedic,

    /// <summary>
    /// No free bed it may use.
    /// </summary>
    NoBed,

    /// <summary>
    /// It rested until it was well.
    /// </summary>
    Rested,

    /// <summary>
    /// The implant is on.
    /// </summary>
    Fitted,

    /// <summary>
    /// The implant is gone or does not fit.
    /// </summary>
    NoImplant,

    /// <summary>
    /// Another order, a fight, or no way there.
    /// </summary>
    Stopped,

    /// <summary>
    /// It is down, carried or locked up.
    /// </summary>
    Unable,
}

/// <summary>
/// A body part with its column in the table (<see cref="Columns"/>), and the implant on it (empty: none).
/// </summary>
public sealed record PartView(HealthPartView Part, int Column, string Implant, int Level);

/// <summary>
/// An implant within reach for a missing limb (0 left arm, 1 right arm, 2 left leg, 3 right leg): how many alike the nearest storage has, and how far
/// that is; no site for one in the character's own pack.
/// </summary>
public sealed record OfferView(int Limb, string Record, string Name, int Level, int Count, string Site, int Metres);

/// <summary>
/// A character's health.
/// </summary>
public sealed record PatientView(CharacterId Character, string Race, bool Robot, float Blood, float Capacity, float Bleeding, float KoPoint, float Fed,
    IReadOnlyList<PartView> Parts, IReadOnlyList<OfferView> Offers, Doing Doing, Outcome Last, string Medic, bool NeedsCare);

/// <summary>
/// The medical kits of a player faction: first aid kits, splint kits, and repair kits for robots and robotic limbs.
/// </summary>
public sealed record KitsView(int Faction, string Base, int Aid, int Splint, int Robot);

/// <summary>
/// What the mod's window shows, published with each snapshot.
/// </summary>
public sealed record HealthView(IReadOnlyList<PatientView> Patients, IReadOnlyList<KitsView> Kits);

/// <summary>
/// The columns of the body parts.
/// </summary>
public static class Columns
{
    /// <summary>
    /// Head, chest, stomach, left arm, right arm, left leg, right leg.
    /// </summary>
    public const int Count = 7;

    /// <summary>
    /// The first of the four limbs, in the game's limb slot order.
    /// </summary>
    public const int FirstLimb = 3;
}

/// <summary>
/// <see cref="Care"/> between a player's game and a server.
/// </summary>
sealed class CareCodec : ICommandCodec<Care>
{
    /// <inheritdoc/>
    public void Write(BinaryWriter writer, Care command)
    {
        Wire.Write(writer, command.Character);
        writer.Write((byte)command.Kind);
        writer.Write(command.Implant);
        writer.Write(command.Level);
        writer.Write(command.Site);
    }

    /// <inheritdoc/>
    public Care Read(BinaryReader reader, long tick) =>
        new(Wire.ReadCharacter(reader), (CareKind)reader.ReadByte(), reader.ReadString(), reader.ReadInt32(), reader.ReadString()) { Tick = tick };
}

/// <summary>
/// <see cref="HealthView"/> between a server and a player's game.
/// </summary>
sealed class HealthViewCodec : ISnapshotExtraCodec<HealthView>
{
    /// <inheritdoc/>
    public void Write(BinaryWriter writer, HealthView view)
    {
        writer.Write(view.Patients.Count);
        foreach (var p in view.Patients)
        {
            Wire.Write(writer, p.Character);
            writer.Write(p.Race);
            writer.Write(p.Robot);
            writer.Write(p.Blood);
            writer.Write(p.Capacity);
            writer.Write(p.Bleeding);
            writer.Write(p.KoPoint);
            writer.Write(p.Fed);
            writer.Write(p.Parts.Count);
            foreach (var part in p.Parts) Write(writer, part);
            writer.Write(p.Offers.Count);
            foreach (var offer in p.Offers) Write(writer, offer);
            writer.Write((byte)p.Doing);
            writer.Write((byte)p.Last);
            writer.Write(p.Medic);
            writer.Write(p.NeedsCare);
        }

        writer.Write(view.Kits.Count);
        foreach (var kits in view.Kits)
        {
            writer.Write(kits.Faction);
            writer.Write(kits.Base);
            foreach (int number in new[] { kits.Aid, kits.Splint, kits.Robot }) writer.Write(number);
        }
    }

    static void Write(BinaryWriter writer, PartView view)
    {
        var part = view.Part;
        writer.Write(part.Id);
        writer.Write(part.Name);
        writer.Write(part.Flesh);
        writer.Write(part.Stun);
        writer.Write(part.Bandage);
        writer.Write(part.Rig);
        writer.Write(part.Maximum);
        writer.Write(part.Robotic);
        writer.Write((byte)part.Limb);
        writer.Write(part.Vital);
        writer.Write((byte)part.Type);
        writer.Write(part.Wear);
        writer.Write(view.Column);
        writer.Write(view.Implant);
        writer.Write(view.Level);
    }

    static void Write(BinaryWriter writer, OfferView offer)
    {
        writer.Write(offer.Limb);
        writer.Write(offer.Record);
        writer.Write(offer.Name);
        writer.Write(offer.Level);
        writer.Write(offer.Count);
        writer.Write(offer.Site);
        writer.Write(offer.Metres);
    }

    /// <inheritdoc/>
    public HealthView Read(BinaryReader reader) => new(Wire.ReadList(reader, r => new PatientView(Wire.ReadCharacter(r), r.ReadString(), r.ReadBoolean(),
        r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), Wire.ReadList(r, ReadPart), Wire.ReadList(r, ReadOffer),
        (Doing)r.ReadByte(), (Outcome)r.ReadByte(), r.ReadString(), r.ReadBoolean())),
        Wire.ReadList(reader, r => new KitsView(r.ReadInt32(), r.ReadString(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32())));

    static PartView ReadPart(BinaryReader r)
    {
        var part = new HealthPartView(r.ReadString(), r.ReadString(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadBoolean())
        {
            Limb = (LimbState)r.ReadByte(),
            Vital = r.ReadBoolean(),
            Type = (BodyPartType)r.ReadByte(),
            Wear = r.ReadSingle(),
        };

        return new(part, r.ReadInt32(), r.ReadString(), r.ReadInt32());
    }

    static OfferView ReadOffer(BinaryReader r) =>
        new(r.ReadInt32(), r.ReadString(), r.ReadString(), r.ReadInt32(), r.ReadInt32(), r.ReadString(), r.ReadInt32());
}

/// <summary>
/// The parts the codecs share.
/// </summary>
static class Wire
{
    /// <summary>
    /// The longest list read from another machine.
    /// </summary>
    const int MaxList = 4096;

    public static void Write(BinaryWriter writer, CharacterId id)
    {
        writer.Write(id.Slot);
        writer.Write(id.Generation);
    }

    public static CharacterId ReadCharacter(BinaryReader reader) => new(reader.ReadInt32(), reader.ReadInt32());

    public static IReadOnlyList<T> ReadList<T>(BinaryReader reader, Func<BinaryReader, T> read)
    {
        int count = reader.ReadInt32();
        if (count is < 0 or > MaxList) throw new InvalidDataException($"a list of {count}");

        var list = new List<T>(count);
        for (int i = 0; i < count; i++) list.Add(read(reader));

        return list;
    }
}
