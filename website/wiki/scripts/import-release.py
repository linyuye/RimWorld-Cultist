"""Build the bilingual reference index from the same definitions RimWorld loads."""
import argparse
from collections import Counter
from functools import cache
from hashlib import sha256
import json
import re
import shutil
import subprocess
import xml.etree.ElementTree as xml
from pathlib import Path

VERSION = "v0.10.0"
REPO_URL = "https://github.com/linyuye/RimWorld-Cultist"
WIKI = Path(__file__).resolve().parents[1]
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('checkout', type=Path)
parser.add_argument('--preview', action='store_true', help='Import a development build without a public release link')
args = parser.parse_args()
release = args.checkout.resolve()
if not args.preview:
    def git(*args):
        return subprocess.check_output(["git", "-C", str(release), *args], text=True).strip()

    if git("status", "--porcelain") or VERSION not in git("tag", "--points-at", "HEAD").splitlines():
        raise SystemExit(f"Use a clean checkout tagged {VERSION}, or explicitly pass --preview.")

campaign = release / "1.7/Defs/Campaign"
locales = {key: release / "Languages" / folder for key, folder in
           [("zh", "ChineseSimplified"), ("en", "English")]}
strings = {}
for lang, path in locales.items():
    strings[lang] = {}
    for file in sorted((path / "Keyed").glob("*.xml")):
        for entry in xml.parse(file).getroot():
            if entry.text:
                strings[lang][entry.tag] = entry.text

def keyed(key):
    return {lang: entries[key] for lang, entries in strings.items()}

def defs(filename, tag):
    return xml.parse(campaign / filename).getroot().findall(tag)

@cache
def chinese_defs(group):
    return {
        entry.tag: entry.text
        for path in (locales["zh"] / "DefInjected" / group).glob("*.xml")
        for entry in xml.parse(path).getroot()
        if entry.text
    }

def labels(item, group):
    key = item.findtext("defName") + ".label"
    en = item.findtext("label")
    return {"en": en, "zh": chinese_defs(group).get(key, en)}

def aspect(name):
    return {"id": name, **keyed("Cultist.Aspect." + name)}

def percentage(value):
    return round(float(value) * 100)

doctrines = xml.parse(locales["zh"] / "DefInjected/PreceptDef/Cultist_Church.xml").getroot()
en_doctrines = {
    item.findtext("defName"): item.findtext("label")
    for file in (release / "1.7/Defs").rglob("Cultist_Church.xml")
    for item in xml.parse(file).getroot().findall("PreceptDef")
}
societies = []
for item in defs("Cultist_Paths.xml", "Cultist.CultPathDef"):
    name = item.findtext("churchNameKey")
    a = item.findtext("aspect")
    doctrine = item.findtext("lockedPrecepts/li")
    societies.append({
        "id": a.lower(), "aspect": aspect(a), "name": keyed(name),
        "doctrine": {"zh": doctrines.findtext(doctrine + ".label"), "en": en_doctrines[doctrine]},
        "stat": item.findtext("societyBonusStat"),
        "bonus": percentage(item.findtext("baseSocietyBonus")),
        "legacyBonus": percentage(item.findtext("returnedSocietyBonus")),
        "promotion": int(item.findtext("promotionInfluenceCost")),
    })

rites = [{
    "name": labels(item, "Cultist.CultistRiteDef"),
    "starter": item.findtext("starterUnlocked") == "true",
    "slots": [slot for slot in ("Lore", "Tool", "Influence", "Assistant", "Sacrifice")
              if item.findtext("allow" + slot) == "true"],
    "consumed": [slot for slot in ("Lore", "Influence", "Sacrifice")
                 if item.findtext(("allow" if slot == "Sacrifice" else "consume") + slot) == "true"],
    "backlash": percentage(item.findtext("backlashModifier")),
} for item in defs("Cultist_Rites.xml", "Cultist.CultistRiteDef")]

languages = {item.findtext("defName"): labels(item, "Cultist.AncientLanguageDef")
             for item in defs("Cultist_Languages.xml", "Cultist.AncientLanguageDef")}
spirits = [{
    "id": re.sub(r"(?<=[a-z])(?=[A-Z])", "-", item.findtext("defName").removeprefix("Cultist_Summon_")).lower(),
    "sprite": item.findtext("pawnKindDef").removeprefix("Cultist_PawnKind_") + "_south.png",
    "language": languages.get(item.findtext("taughtLanguage")),
    "name": labels(item, "Cultist.SummonSpiritDef"),
    "requirements": [{"aspect": aspect(req.findtext("aspect")), "points": int(req.findtext("amount"))}
                     for req in item.findall("requiredAspects/li")],
    "days": float(item.findtext("durationDays")),
    "backlash": percentage(item.findtext("baseBacklashChance")),
} for item in defs("Cultist_Summons.xml", "Cultist.SummonSpiritDef")]

pools = [{
    "id": item.findtext("defName").removeprefix("Cultist_Mansus_").replace("_", "-").lower(),
    "gate": int(item.findtext("gate")),
    "tier": int(item.findtext("loreTier", "1")),
    "name": labels(item, "Cultist.MansusPoolDef"),
    "rewards": [keyed("Cultist.Reward." + reward.text) for reward in item.findall("rewards/li")],
    "unique": keyed("Cultist.Reward." + unique) if (unique := item.findtext("uniqueOnceReward")) else None,
} for item in defs("Cultist_Mansus.xml", "Cultist.MansusPoolDef")]

followers = []
for item in defs("Cultist_NamedFollowers.xml", "Cultist.CultistNamedFollowerDef"):
    group = "Cultist.CultistNamedFollowerDef"
    localization = chinese_defs(group)
    prefix = item.findtext("defName")
    followers.append({
        "id": item.findtext("sourceId"),
        "name": labels(item, group),
        "aspect": aspect(item.findtext("affinity")),
        "gender": item.findtext("fixedGender"),
        "portrait": item.findtext("iconPath"),
        "disciple": {"zh": localization[prefix + ".discipleLabel"], "en": item.findtext("discipleLabel")},
        "exalted": {"zh": localization[prefix + ".exaltedLabel"], "en": item.findtext("exaltedLabel")},
    })

items = {"tools": [], "lore": []}
for filename in ("Cultist_RitualMaterials.xml", "Cultist_AspectTools.xml", "Cultist_AspectLore.xml"):
    for item in defs(filename, "ThingDef"):
        if item.get("Abstract") == "True" or not item.findtext("defName"):
            continue
        material = item.find("comps/li[@Class='Cultist.RitualMaterialProperties']")
        if material is None:
            continue
        a = material.findtext("aspect", "Lantern")
        tier = int(material.findtext("loreTier", "0"))
        points = int(material.findtext("toolLight", "0"))
        if not (tier or points) or (points and not item.findtext("defName").endswith("Ready")):
            continue
        group = "lore" if tier else "tools"
        items[group].append({
            "id": a.lower() + "-" + str(tier or points // 4),
            "name": labels(item, "ThingDef"), "aspect": aspect(a),
            "tier": tier or points // 4, "points": tier * 2 or points,
            "marketValue": item.findtext("statBases/MarketValue"),
            "texture": item.findtext("graphicData/texPath"),
        })

marks = [{
    "id": "mark-" + item.findtext("number"), "number": int(item.findtext("number")),
    "name": labels(item, "Cultist.MarkDef"),
    "description": {
        "en": item.findtext("description"),
        "zh": chinese_defs("Cultist.MarkDef")[item.findtext("defName") + ".description"],
    }
} for item in defs("Cultist_Marks.xml", "Cultist.MarkDef")]

assert len(societies) == 9 and len(rites) == 5 and len(spirits) == 11 and len(pools) == 15
data = {"version": VERSION, "preview": args.preview,
        "release": "/updates/" if args.preview else f"{REPO_URL}/releases/tag/{VERSION}",
        "source": REPO_URL if args.preview else f"{REPO_URL}/tree/{VERSION}", "societies": societies,
        "rites": rites, "spirits": spirits, "pools": pools, "followers": followers, "marks": marks, **items,
        "gates": [keyed(f"Cultist.Gate.{i}") for i in range(5)]}
output = WIKI / "src/data/release.json"
output.parent.mkdir(parents=True, exist_ok=True)
art = WIKI / "public/art"
(art / "aspects").mkdir(parents=True, exist_ok=True)
shutil.copyfile(release / "website/assets/hero.webp", art / "hero.webp")
shutil.copyfile(release / "website/assets/favicon.svg", WIKI / "public/favicon.svg")
textures = release / "1.7/Textures/Cultist"
shutil.copyfile(textures / "UI/MansusMap.png", art / "mansus.png")
for society in societies:
    name = society["aspect"]["id"]
    shutil.copyfile(textures / f"Icons/Aspect_{name}.png", art / "aspects" / f"{name}.png")

for group, entries, image_key in (("tools", items["tools"], "texture"),
                                   ("lore", items["lore"], "texture"),
                                   ("followers", followers, "portrait")):
    target = art / group
    target.mkdir(exist_ok=True)
    for entry in entries:
        if entry[image_key]:
            source = textures.parent / (entry[image_key] + ".png")
            if source.is_file():
                shutil.copyfile(source, target / (entry["id"] + ".png"))
                entry["image"] = f"art/{group}/{entry['id']}.png"

target = art / "spirits"
target.mkdir(exist_ok=True)
for spirit in spirits:
    image = textures / "Summons" / spirit["sprite"]
    if image.is_file():
        shutil.copyfile(image, target / (spirit["id"] + ".png"))
        spirit["image"] = f"art/spirits/{spirit['id']}.png"


# Copy each distinct sprite once. Different editions often share one cover.
sprite_dir = art / "cards"
sprite_dir.mkdir(exist_ok=True)

@cache
def sprite(path):
    content = (textures.parent / (path + ".png")).read_bytes()
    dest = sprite_dir / (sha256(content).hexdigest()[:20] + ".png")
    if not dest.exists() or dest.read_bytes() != content:
        dest.write_bytes(content)
    return f"art/cards/{dest.name}"

def flavour(text):
    # Keep the story. Bracketed card-game instructions don't apply to RimWorld.
    plain = re.split(r"[\[【]", text, maxsplit=1)[0]
    return re.sub(r"</?(?:i|b|color)(?:=[^>]*)?>", "", plain).strip().replace("\\n", "\n")

def description(item, group="ThingDef"):
    key = item.findtext("defName") + ".description"
    return {"zh": flavour(chinese_defs(group)[key]), "en": flavour(item.findtext("description", ""))}

def numbers(item, fields):
    return {field: int(item.findtext(field)) for field in fields.split()}

def slug(thing):
    value = thing.removeprefix("Cultist_").replace("_", "-").lower()
    assert re.fullmatch("[a-z0-9-]+", value), value
    return value

morland, = defs("Cultist_Morland.xml", "Cultist.MorlandDef")
stock = Counter(row.text for row in morland.findall("stock/li"))
shop = numbers(morland, "price offerCount refreshDays orderIntervalHours")
shop.update(total=sum(stock.values()), titles=len(stock))
books = []
notes = {}
for file in ("Cultist_ClassicBooks.xml", "Cultist_BooksBase.xml"):
    for item in defs(file, "ThingDef"):
        props = item.find("comps/li[@Class='Cultist.CultistBookProperties']")
        if props is None:
            continue
        key = item.findtext("defName")
        note = props.findtext("readingKey")
        if note:
            notes[note] = {locale: flavour(text) for locale, text in keyed(note).items()}
        choices = [child.text for child in props.findall("grantsAspect") + props.findall("alternateAspects/li")]
        assert bool(choices) == bool(props.findtext("grantsLoreTier"))
        tier = int(props.findtext("grantsLoreTier", "0"))
        if choices:
            rite = item.find("comps/li[@Class='Cultist.RitualMaterialProperties']")
            assert int(rite.findtext("loreTier")) == tier and rite.findtext("aspect") == choices[0], key
        books.append({
            "id": slug(key), "name": labels(item, "ThingDef"), "description": description(item),
            "image": sprite(item.findtext("graphicData/texPath")), "note": note,
            "stock": stock[key], "requires": props.findtext("requiredLanguage"),
            "teaches": props.findtext("teachesLanguage"), "skill": props.findtext("studySkill"),
            "xp": int(props.findtext("studyExperience", "0")), "value": int(item.findtext("statBases/MarketValue")),
            "ticks": int(props.findtext("readWorkTicks", "600")), "aspects": choices, "tier": tier,
            "strength": int(props.findtext("grantsInfluenceStrength", "0")),
            "vault": min(4, int(props.findtext("siteTier", "0"))),
        })
assert len(books) == 207 and len(notes) == 116 and sum(b["stock"] for b in books) == shop["total"] == 30
assert len({b["id"] for b in books}) == len(books)
assert all(b["requires"] in languages or not b["requires"] for b in books)

rules, = defs("Cultist_Dreamwork.xml", "Cultist.DreamworkDef")
dreamwork = numbers(rules, "canvasCost masterpieceCost artisticSkill masterpiecePower canvasNotoriety "
                            "masterpieceNotoriety studyTicks canvasTicks masterpieceTicks bureauWarningHours")
schools = {row.findtext("aspect"): row for row in rules.findall("schools/li")}
decay = {row.findtext("aspect"): row for row in defs("Cultist_Paths.xml", "Cultist.InfluenceDecayDef")}
catalogue = {card.findtext("sourceId"): card for card in xml.parse(
    release / "1.7/Defs/Catalog/Cultist_Catalog_Influence.xml").getroot()}

def card_info(icon):
    row = catalogue[icon]
    group = "Cultist.CultistCatalogDef"
    return {"name": labels(row, group), "description": description(row, group), "image": sprite(row.findtext("iconPath"))}

cards = []
paintings = []
for item in defs("Cultist_Dreamwork.xml", "ThingDef"):
    mat = item.find("comps/li[@Class='Cultist.RitualMaterialProperties']")
    school = mat.findtext("aspect") if mat is not None else None
    if school:
        assert schools[school].findtext("masterpiece") == item.findtext("defName")
    paintings.append({
        "id": school.lower() if school else "mansus", "aspect": school, "name": labels(item, "ThingDef"),
        "description": description(item), "image": sprite(item.findtext("graphicData/texPath")),
        "points": int(mat.findtext("toolLight")) if mat is not None else 0,
        "beauty": int(item.findtext("statBases/Beauty")), "value": int(item.findtext("statBases/MarketValue"))
    })

for name, school in schools.items():
    path = decay[name]
    steps = [int(n.text) for n in path.findall("tiers/li")][::-1]
    for i, strength in enumerate(steps):
        icon = "influence" + name.lower() + {2: "", 6: "c", 10: "e", 15: "g"}[strength]
        assert any(x.findtext("key") == name.lower() and int(x.findtext("value")) == strength
                   for x in catalogue[icon].findall("aspects/li"))
        cards.append({
            "id": f"{name.lower()}-{strength}", **card_info(icon), "aspect": name, "strength": strength,
            "hours": int(path.findtext("durationHours")), "terminal": path.findtext("terminalRisk"),
            "upgrade": steps[i + 1] if i + 1 < len(steps) else None, "lower": steps[i - 1] if i else None,
            "tier": i + 1, "subvert": [a for a in (school.findtext("subvertTo"), "Knock") if a and a != name],
            "paintingTier": max(1, (dreamwork["masterpiecePower"] - strength + 1) // 2),
        })

effects = {"Memory": "fleeting", "Comfort": "contentment", "Fear": "dread", "Fascination": "fascination"}
for effect, icon in effects.items():
    cards.append({"id": icon, **card_info(icon), "aspect": None, "strength": 0,
                  "hours": 24 if effect in ("Memory", "Comfort") else 36})
results = {}
for row in rules.findall("rewards/li"):
    result = row.findtext("effect")
    target = effects.get(result) if result else row.findtext("aspect").lower() + "-" + row.findtext("strength")
    assert target in {c["id"] for c in cards} or result in ("Lore", "InterpreterNotes")
    key = row.findtext("reward")
    results[key] = {"reward": key, "card": target, "name": keyed("Cultist.Reward." + key)}
for region, row in zip(pools, defs("Cultist_Mansus.xml", "Cultist.MansusPoolDef"), strict=True):
    weights = Counter(x.text for x in row.findall("rewards/li"))
    unique = row.findtext("uniqueOnceReward")
    if unique:
        weights[unique] += 1
    region["outcomes"] = [{**results[name], "weight": count, "once": name == unique}
                          for name, count in weights.items()]
    region["size"] = sum(weights.values())
    region["coords"] = [float(x) for x in row.findtext("mapCoords").strip("()").split(",")]
    region["diameter"] = int(row.findtext("mapDiameter", "108"))
assert len(results) == 44 and len(paintings) == 9 and len(cards) == 36
data.update(books=books, notes=notes, languages=languages, shop=shop, dreamwork=dreamwork,
            paintings=paintings, influences=cards)

output.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

# Starlight uses individual content entries for navigation, language switching, and Pagefind.
sections = {"societies": societies, "tools": items["tools"], "lore": items["lore"],
            "followers": followers, "spirits": spirits, "pools": pools, "marks": marks,
            "books": books, "paintings": paintings, "influences": cards}
for language in ("zh", "en"):
    locale_root = WIKI / "src/content/docs" / ("en" if language == "en" else "")
    for group, entries in sections.items():
        folder = locale_root / "entries" / group
        folder.mkdir(parents=True, exist_ok=True)
        for entry in entries:
            root = "../../../../" if language == "zh" else "../../../../../"
            name = entry["name"][language]
            if group == 'books' and entry['requires']:
                name += ' · ' + languages[entry['requires']][language]
            title = json.dumps(name, ensure_ascii=False)
            component = 'DreamEntry' if group in ('books', 'paintings', 'influences') else 'ReferenceEntry'
            identifier = entry["id"]
            body = (
                f"---\ntitle: {title}\n---\n\n"
                f"import Entry from '{root}components/{component}.astro';\n\n"
                f'<Entry kind="{group}" id="{identifier}" lang="{language}" />\n'
            )
            (folder / (identifier + ".mdx")).write_text(body, encoding="utf-8")
print(", ".join(f"{group}: {len(entries)}" for group, entries in sections.items()))
