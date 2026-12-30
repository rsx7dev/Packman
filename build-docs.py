#!/usr/bin/env python3
"""Builds docs.html from the manual on main. Needs pandoc.

    python3 build-docs.py path/to/Packman/docs

Run it after docs/MANUAL.md changes, then commit docs.html and assets/docs/.
"""
import hashlib, pathlib, re, shutil, struct, subprocess, sys

SITE = pathlib.Path(__file__).resolve().parent
REPO = "https://github.com/rsx7dev/Packman/blob/main/"


def main(docs_dir):
    docs = pathlib.Path(docs_dir)
    body = subprocess.run(
        ["pandoc", "-f", "gfm", "-t", "html5", "--no-highlight", "--wrap=none", str(docs / "MANUAL.md")],
        check=True, capture_output=True, text=True).stdout

    # The page has its own title and contents list.
    body = re.sub(r'<h1[^>]*>.*?</h1>', '', body, count=1, flags=re.S)
    body = re.sub(r'<h2 id="contents">.*?(?=<h2 )', '', body, count=1, flags=re.S)

    # Pictures are copied beside the page; links to other repository files go to GitHub.
    (SITE / "assets/docs").mkdir(parents=True, exist_ok=True)
    for name in sorted(set(re.findall(r'src="images/([^"]+)"', body))):
        shutil.copyfile(docs / "images" / name, SITE / "assets/docs" / name)
    # With its size in the markup a picture that loads late does not move the text below it.
    def picture(match):
        width, height = struct.unpack(">II", (docs / "images" / match.group(1)).read_bytes()[16:24])
        return f'loading="lazy" width="{width}" height="{height}" src="assets/docs/{match.group(1)}"'
    body = re.sub(r'src="images/([^"]+\.png)"', picture, body)
    body = re.sub(r'href="\.\./([^"]+)"', lambda m: f'href="{REPO}{m.group(1)}"', body)
    body = re.sub(r'href="([A-Za-z0-9_.-]+\.md)(#[^"]*)?"', lambda m: f'href="{REPO}docs/{m.group(1)}{m.group(2) or ""}"', body)

    # Wide tables scroll inside their own box instead of stretching the page.
    body = body.replace("<table>", '<div class="doc-table"><table>').replace("</table>", "</table></div>")
    body = re.sub(r"<colgroup>.*?</colgroup>", "", body, flags=re.S)

    ids = set(re.findall(r'\bid="([^"]+)"', body))
    missing = sorted({a for a in re.findall(r'href="#([^"]+)"', body) if a not in ids})
    if missing:
        sys.exit("Links to headings that do not exist: " + ", ".join(missing))

    # Contents: every h2, with its h3s and h4s folded under it.
    toc, open_sub = [], False
    for level, anchor, title in re.findall(r'<h([234]) id="([^"]+)">(.*?)</h\1>', body, flags=re.S):
        title = re.sub(r"<[^>]+>", "", title)
        title = re.sub(r"^Step \d+ — ", "", title)
        link = f'<a href="#{anchor}">{title}</a>'
        if level == "2":
            if open_sub: toc.append("</ul></li>")
            elif toc: toc.append("</li>")
            toc.append(f"<li>{link}"); open_sub = False
        else:
            if not open_sub: toc.append("<ul>"); open_sub = True
            toc.append(f'<li class="deep">{link}</li>' if level == "4" else f"<li>{link}</li>")
    toc.append("</ul></li>" if open_sub else "</li>")

    # docs.html is its own template: only the text between the markers and the file versions change.
    page = (SITE / "docs.html").read_text(encoding="utf-8")
    page = between(page, "contents", "\n".join(toc))
    page = between(page, "manual", body)
    for name in ("styles.css", "docs.js"):
        data = (SITE / name).read_bytes()
        digest = hashlib.sha1(b"blob %d\0" % len(data) + data).hexdigest()[:8]
        page = re.sub(re.escape(name) + r"\?v=\w+", f"{name}?v={digest}", page)
    (SITE / "docs.html").write_text(page, encoding="utf-8", newline="\n")
    print(f"docs.html: {len(page):,} bytes, {len(ids)} headings and anchors")


def between(page, marker, text):
    start, end = f"<!-- {marker}:start -->", f"<!-- {marker}:end -->"
    return page[:page.index(start) + len(start)] + "\n" + text + "\n" + page[page.index(end):]


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "../Packman/docs")
