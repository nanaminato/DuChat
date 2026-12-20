"""Check DuChat's shared UI catalogs without a running server or an installed SDK."""
import json
import re
from pathlib import Path

client = Path(__file__).resolve().parents[1] / "src/DuChat.Client"
languages = ["zh-CN", "zh-TW", "en", "ja", "es"]


def unique(entries):
    result = {}
    for key, value in entries:
        assert key not in result, f"duplicate key: {key}"
        assert isinstance(value, str) and value.strip(), f"empty translation: {key}"
        result[key] = value
    return result


def load(language):
    path = client / "Localization" / (language + ".json")
    return json.loads(path.read_text(encoding="utf-8"), object_pairs_hook=unique)


base = load("zh-CN")
for language in languages:
    entries = load(language)
    assert entries.keys() == base.keys(), (language, entries.keys() ^ base.keys())
    for key, size in (("RightsLabels", 7), ("NotificationLabels", 5), ("FolderKinds", 5)):
        assert len(entries[key].split(",")) == size, (language, key)
    if language in ("es", "en"):
        assert not any(re.search(r"[\u4e00-\u9fff]", text) for text in entries.values()), language

code = "\n".join(path.read_text(encoding="utf-8-sig") for path in client.rglob("*.cs")
                 if not {"obj", "bin"}.intersection(path.relative_to(client).parts))
keys = set(re.findall(r'\bT\("([^"]+)"\)', code))
keys.update(re.findall(r'new\("[a-z]+", "(Theme[A-Za-z]+)",', code))
assert not keys - base.keys(), keys - base.keys()
assert not re.search(r'\bT\("[^"]+",', code), "inline bilingual strings remain"
assert all(f'("{language}",' in code for language in languages)
print(f"PASS {len(languages)} languages, {len(base)} keys each, theme names and option counts")
