"""Check the production Angular entry point after the PR build."""
from html.parser import HTMLParser
from pathlib import Path


class SpaHtml(HTMLParser):
    def __init__(self):
        super().__init__()
        self.errors = []
        self.bases = []
        self.scripts = 0

    def handle_starttag(self, tag, attrs):
        line, col = self.getpos()
        if tag == "base":
            self.bases.append(dict(attrs).get("href"))
        if tag == "script":
            if not (dict(attrs).get("src") or "").strip():
                self.errors.append(f"{line}:{col}: inline script")
            self.scripts += 1
        for name, value in attrs:
            if name.startswith("on"):
                self.errors.append(f"{line}:{col}: inline handler {name} on {tag}")


if __name__ == "__main__":
    entry = Path(__file__).resolve().parents[1] / "src/Ombi/ClientApp/dist/browser/index.html"
    page = SpaHtml()
    page.feed(entry.read_text(encoding="utf-8-sig"))
    page.close()
    if page.bases != ["/"] or not page.scripts:
        page.errors.append("Expected one root base element and generated script bundles")
    if page.errors:
        raise SystemExit("\n".join(page.errors))
    print(f"SPA HTML passed: {page.scripts} external scripts, no inline handlers")
