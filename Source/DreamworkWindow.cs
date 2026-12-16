using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace Cultist;

public sealed class DreamworkWindow : Window
{
    public override bool CausesMessageBackground() => true;

    private enum Subject { Influence, Fear, Fascination, Memory, Comfort, Canvas, Gallery }
    private sealed record Entry(Subject Subject, string Label, string Status, Texture2D Icon,
        string Flavour, DreamInfluence Input = null, DreamSchool School = null);
    private sealed record Choice(string Label, string Cost, Texture2D Icon, TaggedString Reason, Func<bool> Submit);

    private static readonly Color Gold = new(0.94f, 0.81f, 0.52f);
    private static readonly Color Muted = new(0.72f, 0.76f, 0.79f);
    private static readonly Color Warning = new(1f, 0.63f, 0.47f);
    private readonly Campaign campaign;
    private readonly Pawn actor;
    private readonly Thing altar;
    private readonly PersonalDream dream;
    private readonly List<Thing> supplies;
    private readonly List<Entry> entries = new();
    private readonly List<Choice> choices = new();
    private readonly DreamworkDef rules = DreamworkDef.Rules;
    private Entry selected;
    private Vector2 leftScroll;
    private Vector2 rightScroll;
    private float rightHeight;
    private bool gallery;

    public DreamworkWindow(Campaign campaign, Pawn actor, Thing altar)
    {
        this.campaign = campaign;
        this.actor = actor;
        this.altar = altar;
        dream = campaign.DreamOf(actor);
        supplies = Campaign.NearbyMaterials(actor, altar, rules).ToList();
        forcePause = true;
        doCloseX = true;
        doCloseButton = true;
        absorbInputAroundWindow = true;
        SetPage(false);
    }

    public override Vector2 InitialSize => new(Mathf.Min(920f, UI.screenWidth - 24f),
        Mathf.Min(705f, UI.screenHeight - 24f));

    private static TaggedString AspectName(Aspect aspect) => ("Cultist.Aspect." + aspect).Translate();
    private static Texture2D Icon(CultistCatalogDef card) =>
        ContentFinder<Texture2D>.Get(card?.iconPath ?? "Cultist/Dreamwork/dream");

    private static string TimeLeft(int expiry) =>
        ((Math.Max(0, expiry - Find.TickManager.TicksGame)) / (float)GenDate.TicksPerHour).ToString("0.0");

    internal static string DecaySummary(Aspect aspect, int strength)
    {
        var decay = InfluenceDecayDef.ForAspect(aspect);
        if (decay == null)
            return "Cultist.DreamFade".Translate();
        var steps = decay.tiers.SkipWhile(value => value != strength).Select(value => value.ToString()).ToList();
        steps.Add(decay.terminalRisk switch
        {
            "Fear" => CultistCatalogDef.BySourceId("dread").LabelCap,
            "Fascination" => CultistCatalogDef.BySourceId("fascination").LabelCap,
            _ => "Cultist.DreamFade".Translate()
        });
        return "Cultist.Dreamwork.Decay".Translate(decay.durationHours.ToString("0.#"), string.Join(" → ", steps));
    }

    private void AddState(Subject subject, List<int> expiries, string source)
    {
        if (expiries is not { Count: > 0 })
            return;
        CultistCatalogDef card = CultistCatalogDef.BySourceId(source);
        string crisis = subject is Subject.Fear or Subject.Fascination
            ? campaign.CrisisHoursLeft(actor, subject == Subject.Fear) : null;
        string status = crisis == null
            ? "Cultist.Dreamwork.Expires".Translate(TimeLeft(expiries.Min()))
            : "Cultist.Dreamwork.Urgent".Translate(crisis);
        entries.Add(new Entry(subject, $"{card.LabelCap}  ×{expiries.Count}", status, Icon(card), DreamTable.Flavour(card)));
    }

    private void SetPage(bool showGallery)
    {
        gallery = showGallery;
        leftScroll = Vector2.zero;
        entries.Clear();
        if (gallery)
        {
            foreach (var school in rules.schools)
            {
                ThingDef art = school.masterpiece;
                string status = campaign.HasPainted(school.aspect)
                    ? "Cultist.Dreamwork.Painted".Translate()
                    : "Cultist.Dreamwork.Tool".Translate(AspectName(school.aspect), art.GetCompProperties<RitualMaterialProperties>().toolLight);
                entries.Add(new Entry(Subject.Gallery, art.LabelCap, status, art.uiIcon, art.description, School: school));
            }
        }
        else
        {
            if (dream is { FascinationCrisis: >= 0 } && (dream.DespairCrisis < 0 || dream.FascinationCrisis < dream.DespairCrisis))
                AddState(Subject.Fascination, dream.Fascination, "fascination");
            AddState(Subject.Fear, dream?.Fear, "dread");
            if (entries.Count == 0 || entries[0].Subject != Subject.Fascination)
                AddState(Subject.Fascination, dream?.Fascination, "fascination");
            if (dream != null)
            {
                foreach (DreamInfluence inf in dream.Influences.OrderBy(i => i.Expires))
                {
                    var card = DreamTable.InfluenceCard(inf.Affinity, inf.Strength);
                    string name = card?.LabelCap ?? AspectName(inf.Affinity);
                    string status = "Cultist.Dreamwork.Influence".Translate(AspectName(inf.Affinity),
                        inf.Strength, TimeLeft(inf.Expires));
                    entries.Add(new Entry(Subject.Influence, name, status, Icon(card), DreamTable.Flavour(card), inf));
                }
            }
            AddState(Subject.Memory, dream?.Memory, "fleeting");
            AddState(Subject.Comfort, dream?.Comfort, "contentment");
            int count = supplies.Count(t => t.def == rules.canvas);
            if (count > 0 || campaign.InvestigationDeadline(actor.Map) >= 0)
                entries.Add(new Entry(Subject.Canvas, rules.canvas.LabelCap,
                    "Cultist.Dreamwork.Canvases".Translate(count), rules.canvas.uiIcon, rules.canvas.description));
        }
        Select(entries.FirstOrDefault());
    }

    private void Select(Entry entry)
    {
        selected = entry;
        choices.Clear();
        rightScroll = Vector2.zero;
        rightHeight = 0f;
        if (entry == null)
            return;
        switch (entry.Subject)
        {
            case Subject.Fear:
            case Subject.Fascination:
                bool fear = entry.Subject == Subject.Fear;
                if (fear)
                    AddRelief(AltarAction.RelieveComfort, "contentment", "Cultist.Dreamwork.Soothe");
                else
                    AddRelief(AltarAction.RelieveMemory, "fleeting", "Cultist.Dreamwork.Ground");
                AddRelief(AltarAction.RelieveFear, fear ? "fascination" : "dread", "Cultist.Dreamwork.Balance");
                AddPainting(fear ? DreamworkKind.PaintFear : DreamworkKind.PaintFascination, null);
                break;
            case Subject.Memory:
                AddRelief(AltarAction.RelieveMemory, "fascination", "Cultist.Dreamwork.Ground");
                break;
            case Subject.Comfort:
                AddRelief(AltarAction.RelieveComfort, "dread", "Cultist.Dreamwork.Soothe");
                break;
            case Subject.Canvas:
                if (campaign.InvestigationDeadline(actor.Map) >= 0)
                    AddWork(DreamworkKind.Distract, null, default, "Cultist.Dreamwork.Distract".Translate(),
                        "Cultist.Dreamwork.DistractCost".Translate(), ContentFinder<Texture2D>.Get("Cultist/Dreamwork/mystique"));
                AddWork(DreamworkKind.Recall, null, default, "Cultist.Dreamwork.Recall".Translate(),
                    "Cultist.Dreamwork.RecallCost".Translate(), Icon(CultistCatalogDef.BySourceId("fleeting")));
                break;
            case Subject.Influence:
                AddPainting(DreamworkKind.PaintInfluence, entry.Input);
                if (rules.School(entry.Input.Affinity) != null)
                    AddMasterpiece(entry.Input);
                AddStudies(entry.Input);
                break;
            case Subject.Gallery:
                if (!campaign.HasPainted(entry.School.aspect) && dream != null)
                    foreach (var input in dream.Influences.Where(i => i.Affinity == entry.School.aspect))
                        AddMasterpiece(input);
                break;
        }
    }

    private TaggedString AltarProblem()
    {
        if (altar is not { Spawned: true } || altar.Map != actor.Map || actor.Drafted || altar.IsForbidden(actor)
            || !actor.CanReserveAndReach(altar, PathEndMode.Touch, Danger.Some))
            return "Cultist.Dreamwork.NeedAltar".Translate();
        return TaggedString.Empty;
    }

    private void AddRelief(AltarAction action, string other, string cost)
    {
        var card = CultistCatalogDef.BySourceId(other);
        TaggedString reason = campaign.CanRelieve(actor, action)
            ? AltarProblem() : "Cultist.Dreamwork.Missing".Translate(card.LabelCap);
        choices.Add(new Choice(("Cultist.Altar." + action).Translate(), cost.Translate(), Icon(card), reason,
            () => AltarComp.OrderRite(actor, altar, action)));
    }

    private void AddWork(DreamworkKind kind, DreamInfluence input, Aspect target, string label, string cost, Texture2D icon)
    {
        var work = new DreamworkOrder(kind, dream, input, target, campaign.InvestigationDeadline(actor.Map));
        TaggedString reason = AltarProblem();
        if (reason.NullOrEmpty())
            reason = work.Check(campaign, actor, altar, input, supplies, out _);
        if (work.LoreTier(input) is > 0 and var tier)
            cost += " " + "Cultist.Dreamwork.Book".Translate(AspectName(target), tier);
        choices.Add(new Choice(label, cost, icon, reason, () => campaign.OrderDreamwork(actor, altar, work, input)));
    }

    private void AddStudies(DreamInfluence input)
    {
        if (rules.School(input.Affinity) is not { } school)
            return;
        int strength = DreamworkOrder.NextStrength(input);
        if (strength > 0)
        {
            var icon = Icon(DreamTable.InfluenceCard(input.Affinity, strength));
            if (dream.Influences.Any(i => i != input && i.Affinity == input.Affinity && i.Strength == input.Strength))
                AddWork(DreamworkKind.Combine, input, input.Affinity,
                    "Cultist.Dreamwork.Combine".Translate(AspectName(input.Affinity), strength),
                    "Cultist.Dreamwork.CombineCost".Translate(), icon);
            AddWork(DreamworkKind.Intensify, input, input.Affinity,
                "Cultist.Dreamwork.Intensify".Translate(AspectName(input.Affinity), strength),
                "Cultist.Dreamwork.IntensifyCost".Translate(), icon);
        }
        if (school.subvertTo is { } target)
            AddSubversion(input, target);
        if (input.Affinity != Aspect.Knock)
            AddSubversion(input, Aspect.Knock);
    }

    private void AddSubversion(DreamInfluence input, Aspect target) =>
        AddWork(DreamworkKind.Subvert, input, target,
            "Cultist.Dreamwork.Subvert".Translate(AspectName(target), input.Strength),
            "Cultist.Dreamwork.SubvertCost".Translate(), Icon(DreamTable.InfluenceCard(target, input.Strength)));

    private void AddPainting(DreamworkKind kind, DreamInfluence input)
    {
        string cost = input != null
            ? "Cultist.Dreamwork.PaintCost".Translate(rules.canvasCost, rules.canvasNotoriety)
            : "Cultist.Dreamwork.PaintRisk".Translate(
                CultistCatalogDef.BySourceId(kind == DreamworkKind.PaintFear ? "dread" : "fascination").LabelCap,
                rules.canvasCost, rules.canvasNotoriety);
        AddWork(kind, input, default, "Cultist.Dreamwork.Paint".Translate(),
            cost, rules.canvas.uiIcon);
    }

    private void AddMasterpiece(DreamInfluence input)
    {
        var art = rules.School(input.Affinity).masterpiece;
        AddWork(DreamworkKind.Masterpiece, input, input.Affinity,
            "Cultist.Dreamwork.Create".Translate(art.LabelCap),
            "Cultist.Dreamwork.CreateCost".Translate(AspectName(input.Affinity), input.Strength,
                rules.masterpieceCost, rules.masterpieceNotoriety), art.uiIcon);
    }

    public override void DoWindowContents(Rect rect)
    {
        if (actor is not { Spawned: true, Dead: false } || !campaign.IsMember(actor) || Campaign.Current != campaign)
        {
            Close();
            return;
        }
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(0f, 0f, rect.width - 40f, 34f),
            "Cultist.Dreamwork.Heading".Translate(actor.LabelShortCap).ToString().Truncate(rect.width - 40f));
        Text.Font = GameFont.Small;
        float leftWidth = Mathf.Min(323f, rect.width * 0.38f);
        DrawPageButton(new Rect(0f, 40f, leftWidth * 0.45f - 2f, 32f), false, "Cultist.Dreamwork.Cards".Translate());
        DrawPageButton(new Rect(leftWidth * 0.45f + 2f, 40f, leftWidth * 0.55f - 2f, 32f), true,
            "Cultist.Dreamwork.Gallery".Translate(campaign.MasterpieceCount, rules.schools.Count));
        float rightX = leftWidth + 16f;
        string status = campaign.InvestigationStatus(actor.Map);
        GUI.color = string.IsNullOrEmpty(status) ? Muted : Warning;
        if (string.IsNullOrEmpty(status))
            status = altar == null ? "Cultist.Dreamwork.NeedAltar".Translate()
                : "Cultist.Dreamwork.Stock".Translate(Campaign.RiteRadius, supplies.Where(t => t.def == rules.fabric).Sum(t => t.stackCount));
        Widgets.Label(new Rect(rightX, 43f, rect.width - rightX, 36f), status);
        GUI.color = Color.white;

        float y = 83f;
        float height = rect.height - y - 48f;
        if (selected == null)
        {
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(new Rect(30f, y, rect.width - 60f, height), "Cultist.Dreamwork.Empty".Translate());
            Text.Anchor = TextAnchor.UpperLeft;
            return;
        }
        DrawList(new Rect(0f, y, leftWidth, height));
        DrawDetails(new Rect(rightX, y, rect.width - rightX, height));
    }

    private void DrawPageButton(Rect rect, bool page, string label)
    {
        if (Widgets.ButtonText(rect, label) && gallery != page)
            SetPage(page);
        if (gallery == page)
            Widgets.DrawBoxSolid(new Rect(rect.x, rect.yMax - 3f, rect.width, 3f), Gold);
    }

    private void DrawList(Rect rect)
    {
        const float height = 78f;
        Rect view = new(0f, 0f, rect.width - 18f, entries.Count * height);
        Widgets.BeginScrollView(rect, ref leftScroll, view);
        float y = 0f;
        foreach (var entry in entries)
        {
            Rect row = new(0f, y, view.width, height - 5f);
            Widgets.DrawBoxSolid(row, entry == selected ? new Color(0.18f, 0.26f, 0.29f) : new Color(0.12f, 0.14f, 0.16f));
            if (entry == selected)
                Widgets.DrawBoxSolid(new Rect(0f, y, 3f, row.height), Gold);
            Widgets.DrawHighlightIfMouseover(row);
            GUI.DrawTexture(new Rect(9f, y + 8f, 56f, 56f), entry.Icon, ScaleMode.ScaleToFit);
            float w = row.width - 80f;
            Widgets.Label(new Rect(73f, y + 4f, w, 42f), entry.Label.Truncate(w * 1.7f));
            GUI.color = entry.Subject is Subject.Fear or Subject.Fascination ? Warning : Muted;
            Widgets.Label(new Rect(73f, y + 44f, w, 25f), entry.Status.Truncate(w));
            GUI.color = Color.white;
            TooltipHandler.TipRegion(row, entry.Label + "\n" + entry.Status);
            if (Widgets.ButtonInvisible(row))
                Select(entry);
            y += height;
        }
        Widgets.EndScrollView();
    }

    private void DrawDetails(Rect area)
    {
        var view = new Rect(0f, 0f, area.width - 18f, Mathf.Max(rightHeight, area.height));
        Widgets.BeginScrollView(area, ref rightScroll, view);
        float width = view.width;
        float artSize = gallery ? 144f : 94f;
        GUI.DrawTexture(new Rect(0f, 0f, artSize, artSize), selected.Icon, ScaleMode.ScaleToFit);
        float x = artSize + 14f;
        float y = LabelAt(x, 0f, width - x, selected.Label, Gold, GameFont.Medium);
        y = LabelAt(x, y + 3f, width - x, selected.Flavour, Muted);
        y = Mathf.Max(y, artSize) + 10f;
        if (selected.Input is { } input)
            y = LabelAt(0f, y, width, DecaySummary(input.Affinity, input.Strength), Muted) + 6f;
        if (gallery)
            y = LabelAt(0f, y, width, "Cultist.Dreamwork.MasterRule".Translate(
                AspectName(selected.School.aspect), rules.artisticSkill, rules.masterpiecePower,
                rules.masterpieceCost, selected.School.masterpiece.GetCompProperties<RitualMaterialProperties>().toolLight), Muted) + 10f;
        if (selected.Subject == Subject.Memory)
            y = LabelAt(0f, y, width, "Cultist.Dreamwork.MemoryUse".Translate(), Muted) + 6f;
        if (selected.Subject is Subject.Fear or Subject.Fascination)
        {
            string left = campaign.CrisisHoursLeft(actor, selected.Subject == Subject.Fear);
            if (left != null)
                y = LabelAt(0f, y, width, "Cultist.Dreamwork.Danger".Translate(left, actor.LabelShortCap), Warning) + 6f;
        }
        foreach (Choice choice in choices)
        {
            Widgets.DrawBoxSolid(new Rect(0f, y, width, 1f), new Color(0.3f, 0.32f, 0.35f));
            GUI.DrawTexture(new Rect(0f, y + 8f, 46f, 46f), choice.Icon, ScaleMode.ScaleToFit);
            float innerWidth = width - 56f;
            float buttonHeight = Mathf.Max(32f, Text.CalcHeight(choice.Label, innerWidth - 18f) + 8f);
            bool enabled = choice.Reason.NullOrEmpty();
            y = LabelAt(56f, y + 5f, innerWidth, choice.Cost, Muted);
            if (!enabled)
            {
                y = LabelAt(56f, y + 1f, innerWidth, choice.Reason, Warning);
                GUI.color = Muted;
            }
            bool pressed = Widgets.ButtonText(new Rect(56f, y + 2f, innerWidth, buttonHeight), choice.Label, active: enabled);
            GUI.color = Color.white;
            if (pressed && enabled && choice.Submit())
                Close();
            y += buttonHeight + 9f;
        }
        if (gallery)
            y = DrawSources(selected.School.aspect, y, width);
        rightHeight = y;
        Widgets.EndScrollView();
    }

    private float DrawSources(Aspect aspect, float y, float width)
    {
        y = LabelAt(0f, y, width, "Cultist.Dreamwork.GalleryTip".Translate(), Muted) + 12f;
        y = LabelAt(0f, y, width, "Cultist.Dreamwork.FindInfluence".Translate(AspectName(aspect)), Gold) + 5f;
        foreach (var pool in DefDatabase<MansusPoolDef>.AllDefsListForReading.OrderBy(p => p.gate))
        {
            foreach (var reward in pool.rewards)
            {
                if (DreamTable.Influence(reward) is not { } item || item.Affinity != aspect)
                    continue;
                string destination = "Cultist.Dreamwork.ArtSource".Translate(
                    ("Cultist.Gate." + pool.gate).Translate(), pool.LabelCap, item.Strength);
                if (pool.gate > campaign.Marks)
                    destination += " · " + "Cultist.Dreamwork.Locked".Translate(pool.gate);
                y = LabelAt(0f, y, width, destination, pool.gate > campaign.Marks ? Muted : Color.white) + 4f;
            }
        }
        return y;
    }

    private static float LabelAt(float x, float y, float width, string value, Color color, GameFont font = GameFont.Small)
    {
        Text.Font = font;
        float height = Text.CalcHeight(value, width);
        GUI.color = color;
        Widgets.Label(new Rect(x, y, width, height), value);
        GUI.color = Color.white;
        Text.Font = GameFont.Small;
        return y + height;
    }
}
