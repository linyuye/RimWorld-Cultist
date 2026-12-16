"""Read-only checks for the Cultist dreamwork and book data. Python 3.10+."""
import argparse
from collections import Counter
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET


MOD = Path(__file__).resolve().parents[1]
CAMPAIGN = MOD / "1.7/Defs/Campaign"
BOOK = "comps/li[@Class='Cultist.CultistBookProperties']"
MATERIAL = "comps/li[@Class='Cultist.RitualMaterialProperties']"
ASPECTS = "Lantern Forge Edge Winter Heart Grail Moth Knock SecretHistories".split()


def check(condition, context):
    if not condition:
        raise ValueError(str(context))


def texts(locale):
    entries = {}
    for file in sorted((MOD / "Languages" / locale / "Keyed").glob("*.xml")):
        for item in ET.parse(file).getroot():
            check(item.tag not in entries, (file.name, "duplicate key", item.tag))
            entries[item.tag] = item.text or ""
    return entries


def check_extraction(assets, books, stock, gifts, zh, en):
    def data(name):
        return json.loads((assets / "data" / (name + ".json")).read_text(encoding="utf-8-sig"))

    def fragment(key):
        parts = elements[key]["aspects"]
        return next((a, parts[a.lower()] // 2) for a in ASPECTS if a.lower() in parts)

    elements = {row["id"]: row for row in data("elements")}
    decks = {row["id"]: row["spec"] for row in data("decks")}
    recipes = {k: row for row in data("recipes") if row.get("actionid") == "study"
               for k, n in row.get("requirements", {}).items() if n == 1 and k in books}
    expected_stock = [books[name].findtext("defName") for name in decks["commontomes"]]
    check(expected_stock == stock, "Morland's copies or weights differ")
    check([fragment(k) for k in decks["oneoffrewards"]] == gifts, "Closing gifts differ")
    for image in (MOD / "1.7/Textures/Cultist/Dreamwork").glob("*.png"):
        check(image.read_bytes() == (assets / "media/Sprite" / image.name).read_bytes(), image.name)
    for source, book in books.items():
        props = book.find(BOOK)
        card = elements[source]
        translated = next(iter(card.get("xtriggers", {}).values()), source)
        if translated not in recipes:
            check(source == "locksmithsdream5" and not props.findtext("readingKey"), source)
            continue
        recipe = recipes[translated]
        key = "Cultist.Reading." + translated
        check(key == props.findtext("readingKey"), source)
        for entries, suffix in ((zh, "_zh"), (en, "")):
            expected = recipe["description" + suffix].strip().replace("\r", "").replace("\n", "\\n")
            if translated == "onwhatiscontainedbysilver" and suffix:
                expected = expected.replace("[", "").replace("]", "")
            check(entries[key] == expected, (key, suffix))
        effects = recipe.get("effects", {})
        lang = next((k[4:] for k in card["aspects"] if k.startswith("text") and k != "text"), "")
        taught = next((k[7:] for k,n in effects.items() if k.startswith("scholar") and n > 0), "")
        for field, expected in (("requiredLanguage", lang), ("teachesLanguage", taught)):
            value = props.findtext(field, "").removeprefix("Cultist_Lang_").lower()
            check(value == expected, (source, field, value, expected))
        expected = {fragment(k) for k, n in effects.items() if k.startswith("fragment") and n > 0}
        actual = {(x.text, int(props.findtext("grantsLoreTier"))) for x in
                  props.findall("grantsAspect") + props.findall("alternateAspects/li")}
        check(actual == expected, (source, actual, expected))
    print(f"Source verified: {len(books)} editions, {len(recipes)} reading texts, shop, gifts and sprites.")


def main():
    args = argparse.ArgumentParser(description=__doc__)
    args.add_argument("--assets", type=Path, help="Optional path to the local extracted_assets folder")
    sources = args.parse_args().assets
    for folder in ("About", "1.7/Defs", "Languages"):
        for path in (MOD / folder).rglob("*.xml"):
            ET.parse(path)
    zh, en = texts("ChineseSimplified"), texts("English")
    check(zh.keys() == en.keys(), zh.keys() ^ en.keys())
    for key in zh:
        check(set(re.findall(r"\{(\d+)", zh[key])) == set(re.findall(r"\{(\d+)", en[key])), key)
    print(f"Localization: {len(zh)} matching keys and placeholder sets.")
    shop = ET.parse(CAMPAIGN / "Cultist_Morland.xml").find("Cultist.MorlandDef")
    stock = [x.text for x in shop.findall("stock/li")]
    check(len(stock) == 30 and len(set(stock)) == 26, "Morland stock")
    material_defs = {}
    for name in ("Cultist_RitualMaterials", "Cultist_AspectLore", "Cultist_AspectTools"):
        for definition in ET.parse(CAMPAIGN / (name + ".xml")).findall("ThingDef"):
            if (mat := definition.find(MATERIAL)) is not None:
                material_defs[definition.findtext("defName")] = (
                    mat.findtext("aspect", "Lantern"), int(mat.findtext("loreTier", "0")))
    gifts = [material_defs[x.text] for x in shop.findall("partingGifts/li")]
    check(set(gifts) == {(a,2) for a in ASPECTS[:-1]}, "Closing gifts")
    books = {b.findtext("graphicData/texPath").split("/")[-1]: b
             for b in ET.parse(CAMPAIGN / "Cultist_ClassicBooks.xml").findall("ThingDef")}
    check(len(books) == 203, "Missing or repeated edition")
    count = Counter()
    for code, b in books.items():
        props = b.find(BOOK)
        mat = b.find(MATERIAL)
        check((MOD / "1.7/Textures" / (b.findtext("graphicData/texPath")+".png")).is_file(), code)
        if key := props.findtext("readingKey"):
            check(zh.get(key) and en.get(key), key)
        if teach := props.findtext("teachesLanguage"):
            check(teach != props.findtext("requiredLanguage"), (code, "circular language"))
            count["languages"] += 1
        if props.findtext("grantsAspect"):
            count["lore"] += 1
            check(mat.findtext("aspect") == props.findtext("grantsAspect"), code)
            check(mat.findtext("loreTier") == props.findtext("grantsLoreTier"), code)
        else:
            check(mat is None and not props.findtext("siteTier"), (code, "spurious reward"))
        if props.findall("alternateAspects/li"):
            count["multiple"] += 1
        if props.findtext("siteTier"):
            count["ruins"] += 1
    check(dict(count) == dict(lore=189, languages=12, multiple=15, ruins=179), count)
    rules = ET.parse(CAMPAIGN / "Cultist_Dreamwork.xml").find("Cultist.DreamworkDef")
    rewards = [r.findtext("reward") for r in rules.findall("rewards/li")]
    check(len(rewards) == len(set(rewards)) == 44, "Reward table")
    for row in ET.parse(CAMPAIGN / "Cultist_Mansus.xml").findall("Cultist.MansusPoolDef"):
        for r in row.findall("rewards/li")+row.findall("uniqueOnceReward"):
            check(r.text in rewards and "Cultist.Reward."+r.text in zh, r.text)
    for row in rules.findall("schools/li"):
        school = row.findtext("aspect")
        check(school in ASPECTS[:-1] and row.findtext("subvertTo") != school, school)
    print(f"Books: {dict(count)}. Dream table: {len(rewards)} mappings.")
    if sources:
        check_extraction(sources, books, stock, gifts, zh, en)


if __name__ == "__main__":
    main()
