"""Static checks on the browser extension.

The extension cannot be loaded from an automated session: installing an unpacked
extension needs `chrome://extensions`, which automation is not allowed to open, and a
native file dialog. `docs/extension-manual-test.md` is the procedure
for the part a person has to do.

What a person should not have to do is notice a missing translation key or a
permission that crept into the manifest. Those are checkable from the files, and this
checks them:

  1. The manifest parses, is MV3, and declares nothing beyond what the extension uses.
  2. Every `__MSG_name__` placeholder, in the manifest and in the HTML, exists in
     *both* locales. A key present in English and missing in Romanian renders as empty
     text in the popup -- it does not throw, which is why it survives review.
  3. The two locale files define the same keys, so neither language is ahead.
  4. No inline script and no remote script: the CSP forbids both, and a page that
     relies on one fails only once installed.
  5. The host permission matches the API the code actually calls.

Usage:
    python tests/integration/check_extension.py
"""
from __future__ import annotations

import json
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parents[2]
EXT = ROOT / "apps" / "extension"
BLOCK_KINDS = ROOT / "services/core-api/src/Vox.CoreApi/Extraction/HtmlDocumentParser.cs"

problems: list[str] = []
checks = 0


def check(condition: bool, description: str, detail: str = "") -> None:
    global checks
    checks += 1
    if not condition:
        problems.append(f"{description}{f' — {detail}' if detail else ''}")


def main() -> None:
    manifest = json.loads((EXT / "manifest.json").read_text(encoding="utf-8"))

    # 1. Manifest shape.
    check(manifest.get("manifest_version") == 3,
          "the manifest is MV3", f"got {manifest.get('manifest_version')}")
    check("background" in manifest and "service_worker" in manifest["background"],
          "the background is a service worker, not a persistent page")

    # MV2's background pages and MV3's service workers differ in more than a name, and
    # an extension written against the wrong one fails at install rather than at review.
    declared = set(manifest.get("permissions", []))
    expected = {"activeTab", "scripting", "storage"}
    check(declared == expected,
          "the extension asks for exactly the permissions it uses",
          f"declared {sorted(declared)}, expected {sorted(expected)}")

    # activeTab rather than <all_urls>: the extension may read the page the user is
    # looking at when they click the button, and no other page, ever.
    check("<all_urls>" not in declared and "tabs" not in declared,
          "the extension cannot read pages the user has not pointed it at")

    hosts = manifest.get("host_permissions", [])
    check(len(hosts) == 1 and hosts[0].startswith("http://127.0.0.1:"),
          "the only host permission is the local Core API", f"got {hosts}")

    csp = manifest.get("content_security_policy", {}).get("extension_pages", "")
    check("script-src 'self'" in csp, "the CSP allows only the extension's own scripts")
    check("object-src 'none'" in csp, "the CSP forbids plugins")

    # 2 and 3. Locales.
    locales = {}
    for code in ("en", "ro"):
        path = EXT / "_locales" / code / "messages.json"
        check(path.exists(), f"the {code} locale exists")
        if path.exists():
            locales[code] = json.loads(path.read_text(encoding="utf-8"))

    if len(locales) == 2:
        en_keys, ro_keys = set(locales["en"]), set(locales["ro"])
        check(en_keys == ro_keys,
              "both locales define the same keys",
              f"only in en: {sorted(en_keys - ro_keys)}; only in ro: {sorted(ro_keys - en_keys)}")

        for code, messages in locales.items():
            empty = [key for key, entry in messages.items()
                     if not str(entry.get("message", "")).strip()]
            check(not empty, f"no {code} message is empty", f"{empty}")

        # Placeholders used anywhere must resolve. chrome.i18n silently substitutes an
        # empty string for a key it does not know, so a typo is invisible until a user
        # reports a blank button.
        used: set[str] = set()
        for path in [EXT / "manifest.json", EXT / "popup.html"]:
            used |= set(re.findall(r"__MSG_([A-Za-z0-9_]+)__", path.read_text(encoding="utf-8")))

        for source in (EXT / "src").glob("*.js"):
            used |= set(re.findall(r"""\bt\(\s*["']([A-Za-z0-9_]+)["']""",
                                   source.read_text(encoding="utf-8")))
            used |= set(re.findall(r"""getMessage\(\s*["']([A-Za-z0-9_]+)["']""",
                                   source.read_text(encoding="utf-8")))

        missing = sorted(used - set(locales["en"]))
        check(not missing, "every message key used is defined", f"missing: {missing}")

        unused = sorted(set(locales["en"]) - used)
        if unused:
            print(f"  note: {len(unused)} defined key(s) are not referenced: {unused}")

    # 3b. The popup's own dictionary, which is where almost all of its text lives.
    # `_locales/` holds only the three strings Chrome itself renders; the popup cannot
    # use chrome.i18n for the rest, because that follows the browser's UI language and
    # an extension cannot override it. So the parity check that matters is this one.
    i18n = (EXT / "src" / "i18n.js").read_text(encoding="utf-8")
    popup = (EXT / "popup.html").read_text(encoding="utf-8")

    def _dictionary_body(code: str) -> str:
        start = i18n.find(f"  {code}: {{")
        if start < 0:
            return ""
        depth, index = 0, i18n.index("{", start)
        for position in range(index, len(i18n)):
            if i18n[position] == "{":
                depth += 1
            elif i18n[position] == "}":
                depth -= 1
                if depth == 0:
                    return i18n[index:position]
        return ""

    # A key may be quoted either way, or bare when it is a plain identifier.
    key_pattern = r"""^\s*(["']?)([a-zA-Z0-9_.]+)\1\s*:"""

    def dictionary(code: str) -> set[str]:
        return {key for _, key in re.findall(key_pattern, _dictionary_body(code), re.M)}

    popup_en, popup_ro = dictionary("en"), dictionary("ro")
    check(len(popup_en) > 20, "the popup dictionary was parsed", f"found {len(popup_en)} keys")
    check(popup_en == popup_ro,
          "the popup's two dictionaries define the same keys",
          f"only in en: {sorted(popup_en - popup_ro)}; only in ro: {sorted(popup_ro - popup_en)}")

    # Every key the markup and the scripts ask for must be in the dictionary; a missing
    # one leaves the element with whatever placeholder text the HTML shipped with.
    asked: set[str] = set(re.findall(r'data-i18n(?:-[a-z]+)?="([a-zA-Z0-9_.]+)"', popup))
    for source in (EXT / "src").glob("*.js"):
        text = source.read_text(encoding="utf-8")
        asked |= set(re.findall(r"""\bt\(\s*['"]([a-zA-Z0-9_.]+)['"]""", text))

    # Some keys are only put together at run time, so no call names them in full.
    for source in (EXT / "src").glob("*.js"):
        text = source.read_text(encoding="utf-8")
        # A count: tn('base', n) asks for one of three forms.
        for base in re.findall(r"""\btn\(\s*['"]([a-zA-Z0-9_.]+)['"]""", text):
            asked |= {f"{base}{form}" for form in ("One", "Few", "Many")}
        # A client-side failure is thrown, or sent by the worker, as its own key.
        asked |= set(re.findall(r"""['"](client\.[a-z_]+)['"]""", text))

    # A context's block kind comes from the API, so the list is the parser's enum.
    kinds = re.search(r"enum BlockKind\s*\{([^}]*)\}", BLOCK_KINDS.read_text(encoding="utf-8"))
    check(kinds is not None, "the parser's block kinds were found")
    if kinds:
        asked |= {f"blockKind.{kind.strip()}" for kind in kinds.group(1).split(",")}

    check(asked <= popup_en,
          "every popup string the markup asks for is translated",
          f"missing: {sorted(asked - popup_en)}")

    # A translation that drops a placeholder loses the number inside it, and nothing
    # fails: the sentence just renders without the figure it was written around.
    def entries(code: str) -> dict[str, str]:
        pattern = key_pattern + r"""\s*(["'])((?:\\.|(?!\3).)*)\3"""
        return {key: value for _, key, _, value
                in re.findall(pattern, _dictionary_body(code), re.M)}

    en_text, ro_text = entries("en"), entries("ro")
    drifted = [
        key for key in sorted(set(en_text) & set(ro_text))
        if set(re.findall(r"\{(\w+)\}", en_text[key]))
        != set(re.findall(r"\{(\w+)\}", ro_text[key]))
    ]
    check(not drifted,
          "both languages fill the same placeholders in every message",
          f"differ: {drifted}")

    # 4. No inline or remote script.
    inline = re.findall(r"<script(?![^>]*\bsrc=)[^>]*>", popup)
    check(not inline, "the popup has no inline script", f"{inline}")

    remote = re.findall(r'<script[^>]*src=["\'](https?:)?//', popup)
    check(not remote, "the popup loads no remote script")

    check(not re.search(r"\bon[a-z]+\s*=", popup),
          "the popup has no inline event handler attributes")

    # 5. The code calls the host it asked for.
    api = (EXT / "src" / "api.js").read_text(encoding="utf-8")
    config = (EXT / "src" / "config.js").read_text(encoding="utf-8")
    called = set(re.findall(r"https?://[0-9a-zA-Z.:\[\]-]+", api))
    called |= set(re.findall(r"""API_URL = ['"]([^'"]+)""", config))
    allowed_host = hosts[0].rstrip("/*") if hosts else ""
    stray = {u for u in called if not u.startswith(allowed_host)}
    check(not stray,
          "the API client calls only the permitted host",
          f"also calls {sorted(stray)}")

    # Every file the manifest names must be in the build.
    named = [manifest["background"]["service_worker"],
             manifest["action"]["default_popup"],
             *manifest["icons"].values()]
    for relative in named:
        check((EXT / relative).exists(), f"the manifest's {relative} exists")

    print(f"\n{checks} static checks on the extension.")
    if problems:
        print(f"\n{len(problems)} problem(s):")
        for problem in problems:
            print(f"  - {problem}")
        sys.exit(1)

    print("All passed. The behaviour that needs a browser is in "
          "docs/extension-manual-test.md.")


if __name__ == "__main__":
    main()
