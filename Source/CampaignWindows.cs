using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace Cultist;

public sealed class FoundingWindow : Window
{
    public override bool CausesMessageBackground() => true;

    private readonly Campaign campaign;
    private readonly CultPathDef[] paths;
    private readonly Dictionary<Aspect, string> gearByAspect;
    private Aspect? chosenPersonal;
    private CultPathDef selected;
    private Vector2 scroll;
    private Vector2 detailScroll;

    public FoundingWindow(Campaign campaign)
    {
        this.campaign = campaign;
        paths = DefDatabase<CultPathDef>.AllDefsListForReading.Where(p => p.playable).ToArray();
        gearByAspect = DefDatabase<ThingDef>.AllDefsListForReading
            .Select(def => (def, gear: def.GetModExtension<AffinityGear>()))
            .Where(pair => pair.gear != null)
            .GroupBy(pair => pair.gear.affinity)
            .ToDictionary(group => group.Key, group => string.Join(" · ", group.Select(pair => pair.def.LabelCap)));
        selected = paths.FirstOrDefault(p => p.aspect == campaign.GetAspect(campaign.Leader)
            && p.aspect != Aspect.SecretHistories) ?? paths.First(p => p.aspect != Aspect.SecretHistories);
        forcePause = true;
        absorbInputAroundWindow = true;
        closeOnCancel = false;
        closeOnAccept = false;
    }

    public override Vector2 InitialSize => new(Mathf.Min(820f, UI.screenWidth - 24f), Mathf.Min(610f, UI.screenHeight - 24f));

    public override void DoWindowContents(Rect inRect)
    {
        if (campaign.Stage != CampaignStage.Founding || campaign.Leader is not { Dead: false })
        {
            Close();
            return;
        }
        bool society = chosenPersonal != null;
        string header = society
            ? "Cultist.ChooseSocietyPath".Translate(("Cultist.Aspect." + chosenPersonal.Value).Translate())
            : "Cultist.ChooseAspect".Translate();
        float top = Mathf.Max(40f, Text.CalcHeight(header, inRect.width) + 12f);
        Widgets.Label(new Rect(0f, 0f, inRect.width, top), header);

        float left = Mathf.Min(305f, inRect.width * 0.42f);
        var list = new Rect(0f, top, left, inRect.height - top - 54f);
        var view = new Rect(0f, 0f, list.width - 17f, paths.Count(p => society || p.aspect != Aspect.SecretHistories) * 51f);
        Widgets.BeginScrollView(list, ref scroll, view);
        float y = 0f;
        foreach (CultPathDef path in paths)
        {
            if (!society && path.aspect == Aspect.SecretHistories)
                continue;
            string name = society ? path.churchNameKey.Translate() : ("Cultist.Aspect." + path.aspect).Translate();
            var row = new Rect(0f, y, view.width, 47f);
            Widgets.DrawBoxSolid(row, path == selected ? new Color(0.18f, 0.26f, 0.29f) : new Color(0.12f, 0.14f, 0.16f));
            if (path == selected)
                Widgets.DrawBoxSolid(new Rect(0f, y, 3f, row.height), AspectBadgeUI.ColorFor(path.aspect));
            Widgets.DrawHighlightIfMouseover(row);
            var icon = ContentFinder<Texture2D>.Get("Cultist/Icons/Aspect_" + path.aspect);
            GUI.DrawTexture(new Rect(10f, y + 6f, 35f, 35f), icon, ScaleMode.ScaleToFit);
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(new Rect(54f, y, row.width - 60f, row.height), name.Truncate(row.width - 60f));
            Text.Anchor = TextAnchor.UpperLeft;
            if (Widgets.ButtonInvisible(row))
            {
                selected = path;
                detailScroll = Vector2.zero;
            }
            y += 51f;
        }
        Widgets.EndScrollView();

        float x = left + 14f;
        var area = new Rect(x, top, inRect.width - x, list.height);
        DrawPreview(area);
        if (society && Widgets.ButtonText(new Rect(0f, inRect.yMax - 38f, left - 16f, 36f),
            "Cultist.Founding.Back".Translate()))
        {
            selected = CultPathDef.ForAspect(chosenPersonal.Value);
            chosenPersonal = null;
            scroll = detailScroll = Vector2.zero;
            return;
        }
        string label = society ? "Cultist.Founding.Found".Translate(selected.churchNameKey.Translate())
            : "Cultist.Founding.Next".Translate(("Cultist.Aspect." + selected.aspect).Translate());
        if (!Widgets.ButtonText(new Rect(x, inRect.yMax - 38f, area.width, 36f), label))
            return;
        if (!society)
        {
            chosenPersonal = selected.aspect;
            scroll = detailScroll = Vector2.zero;
            return;
        }
        campaign.Found(chosenPersonal.Value, selected.aspect);
        Close();
    }

    private void DrawPreview(Rect area)
    {
        Aspect aspect = selected.aspect;
        string name = ("Cultist.Aspect." + aspect).Translate();
        bool society = chosenPersonal.HasValue;
        string art = society ? selected.SocietyCard?.iconPath : DreamTable.InfluenceCard(aspect, 10)?.iconPath;
        Texture2D image = ContentFinder<Texture2D>.Get(art ?? "Cultist/Icons/Aspect_" + aspect);
        string title = society ? selected.churchNameKey.Translate() + " · " + name : name;
        string body;
        if (society)
        {
            string description = selected.FoundingDescription();
            string bonus = selected.societyBonusStat == StatDefOf.ComfyTemperatureMin
                ? GenText.ToStringTemperatureOffset(-selected.baseSocietyBonus * 100f)
                : "+" + selected.baseSocietyBonus.ToStringPercent();
            string precepts = string.Join(" · ", selected.lockedPrecepts.Select(p => p.LabelCap));
            string rank = aspect == Aspect.SecretHistories ? "Cultist.StHydraNoExalted".Translate()
                : "Cultist.Founding.Rank".Translate(name, ("Cultist.Rank." + aspect + ".3").Translate());
            body = description + "\n\n" + "Cultist.Founding.Bonus".Translate(selected.societyBonusStat.LabelCap, bonus)
                + "\n\n" + rank + "\n\n" + "Cultist.Founding.Locked".Translate(precepts);
        }
        else
        {
            string gear = gearByAspect.GetValueOrDefault(aspect, string.Empty);
            body = ("Cultist.AspectDesc." + aspect).Translate() + "\n\n" + "Cultist.Founding.Gear".Translate(gear)
                + "\n\n" + "Cultist.Founding.Growth".Translate();
        }

        float width = area.width - 18f;
        float artSize = Mathf.Min(158f, area.height * 0.36f);
        Text.Font = GameFont.Medium;
        float titleHeight = Text.CalcHeight(title, width);
        Text.Font = GameFont.Small;
        float bodyTop = artSize + titleHeight + 24f;
        float bodyHeight = Text.CalcHeight(body, width);
        Widgets.BeginScrollView(area, ref detailScroll, new Rect(0f, 0f, width, bodyTop + bodyHeight + 5f));
        GUI.DrawTexture(new Rect(0f, 0f, artSize, artSize), image, ScaleMode.ScaleToFit);
        Text.Font = GameFont.Medium;
        GUI.color = new Color(0.95f, 0.83f, 0.56f);
        Widgets.Label(new Rect(0f, artSize + 9f, width, titleHeight), title);
        GUI.color = Color.white;
        Text.Font = GameFont.Small;
        Widgets.Label(new Rect(0f, bodyTop, width, bodyHeight), body);
        Widgets.EndScrollView();
    }
}

public sealed class DreamWindow : Window
{
    public override bool CausesMessageBackground() => true;

    private const float MapWidth = 2048f;
    private const float MapHeight = 1152f;
    private static readonly Vector2[] RingPoints = Enumerable.Range(0, 32).Select(i =>
    {
        float angle = i * (2f * System.MathF.PI / 32f);
        return new Vector2(System.MathF.Cos(angle), System.MathF.Sin(angle));
    }).ToArray();

    private static Texture2D MapTex => ContentFinder<Texture2D>.Get("Cultist/UI/MansusMap", false);

    private readonly Campaign campaign;

    public DreamWindow(Campaign campaign)
    {
        this.campaign = campaign;
        forcePause = true;
        absorbInputAroundWindow = true;
        closeOnCancel = false;
        closeOnAccept = false;
    }

    public override Vector2 InitialSize => new(
        System.MathF.Min(940f, UI.screenWidth - 24f),
        System.MathF.Min(615f, UI.screenHeight - 24f));

    public override void DoWindowContents(Rect inRect)
    {
        int gate = campaign.SelectedDreamGate;
        int maxGate = System.Math.Min(campaign.Marks, 4);
        int region = campaign.SelectedDreamRegion;

        // Header bar
        string header = campaign.Offers is { Count: > 0 }
            ? "Cultist.Mansus.PickCardHeader".Translate(
                ("Cultist.Gate." + gate).Translate(),
                DreamTable.PoolDef(gate, region)?.LabelCap
                    ?? ("Cultist.DreamRegion." + gate + "." + region).Translate().ToString())
            : gate >= 0
                ? "Cultist.Mansus.PickRegionHeader".Translate(("Cultist.Gate." + gate).Translate())
                : "Cultist.Mansus.PickGateHeader".Translate();
        Widgets.Label(new Rect(inRect.x, inRect.y, inRect.width, 28f), header);

        var viewport = new Rect(inRect.x, inRect.y + 32f, inRect.width, inRect.height - 70f);
        Rect mapRect = FitMap(viewport);
        float mapScale = mapRect.width / MapWidth;
        Texture2D map = MapTex;
        if (map != null)
            GUI.DrawTexture(mapRect, map, ScaleMode.StretchToFill);
        else
            Widgets.DrawBoxSolid(mapRect, new Color(0.08f, 0.12f, 0.16f));

        if (campaign.Offers is { Count: > 0 })
        {
            DrawCardFlipOverlay(mapRect, campaign.GetLoreDef(DreamTable.LoreTierFor(gate, region)));
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(new Rect(inRect.x, inRect.yMax - 35f, inRect.width, 35f),
                "Cultist.Dreamwork.CardStatus".Translate(campaign.Memory, campaign.Fear, campaign.Fascination));
            Text.Anchor = TextAnchor.UpperLeft;
            return;
        }

        if (gate < 0)
        {
            for (int g = 0; g < DreamTable.GateCount; g++)
            {
                if (DreamTable.PoolDef(g, 0) is not { } pool)
                    continue;
                bool unlocked = g <= maxGate;
                string label = ("Cultist.Gate." + g).Translate();
                if (DrawMapNode(mapRect, pool, mapScale, label, unlocked, active: false))
                {
                    Campaign.PlayCultistSound("Cultist_Sfx_MansusEnter");
                    campaign.SelectDreamGate(g);
                }
            }
        }
        else
        {
            for (int r = 0; r < DreamTable.RegionCount; r++)
            {
                if (DreamTable.PoolDef(gate, r) is not { } pool)
                    continue;
                if (DrawMapNode(mapRect, pool, mapScale, pool.LabelCap, unlocked: true, active: r == 0))
                    campaign.GenerateOffers(gate, r);
            }

            if (Widgets.ButtonText(new Rect(mapRect.x, inRect.yMax - 32f, 160f, 32f),
                    "Cultist.DreamBack".Translate()))
                campaign.SelectDreamGate(-1);
        }
    }

    private static Rect FitMap(Rect viewport)
    {
        float scale = System.MathF.Min(viewport.width / MapWidth, viewport.height / MapHeight);
        float width = MapWidth * scale;
        float height = MapHeight * scale;
        return new Rect(viewport.center.x - width / 2f, viewport.center.y - height / 2f, width, height);
    }

    private static Rect MapNodeRect(Rect mapRect, MansusPoolDef pool, float mapScale)
    {
        float size = pool.mapDiameter * mapScale;
        float x = mapRect.x + mapRect.width * pool.mapCoords.x;
        float y = mapRect.y + mapRect.height * pool.mapCoords.y;
        return new Rect(x - size / 2f, y - size / 2f, size, size);
    }

    private bool DrawMapNode(Rect mapRect, MansusPoolDef pool, float mapScale, string label,
        bool unlocked, bool active)
    {
        Rect nodeRect = MapNodeRect(mapRect, pool, mapScale);
        Vector2 center = nodeRect.center;
        float radius = nodeRect.width / 2f;
        Vector2 fromCenter = Event.current.mousePosition - center;
        bool hovered = unlocked && Mouse.IsOver(nodeRect)
            && fromCenter.x * fromCenter.x + fromCenter.y * fromCenter.y <= radius * radius;

        Color outline = !unlocked ? new Color(0.40f, 0.48f, 0.56f, 0.75f)
            : hovered || active ? new Color(1f, 0.91f, 0.53f, 1f)
            : new Color(0.95f, 0.85f, 0.57f, 0.9f);
        float stroke = System.MathF.Max(1f, (hovered ? 7f : 4f) * mapScale);
        for (int i = 0; i < RingPoints.Length; i++)
            Widgets.DrawLine(center + RingPoints[i] * radius,
                center + RingPoints[(i + 1) % RingPoints.Length] * radius, outline, stroke);

        Color prev = GUI.color;
        Vector2 textSize = Text.CalcSize(label);
        float pillW = System.MathF.Min(System.MathF.Max(74f, textSize.x + 14f), mapRect.width);
        float pillX = Mathf.Clamp(center.x - pillW / 2f, mapRect.x, mapRect.xMax - pillW);
        float pillY = System.MathF.Min(nodeRect.yMax + 3f, mapRect.yMax - 22f);
        var pillRect = new Rect(pillX, pillY, pillW, 22f);
        Widgets.DrawBoxSolid(pillRect, unlocked ? new Color(0.06f, 0.09f, 0.13f, 0.85f) : new Color(0.08f, 0.08f, 0.09f, 0.65f));
        TextAnchor oldAnchor = Text.Anchor;
        Text.Anchor = TextAnchor.MiddleCenter;
        GUI.color = unlocked ? Color.white : new Color(0.65f, 0.65f, 0.65f);
        Widgets.Label(pillRect, label);
        GUI.color = prev;
        Text.Anchor = oldAnchor;

        bool overLabel = Mouse.IsOver(pillRect);
        if (Mouse.IsOver(nodeRect) || overLabel)
        {
            string tip;
            if (!unlocked)
                tip = "Cultist.Dreamwork.Locked".Translate(pool.gate);
            else if (campaign.SelectedDreamGate < 0)
                tip = string.Join("\n", Enumerable.Range(0, DreamTable.RegionCount)
                    .Select(index => DreamTable.PoolDef(pool.gate, index)?.LabelCap.ToString()));
            else
            {
                var cards = campaign.DreamPool(pool.gate, pool.region);
                ThingDef lore = campaign.GetLoreDef(pool.loreTier);
                tip = "Cultist.Dreamwork.Pool".Translate() + "\n" + string.Join("\n",
                    cards.GroupBy(card => card).Select(group =>
                        $"{group.Count()}/{cards.Count}   {DreamTable.RewardLabel(group.Key, lore)}"));
            }
            TooltipHandler.TipRegion(overLabel ? pillRect : nodeRect, tip);
        }
        return unlocked && ((hovered && Widgets.ButtonInvisible(nodeRect))
            || (overLabel && Widgets.ButtonInvisible(pillRect)));
    }

    private void DrawCardFlipOverlay(Rect mapRect, ThingDef lore)
    {
        Widgets.DrawBoxSolid(mapRect, new Color(0.04f, 0.06f, 0.09f, 0.68f));
        float scale = Mathf.Min(1f, mapRect.width / 798f);
        float cardW = 246f * scale;
        float cardH = Mathf.Min(mapRect.height - 16f, 326f);
        float gap = 20f * scale;
        float totalW = cardW * 3f + gap * 2f;
        float startX = mapRect.x + (mapRect.width - totalW) / 2f;
        float startY = mapRect.y + (mapRect.height - cardH) / 2f;

        TextAnchor oldAnchor = Text.Anchor;
        Color oldColor = GUI.color;
        for (int i = 0; i < campaign.Offers.Count && i < 3; i++)
        {
            bool faceUp = campaign.CardIsVisible(i);
            var cardRect = new Rect(startX + i * (cardW + gap), startY, cardW, cardH);
            bool hovered = Mouse.IsOver(cardRect);

            Color bg = faceUp
                ? (hovered ? new Color(0.22f, 0.20f, 0.14f, 0.96f) : new Color(0.16f, 0.15f, 0.11f, 0.94f))
                : (hovered ? new Color(0.14f, 0.22f, 0.28f, 0.96f) : new Color(0.09f, 0.14f, 0.19f, 0.94f));
            Widgets.DrawBoxSolid(cardRect, bg);
            GUI.color = faceUp ? new Color(0.95f, 0.80f, 0.38f) : new Color(0.45f, 0.78f, 0.86f);
            Widgets.DrawBox(cardRect, 2);
            GUI.color = Color.white;

            Rect inner = cardRect.ContractedBy(12f * scale);
            float artSize = Mathf.Min(130f, Mathf.Min(inner.width * 0.75f, inner.height * 0.41f));
            Rect art = new(inner.center.x - artSize / 2f, inner.y + 6f, artSize, artSize);
            Text.Anchor = TextAnchor.MiddleCenter;
            if (!faceUp)
            {
                GUI.DrawTexture(art, ContentFinder<Texture2D>.Get("Cultist/Dreamwork/mystique"), ScaleMode.ScaleToFit);
                Widgets.Label(new Rect(inner.x, art.yMax, inner.width, inner.yMax - art.yMax - 84f),
                    "Cultist.Mansus.CardFaceDown".Translate());
                if (campaign.CanGlimpse)
                {
                    var peek = new Rect(inner.x, inner.yMax - 74f, inner.width, 32f);
                    TooltipHandler.TipRegion(peek, "Cultist.Dreamwork.GlimpseTip".Translate());
                    if (Widgets.ButtonText(peek, "Cultist.Dreamwork.Glimpse".Translate()))
                        campaign.GlimpseCard(i);
                }
            }
            else
            {
                DreamReward reward = campaign.Offers[i];
                var card = DreamTable.RewardCard(reward);
                Texture2D icon = card == null ? lore.uiIcon : ContentFinder<Texture2D>.Get(card.iconPath);
                GUI.DrawTexture(art, icon, ScaleMode.ScaleToFit);
                string caption = DreamTable.RewardLabel(reward, lore);
                var label = new Rect(inner.x, art.yMax + 3f, inner.width, inner.yMax - art.yMax - 45f);
                if (card != null)
                {
                    float titleHeight = Text.CalcHeight(card.LabelCap, label.width);
                    if (titleHeight + Text.CalcHeight(caption, label.width) + 8f <= label.height)
                    {
                        GUI.color = new Color(1f, 0.85f, 0.52f);
                        Widgets.Label(new Rect(label.x, label.y + 5f, label.width, titleHeight), card.LabelCap);
                        GUI.color = Color.white;
                        label.yMin += titleHeight + 8f;
                    }
                }
                if (Text.CalcHeight(caption, label.width) > label.height)
                    Text.Font = GameFont.Tiny;
                Widgets.Label(label, caption);
                Text.Font = GameFont.Small;
                if (card != null)
                {
                    string tip = card.LabelCap + "\n" + DreamTable.Flavour(card);
                    if (DreamTable.Influence(reward) is { } inf)
                        tip += "\n\n" + DreamworkWindow.DecaySummary(inf.Affinity, inf.Strength);
                    TooltipHandler.TipRegion(new Rect(inner.x, inner.y, inner.width, inner.height - 40f), tip);
                }
            }

            if (Widgets.ButtonText(new Rect(inner.x, inner.yMax - 36f, inner.width, 34f),
                    (faceUp ? "Cultist.Mansus.TakeKnown" : "Cultist.Mansus.FlipHidden").Translate()))
            {
                DreamReward picked = campaign.Offers[i];
                campaign.TakeReward(i);
                if (!faceUp)
                {
                    bool risky = DreamTable.Effect(picked) is DreamReward.Fear or DreamReward.Fascination;
                    Messages.Message("Cultist.Mansus.FlippedResult".Translate(DreamTable.RewardLabel(picked, lore)),
                        risky ? MessageTypeDefOf.NegativeEvent : MessageTypeDefOf.PositiveEvent);
                }
                Close();
                break;
            }
        }
        Text.Anchor = oldAnchor;
        GUI.color = oldColor;
    }
}
