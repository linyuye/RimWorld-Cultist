"""Import Wiki reference data and art from the v0.9.7 release checkout."""
from functools import cache
import json
import re
import shutil
import subprocess
import sys
import xml.etree.ElementTree as xml
from pathlib import Path

VERSION = "v0.9.7"
COMMIT = "17502d70ea9382dca65557fe81600144db47efac"
REPO_URL = "https://github.com/linyuye/RimWorld-Cultist"
WIKI = Path(__file__).resolve().parents[1]
release = Path(sys.argv[1]).resolve()
if subprocess.check_output(["git", "-C", str(release), "rev-parse", "HEAD"], text=True).strip() != COMMIT:
    raise SystemExit(f"Use the {VERSION} release checkout at {COMMIT}.")
if subprocess.check_output(["git", "-C", str(release), "status", "--porcelain"], text=True).strip():
    raise SystemExit("Use a clean release checkout.")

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
data = {"version": VERSION, "release": f"{REPO_URL}/releases/tag/{VERSION}",
        "source": f"{REPO_URL}/tree/{COMMIT}", "societies": societies,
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

output.write_text(json.dumps(data, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")

# Starlight uses individual content entries for navigation, language switching, and Pagefind.
sections = {"societies": societies, "tools": items["tools"], "lore": items["lore"],
            "followers": followers, "spirits": spirits, "pools": pools, "marks": marks}
for language in ("zh", "en"):
    locale_root = WIKI / "src/content/docs" / ("en" if language == "en" else "")
    for group, entries in sections.items():
        folder = locale_root / "entries" / group
        folder.mkdir(parents=True, exist_ok=True)
        for entry in entries:
            root = "../../../../" if language == "zh" else "../../../../../"
            title = json.dumps(entry["name"][language], ensure_ascii=False)
            identifier = entry["id"]
            body = (
                f"---\ntitle: {title}\n---\n\n"
                f"import Entry from '{root}components/ReferenceEntry.astro';\n\n"
                f'<Entry kind="{group}" id="{identifier}" lang="{language}" />\n'
            )
            (folder / (identifier + ".mdx")).write_text(body, encoding="utf-8")
print(", ".join(f"{group}: {len(entries)}" for group, entries in sections.items()))
