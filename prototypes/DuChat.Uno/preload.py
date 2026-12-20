from pathlib import Path

root = Path(__file__).resolve().parents[2] / "data/uno-proof/site-final/wwwroot"
font, = root.glob("package_*/Assets/Fonts/NotoSansSC.ttf")
index = root / "index.html"
markup = index.read_text(encoding="utf8")
link = '<link rel="preload" as="fetch" crossorigin="anonymous" href="/' + font.relative_to(root).as_posix() + '" />'
if link not in markup:
    index.write_text(markup.replace("<head>", "<head>\n    " + link), encoding="utf8")
