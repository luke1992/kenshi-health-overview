using System.Numerics;
using HarmonyLib;
using Meitou.Data.Ui;
using Meitou.Game;
using Meitou.Game.Host.Input;
using Meitou.Game.Ui;
using Meitou.Game.Ui.Hud;
using Meitou.Game.Ui.Kit;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Combat;

namespace HealthOverview;

/// <summary>
/// The health window of the Meitou interface: every character by its body parts, and the picked one's wounds and implants with the orders for its care.
/// </summary>
sealed class HealthWindow(ModContext context)
{
    #region Opening

    /// <summary>
    /// The window's id.
    /// </summary>
    const string WindowId = "health";

    /// <summary>
    /// Keeps the ids of this window's widgets apart from the game's.
    /// </summary>
    const uint Scope = 0x484F_0000u;

    static readonly ulong SearchId = KitMotion.Id(Scope + 1);
    static readonly ulong CrewScrollId = KitMotion.Id(Scope + 2);
    static readonly ulong DetailScrollId = KitMotion.Id(Scope + 3);

    /// <summary>
    /// The game's canvas the panels are drawn on, taken as it draws them: the mods' own has no lists or text boxes.
    /// </summary>
    static KitCanvas? s_canvas;

    PlayerInterface? _player;

    /// <summary>
    /// Registers the window and what opens it: Ctrl+U and a button under the jobs in the command dock.
    /// </summary>
    public void Register()
    {
        var draw = AccessTools.Method(typeof(ModHudHost), nameof(ModHudHost.DrawOpenPanels))
            ?? throw new MissingMethodException(nameof(ModHudHost), nameof(ModHudHost.DrawOpenPanels));
        context.Harmony.Patch(draw, new HarmonyMethod(typeof(HealthWindow), nameof(TakeCanvas)));

        context.MeitouUi.AddPanel(WindowId, new(Text.Of("HEALTH"), 1240, 680), (_, _, r) => Draw(r));
        context.MeitouUi.AddFieldAction(WindowId, Text.Of("Care"), _ => context.Interface.IsWindowOpen(WindowId), _ => Toggle(),
            Text.Of("Wounds and implants of all characters"));
        context.AddKeyAction("toggle", "Health Overview", _ => Toggle(), Binding.Of(Key.U).With(KeyModifiers.Ctrl));
    }

    static void TakeCanvas(KitCanvas canvas) => s_canvas = canvas;

    void Toggle()
    {
        if (context.Interface.IsWindowOpen(WindowId)) context.Interface.CloseWindow(WindowId);
        else context.Interface.OpenWindow(WindowId);
    }

    /// <summary>
    /// The game's interface behind the mods' one.
    /// </summary>
    PlayerInterface? Player()
    {
        object? host = context.Interface._hub._host;
        var field = host is null ? null : AccessTools.GetDeclaredFields(host.GetType()).Find(f => f.FieldType == typeof(PlayerInterface));

        return field?.GetValue(host) as PlayerInterface;
    }

    void Say(CharacterId who, CareKind kind, OfferView? offer = null) =>
        _player!.Say(new Care(who, kind, offer?.Record ?? "", offer?.Level ?? 0, offer?.Site ?? "") { Tick = _player.Session.CommandTick });

    #endregion

    #region Window

    static readonly string[] Shows = ["Everyone", "Needs care", "Missing limbs", "Implants"];
    static readonly string[] Orders = ["By squad", "Worst first"];

    string _search = "";
    int _show;
    int _order;
    CharacterId _chosen = CharacterId.None;

    /// <summary>
    /// A character with its health.
    /// </summary>
    sealed record Row(CharacterSnapshot Who, BodyStatus Body, PatientView Health)
    {
        public bool NeedsCare => Health.NeedsCare;

        public bool LacksLimb => Health.Parts.Any(p => p.Part.Limb is LimbState.Stump or LimbState.Crushed);

        public bool HasImplant => Health.Parts.Any(p => p.Part.Limb == LimbState.Replaced);

        /// <summary>
        /// The lower the worse.
        /// </summary>
        public float Worst => MathF.Min(Body.WorstPart, Body.Blood) - (Body.Unconscious ? 10 : 0) - (NeedsCare ? 2 : 0);
    }

    void Draw(UiRect r)
    {
        _player = Player();
        if (s_canvas is not { } canvas || _player is null) return;

        float s = canvas.Scale, pad = 10f * s, gap = 8f * s, side = 340f * s, foot = 28f * s;
        var all = Rows(_player);
        if (all.All(a => a.Who.Id != _chosen)) _chosen = all.OrderBy(a => a.Worst).FirstOrDefault()?.Who.Id ?? CharacterId.None;

        var body = new UiRect(r.X + pad, r.Y + pad, r.Width - pad * 2, r.Height - pad * 2);
        var table = body with { Width = body.Width - side - gap };
        DrawFilters(canvas, table with { Height = 28f * s }, s);
        float top = 36f * s;
        DrawTable(canvas, all, table with { Y = table.Y + top, Height = table.Height - top - foot - gap }, s);
        DrawFoot(canvas, all, new(table.X, body.Y + body.Height - foot, table.Width, foot), s);
        if (all.Find(a => a.Who.Id == _chosen) is { } chosen) DrawDetail(canvas, chosen, new(table.X + table.Width + gap, body.Y, side, body.Height), s);
    }

    static List<Row> Rows(PlayerInterface player)
    {
        var snapshot = player.Session.CurrentSnapshot;
        var health = snapshot.Extra<HealthView>()?.Patients.ToDictionary(p => p.Character) ?? [];
        var rows = new List<Row>();
        foreach (var who in snapshot.Characters)
            if (who is { IsPlayer: true, Body: { Dead: false } body } && who.Faction == player.Viewer.Faction && health.TryGetValue(who.Id, out var its))
                rows.Add(new(who, body, its));

        return rows;
    }

    void DrawFilters(KitCanvas canvas, UiRect r, float s)
    {
        float search = 190f * s, order = 210f * s, gap = 8f * s;
        string typed = MeitouPanelHelpers.DrawSearchBox(canvas, SearchId, SearchId ^ 1, r with { Width = search }, _search, Text.Of("Search"), s);
        var before = (_search, _show, _order);
        _search = typed;
        _show = canvas.SegmentedSwitch(KitMotion.Id(Scope + 4), new(r.X + search + gap, r.Y, r.Width - search - order - gap * 2, r.Height), Shows, _show);
        _order = canvas.SegmentedSwitch(KitMotion.Id(Scope + 5), new(r.X + r.Width - order, r.Y, order, r.Height), Orders, _order);
        if (before != (_search, _show, _order)) canvas.Input.SetScroll(CrewScrollId, 0);
    }

    void DrawFoot(KitCanvas canvas, List<Row> all, UiRect r, float s)
    {
        var needy = all.Where(a => a.NeedsCare).ToArray();
        string text = Text.Of("{1} characters: {2} need care, {3} down, {4} missing a limb", all.Count, needy.Length, all.Count(a => a.Body.Unconscious),
            all.Count(a => a.LacksLimb));
        float button = 230f * s;
        KitParts.DrawText(canvas, text, r with { Width = r.Width - button - 8f * s }, 0, 12f * s, canvas.Tokens.Main);
        if (canvas.ForgedButton(KitMotion.Id(Scope + 6), new(r.X + r.Width - button, r.Y, button, r.Height), Text.Of("Treat everyone who needs it"),
            disabled: needy.Length == 0, fontSize: 11.5f, uppercase: false, tooltip: Text.Of("Sends the nearest medic to each, the worst first")))
            foreach (var row in needy.OrderBy(a => a.Worst)) Say(row.Who.Id, CareKind.Treat);
    }

    #endregion

    #region Table

    /// <summary>
    /// The height of a row and the widths of the columns before the body parts, at scale 1.
    /// </summary>
    const float RowHeight = 25f, NameWidth = 140f, StateWidth = 130f;

    static readonly string[] Heads = ["Blood", "Hunger", "Head", "Chest", "Stomach", "L. arm", "R. arm", "L. leg", "R. leg"];

    /// <summary>
    /// The place of the <paramref name="at"/>th bar in a row.
    /// </summary>
    static UiRect Cell(UiRect row, int at, float s)
    {
        float before = (NameWidth + StateWidth) * s, width = (row.Width - before) / Heads.Length;

        return new(row.X + before + at * width + 1.5f * s, row.Y + 2f * s, width - 3f * s, row.Height - 4f * s);
    }

    void DrawTable(KitCanvas canvas, List<Row> all, UiRect r, float s)
    {
        float head = 20f * s;
        var well = r with { Y = r.Y + head, Height = r.Height - head };
        var titles = KitParts.Inner(well, s) with { Y = r.Y, Height = head };
        KitParts.DrawText(canvas, Text.Of("Condition"), titles with { X = titles.X + NameWidth * s, Width = StateWidth * s }, 0, 11f * s, canvas.Tokens.GreyedBright);
        for (int i = 0; i < Heads.Length; i++)
            canvas.DrawCenteredText(Text.Of(Heads[i]), Cell(titles, i, s) with { Y = r.Y, Height = head }, 11f * s, canvas.Tokens.GreyedBright);

        MeitouPanelHelpers.DrawWarmWell(canvas, well, 4f);
        var lines = Lines(all);
        if (lines.Count == 0) canvas.DrawCenteredText(Text.Of("Nobody here"), well, 12f * s, canvas.Tokens.GreyedBright);
        KitParts.DrawList(canvas, CrewScrollId, well, lines.Count, RowHeight * s, 3f * s, s, (i, row) =>
        {
            if (lines[i].Row is { } who) DrawRow(canvas, who, row, s);
            else KitParts.DrawText(canvas, lines[i].Squad, row, 4f * s, 12f * s, canvas.Tokens.BrassLight);
        });
    }

    /// <summary>
    /// The characters the filters let through, under their squads' names or the worst first.
    /// </summary>
    List<(string Squad, Row? Row)> Lines(List<Row> all)
    {
        var shown = all.Where(a => a.Who.Name.Contains(_search.Trim(), StringComparison.CurrentCultureIgnoreCase) && _show switch
        {
            1 => a.NeedsCare,
            2 => a.LacksLimb,
            3 => a.HasImplant,
            _ => true,
        }).ToList();
        if (_order == 1) return [.. shown.OrderBy(a => a.Worst).ThenBy(a => a.Who.Name, StringComparer.CurrentCulture).Select(a => ("", (Row?)a))];

        var lines = new List<(string, Row?)>();
        var left = shown.ToDictionary(a => a.Who.Id);
        var snapshot = _player!.Session.CurrentSnapshot;
        foreach (var squad in snapshot.PlayerSquads.Concat(snapshot.IndependentSquads))
        {
            var members = new List<Row>();
            foreach (var id in squad.Members)
                if (left.Remove(id, out var member)) members.Add(member);

            Add(squad.Name, members);
        }

        Add(Text.Of("Others"), [.. shown.Where(a => left.ContainsKey(a.Who.Id))]);
        return lines;

        void Add(string squad, List<Row> members)
        {
            if (members.Count == 0) return;

            lines.Add((Text.Of("{1} ({2})", squad, members.Count), null));
            lines.AddRange(members.Select(m => ("", (Row?)m)));
        }
    }

    void DrawRow(KitCanvas canvas, Row row, UiRect r, float s)
    {
        bool over = canvas.Input.Hovers(r), chosen = row.Who.Id == _chosen;
        var fill = chosen ? canvas.Tokens.SelectedFill : over ? UiTokens.Rgba(58, 49, 40, 0.75f) : UiTokens.Rgba(38, 32, 26, 0.6f);
        canvas.Renderer.Rect(r, fill, 3f * s, chosen ? canvas.Tokens.SelectedRim : canvas.Tokens.PlateRimSoft, 1f);
        KitParts.DrawText(canvas, row.Who.Name, r with { Width = (NameWidth - 6f) * s }, 8f * s, 12f * s,
            chosen ? canvas.Tokens.SelectedInk : over ? canvas.Tokens.PaperLight : canvas.Tokens.Main);

        var (word, colour, tip) = Word(row);
        var state = r with { X = r.X + NameWidth * s, Width = (StateWidth - 6f) * s };
        KitParts.DrawText(canvas, word, state, 0, 12f * s, InspectorDock.ResolveLineColour(colour, canvas.Tokens));

        string? hint = canvas.Input.Hovers(state) ? tip : null;
        var health = row.Health;
        float blood = health.Blood / MathF.Max(1, health.Capacity);
        hint = Bar(canvas, Cell(r, 0, s), blood, 0, Whole(health.Blood), health.Robot, s) ? BloodTip(health) : hint;
        if (!health.Robot && Bar(canvas, Cell(r, 1, s), row.Body.Hunger / 3f, 0, Whole(row.Body.Hunger * 100), false, s))
            hint = Text.Of("Hunger: {1} of 300", Whole(row.Body.Hunger * 100));
        foreach (var part in health.Parts)
            if (part.Column >= 0 && DrawPart(canvas, Cell(r, 2 + part.Column, s), part, s)) hint = PartTip(part, health, row.Body.Unconscious);

        var (_, _, clicked, twice, _) = canvas.Input.Interact(KitMotion.Id(Scope + 7, row.Who.Id.ToString()), r, hint);
        if (clicked && _chosen != row.Who.Id)
        {
            _chosen = row.Who.Id;
            canvas.Input.SetScroll(DetailScrollId, 0);
        }

        if (twice) _player!.FocusMember(row.Who.Id, false);
    }

    /// <summary>
    /// The game's own word for a character's health, its colour and what it means.
    /// </summary>
    (string Text, string? Colour, string Tip) Word(Row row)
    {
        var h = row.Health;
        var hud = new HudView(h.Blood, h.Capacity, h.Bleeding, 1, []) { Robot = h.Robot, Fed = h.Fed, KoPoint = h.KoPoint };

        return HudPanels.HealthWord(row.Body, hud, [.. h.Parts.Select(p => p.Part)], null, 0, _player!.FixDyingLabel);
    }

    /// <summary>
    /// A number as the game's medical panel shows it.
    /// </summary>
    static string Whole(float value) => MeitouPanelHelpers.Whole((int)MathF.Floor(value + 0.1f));

    static string BloodTip(PatientView health) => Text.Of(health.Bleeding > 0 ? "{1}: {2} of {3}, bleeding" : "{1}: {2} of {3}",
        health.Robot ? Text.Of("Oil") : Text.Of("Blood"), Whole(health.Blood), Whole(health.Capacity));

    static string PartTip(PartView view, PatientView health, bool unconscious)
    {
        string implant = view.Implant.Length > 0 ? "\n" + ImplantName(view.Implant, view.Level) : "";

        return $"{view.Part.Name}: {Amounts(view.Part)}{implant}\n{TooltipRuntime.PartTip(view.Part, health.KoPoint, unconscious)}";
    }

    static string ImplantName(string name, int level) => Text.Of("{1}, {2}", name, ArmourTooltip.GradeNames[ArmourTooltip.GradeOf(level)]);

    static string Amounts(HealthPartView part)
    {
        if (part.Limb == LimbState.Stump) return Text.Of("lost");

        string text = Text.Of("{1} of {2}", Whole(part.Flesh - part.Stun), Whole(part.Maximum));
        float open = part.Maximum - part.Flesh - part.Bandage;
        if (part.Limb == LimbState.Crushed) text += Text.Of(", crushed");
        if (open >= 1) text += Text.Of(", {1} untreated", Whole(open));
        if (part.Bandage >= 1) text += Text.Of(", {1} bandaged", Whole(part.Bandage));
        if (part.Rig >= 1) text += Text.Of(", splinted");

        return text;
    }

    /// <summary>
    /// Draws a body part's bar; true when the pointer is on it.
    /// </summary>
    static bool DrawPart(KitCanvas canvas, UiRect r, PartView view, float s)
    {
        var part = view.Part;
        if (part.Limb is LimbState.Stump or LimbState.Crushed)
        {
            bool over = canvas.Input.Hovers(r);
            canvas.Renderer.Rect(r, UiTokens.Rgba(74, 24, 17, 0.70f), 3f * s, over ? canvas.Tokens.PaperLight : canvas.Tokens.BadBright with { W = 0.5f }, 1f);
            canvas.DrawCenteredText(part.Limb == LimbState.Stump ? Text.Of("Lost") : Text.Of("Crushed"), r, 11f * s, canvas.Tokens.BadBright);
            return over;
        }

        float max = MathF.Max(1, part.Maximum), health = part.Flesh - part.Stun;
        return Bar(canvas, r, health / max, part.Bandage / max, Whole(health), part.Robotic, s);
    }

    /// <summary>
    /// Draws a bar in the colour of how good it is, blue for robot parts, with the bandaged share behind; true when the pointer is on it.
    /// </summary>
    static bool Bar(KitCanvas canvas, UiRect r, float share, float bandaged, string value, bool robot, float s)
    {
        bool over = canvas.Input.Hovers(r);
        canvas.Renderer.Rect(r, share <= 0 ? UiTokens.Rgba(96, 30, 21, 0.75f) : UiTokens.Rgba(11, 9, 8, 0.55f), 3f * s);
        var colour = share < 0.35f ? UiTokens.Rgba(150, 58, 40, 0.90f) : share < 0.75f ? UiTokens.Rgba(150, 112, 48, 0.80f)
            : robot ? UiTokens.Rgba(62, 98, 134, 0.80f) : UiTokens.Rgba(92, 108, 54, 0.75f);
        float life = Math.Clamp(share, 0, 1), healing = Math.Clamp(share + bandaged, 0, 1);
        if (bandaged > 0 && healing > life) canvas.Renderer.Rect(r with { Width = r.Width * healing }, UiTokens.Rgba(186, 168, 127, 0.30f), 3f * s);
        if (life > 0) canvas.Renderer.Rect(r with { Width = MathF.Max(3f * s, r.Width * life) }, colour, 3f * s);
        canvas.Renderer.Rect(r, Vector4.Zero, 3f * s, over ? canvas.Tokens.PaperLight : canvas.Tokens.PlateRimSoft, 1f);
        canvas.DrawCenteredText(value, r, 12f * s, share < 0.35f ? canvas.Tokens.SelectedInk : canvas.Tokens.PaperLight);

        return over;
    }

    #endregion

    #region Detail

    void DrawDetail(KitCanvas canvas, Row row, UiRect r, float s)
    {
        float line = 26f * s, gap = 6f * s, half = (r.Width - gap) / 2;
        var (word, colour, tip) = Word(row);
        KitParts.DrawText(canvas, row.Who.Name, r with { Height = line }, 2f * s, 15f * s, canvas.Tokens.PaperLight);
        var state = new UiRect(r.X, r.Y + line, r.Width, 20f * s);
        KitParts.DrawText(canvas, Text.Of("{1}, {2}", word, row.Health.Race), state, 2f * s, 12f * s, InspectorDock.ResolveLineColour(colour, canvas.Tokens));
        canvas.Input.Interact(KitMotion.Id(Scope + 8), state, tip);
        KitParts.DrawText(canvas, Status(row.Health), state with { Y = state.Y + state.Height }, 2f * s, 12f * s,
            row.Health.Last is Outcome.NoMedic or Outcome.NoBed or Outcome.NoImplant or Outcome.Unable ? canvas.Tokens.BadBright : canvas.Tokens.GreyedBright);

        float y = state.Y + state.Height * 2 + 4f * s;
        DrawOrders(canvas, row, new(r.X, y, half, line), half + gap, line + gap, s);
        y += (line + gap) * 2;

        var well = new UiRect(r.X, y, r.Width, r.Y + r.Height - y);
        MeitouPanelHelpers.DrawWarmWell(canvas, well, 4f);
        var lines = DetailLines(canvas, row, s);
        KitParts.DrawList(canvas, DetailScrollId, well, lines.Count, 24f * s, 2f * s, s, (i, at) => lines[i](at));
    }

    void DrawOrders(KitCanvas canvas, Row row, UiRect first, float across, float down, float s)
    {
        var who = row.Who.Id;
        var health = row.Health;
        bool Button(uint id, UiRect at, string text, string tooltip, bool disabled = false) =>
            canvas.ForgedButton(KitMotion.Id(Scope + id), at, text, disabled: disabled, fontSize: 11.5f, uppercase: false, tooltip: tooltip);

        if (Button(9, first, Text.Of("Treat"), row.NeedsCare ? Text.Of("The nearest free character with the right kit treats the wounds") : Text.Of("Nothing to treat"),
            !row.NeedsCare)) Say(who, CareKind.Treat);

        var second = first with { X = first.X + across };
        if (health.Doing == Doing.None)
        {
            if (Button(10, second, Text.Of("Rest until healed"), row.Body.Unconscious ? Text.Of("Unconscious: someone has to carry them to a bed")
                : Text.Of("Lies in the nearest free bed, and gets up once well. Bandage the wounds first: open ones do not heal"), row.Body.Unconscious)) Say(who, CareKind.Rest);
        }
        else if (Button(11, second, health.Doing == Doing.Resting ? Text.Of("Stop resting") : Text.Of("Stop fetching"), Text.Of("Calls it off"))) Say(who, CareKind.Stop);

        if (Button(12, first with { Y = first.Y + down }, Text.Of("Show"), Text.Of("Selects the character and moves the camera there. A double click in the table does too")))
            _player!.FocusMember(who, false);
    }

    static string Status(PatientView health) => health switch
    {
        { Medic.Length: > 0 } => Text.Of("{1} is treating", health.Medic),
        { Doing: Doing.Resting } => Text.Of("Resting until healed"),
        { Doing: Doing.Fetching } => Text.Of("Fetching an implant"),
        _ => health.Last switch
        {
            Outcome.NoMedic => Text.Of("Nobody near is free and has the right kit"),
            Outcome.NoBed => Text.Of("No free bed"),
            Outcome.Rested => Text.Of("Rested and well"),
            Outcome.Fitted => Text.Of("Implant fitted"),
            Outcome.NoImplant => Text.Of("The implant is gone or does not fit"),
            Outcome.Stopped => Text.Of("Called off"),
            Outcome.Unable => Text.Of("Cannot go now"),
            _ => "",
        },
    };

    /// <summary>
    /// The lines under the orders: the body parts with what is on them, then the implants for the missing limbs.
    /// </summary>
    List<Action<UiRect>> DetailLines(KitCanvas canvas, Row row, float s)
    {
        var lines = new List<Action<UiRect>>();
        void Line(string text, Vector4 colour, float inset = 4f) => lines.Add(r => KitParts.DrawText(canvas, text, r, inset * s, 12f * s, colour));

        foreach (var part in row.Health.Parts)
        {
            lines.Add(r => DrawDetailPart(canvas, part, row, r, s));
            if (part.Implant.Length > 0) Line(ImplantName(part.Implant, part.Level), canvas.Tokens.BrassLight, 14f);
        }

        foreach (var lost in row.Health.Parts.Where(p => p.Part.Limb == LimbState.Stump))
        {
            Line("", canvas.Tokens.Main);
            Line(Text.Of("Implants for {1}", lost.Part.Name), canvas.Tokens.BrassLight);
            var offers = row.Health.Offers.Where(o => o.Limb == lost.Column - Columns.FirstLimb).ToArray();
            if (offers.Length == 0) Line(Text.Of("None in your storages near here"), canvas.Tokens.GreyedBright, 14f);
            foreach (var offer in offers) lines.Add(r => DrawOffer(canvas, offer, row, r, s));
        }

        return lines;
    }

    static void DrawDetailPart(KitCanvas canvas, PartView part, Row row, UiRect r, float s)
    {
        float name = 110f * s, bar = 62f * s;
        KitParts.DrawText(canvas, part.Part.Name, r with { Width = name }, 4f * s, 12f * s, canvas.Tokens.Main);
        DrawPart(canvas, new(r.X + name, r.Y + 2f * s, bar, r.Height - 4f * s), part, s);
        string open = Wounds(part.Part);
        KitParts.DrawText(canvas, open, new(r.X + name + bar + 8f * s, r.Y, r.Width - name - bar - 8f * s, r.Height), 0, 11f * s, canvas.Tokens.GreyedBright);
        canvas.Input.Interact(KitMotion.Id(Scope + 13, part.Part.Id), r, canvas.Input.Hovers(r) ? PartTip(part, row.Health, row.Body.Unconscious) : null);
    }

    /// <summary>
    /// What is wrong with a part, in short.
    /// </summary>
    static string Wounds(HealthPartView part)
    {
        if (part.Limb == LimbState.Stump) return "";

        float open = part.Maximum - part.Flesh - part.Bandage;
        return open >= 1 ? Text.Of("{1} untreated", Whole(open)) : part.Bandage >= 1 ? Text.Of("healing")
            : part.Wear >= 1 ? Text.Of("{1} worn", Whole(part.Wear)) : "";
    }

    void DrawOffer(KitCanvas canvas, OfferView offer, Row row, UiRect r, float s)
    {
        float button = 56f * s;
        string where = offer.Site.Length == 0 ? Text.Of("carried") : Text.Of("{1} m", offer.Metres);
        string text = Text.Of("{1} x{2}, {3}", ImplantName(offer.Name, offer.Level), offer.Count, where);
        KitParts.DrawText(canvas, text, r with { Width = r.Width - button - 6f * s }, 14f * s, 12f * s, canvas.Tokens.Main);
        if (canvas.ForgedButton(KitMotion.Id(Scope + 14, $"{offer.Record}:{offer.Level}:{offer.Limb}"), new(r.X + r.Width - button, r.Y + 1f * s, button, r.Height - 2f * s),
            offer.Site.Length == 0 ? Text.Of("Put on") : Text.Of("Fetch"), disabled: row.Body.Unconscious || row.Health.Doing == Doing.Fetching, fontSize: 11f,
            uppercase: false, tooltip: text)) Say(row.Who.Id, CareKind.Fetch, offer);
    }

    #endregion
}
