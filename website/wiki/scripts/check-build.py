"""Check every local page, resource and fragment of the built Starlight site."""
import argparse
from collections import Counter
from html.parser import HTMLParser
import json
from pathlib import Path
from urllib.parse import unquote, urljoin, urlsplit

ROOT = Path(__file__).resolve().parents[1]
DOMAIN = "cultist.yycoding.cc"


class Contents(HTMLParser):
    def __init__(self):
        super().__init__()
        self.ids = set()
        self.links = []
        self.language = None
        self.duplicates = set()

    def handle_starttag(self, tag, attrs):
        values = dict(attrs)
        if tag == "html":
            self.language = values.get("lang")
        if name := values.get("id"):
            if name in self.ids:
                self.duplicates.add(name)
            self.ids.add(name)
        if tag in ("a", "img", "link", "script"):
            url = values.get("href" if tag in ("a", "link") else "src")
            if url and not url.startswith(("data:", "mailto:", "tel:")):
                self.links.append(url)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", default="/wiki")
    parser.add_argument("--dist", type=Path, default=ROOT / "dist")
    args = parser.parse_args()
    base = "/" + args.base.strip("/") + "/"
    files = {p.relative_to(args.dist).as_posix() for p in args.dist.rglob("*") if p.is_file()}
    pages = {}
    errors = []
    counts = Counter()
    links = 0
    for file in sorted(f for f in files if f.endswith(".html")):
        parsed = Contents()
        parsed.feed((args.dist / file).read_text(encoding="utf-8"))
        parsed.close()
        pages[file] = parsed
        if parsed.duplicates:
            errors.append((file, "Duplicate ids", sorted(parsed.duplicates)))
        if file == "404.html":
            continue
        expected = "en" if file.startswith("en/") else "zh-CN"
        if expected != parsed.language:
            errors.append((file, "Language", parsed.language))
        counts[expected] += 1
        if expected == "zh-CN" and "en/" + file not in files:
            errors.append((file, "Missing English equivalent"))
        if expected == "en" and file[3:] not in files:
            errors.append((file, "Missing Chinese equivalent"))

    for file, parsed in pages.items():
        current = "https://" + DOMAIN + base + file.removesuffix("index.html")
        for href in parsed.links:
            url = urlsplit(urljoin(current, href))
            if url.hostname == "yycoding.cc" and url.path.startswith("/cultist"):
                errors.append((file, "Deprecated domain", href))
            if url.hostname != DOMAIN:
                continue
            if not url.path.startswith(base):
                if url.path not in ("/", "/updates/", "/wiki/", "/wiki/en/"):
                    errors.append((file, "Unexpected path", href))
                continue
            target = unquote(url.path[len(base):])
            if not target or target.endswith("/"):
                target += "index.html"
            links += 1
            if target not in files:
                errors.append((file, "Broken link", href))
            elif url.fragment and target in pages and unquote(url.fragment) not in pages[target].ids:
                errors.append((file, "Missing anchor", href))
    for required in ("pagefind/pagefind.js", "pagefind/pagefind-entry.json", "sitemap-index.xml"):
        if required not in files:
            errors.append((required, "Missing asset"))

    data = json.loads((ROOT / "src/data/release.json").read_text(encoding="utf-8"))
    entries = 0
    for key in "books paintings influences tools lore societies marks pools followers spirits".split():
        for row in data[key]:
            entries += 1
            for prefix in ("", "en/"):
                path = f"{prefix}entries/{key}/{row['id']}/index.html"
                if path not in pages:
                    errors.append((path, "Missing entry"))
    print(f"{entries} entries per language, {dict(counts)}, {links} local references, {len(errors)} errors")
    if errors:
        for issue in errors[:18]:
            print(*issue)
        raise SystemExit(1)


if __name__ == "__main__":
    main()
