"""Localization checks the dashboard's own build cannot make.

The typed dictionary already fails the build if a key is missing in one language. What
it cannot see is whether the codes the server emits line up with the keys, and whether
the document says which language it is in -- both of which failed silently.

The API answers a failure with a stable `code` and an English sentence. The clients
decide what the user reads, keyed by that code. A code with no entry falls back to the
English sentence, which is silent: the page still renders, just in the wrong language --
which is exactly the defect this arrangement replaced.

So the lists are compared here rather than trusted. The server's codes come from
ErrorCodes.cs, the dashboard's from both dictionaries in i18n.tsx, and the extension's
from its own popup dictionary. Run from the repository root.
"""

from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
ERROR_CODES = ROOT / "services/core-api/src/Vox.CoreApi/Models/ErrorCodes.cs"
I18N = ROOT / "apps/web/src/i18n.tsx"
CONTRACT = ROOT / "contracts/openapi.yaml"
EXTENSION_I18N = ROOT / "apps/extension/src/i18n.js"

failures: list[str] = []
checks = 0


def check(condition: bool, description: str) -> None:
    global checks
    checks += 1
    if condition:
        print(f"  ok   {description}")
    else:
        failures.append(description)
        print(f"  FAIL {description}")


def server_codes() -> set[str]:
    source = ERROR_CODES.read_text(encoding="utf-8")
    return set(re.findall(r'public const string \w+ = "([a-z_]+)";', source))


def dictionary_codes(name: str) -> set[str]:
    """The error.* keys defined in one of i18n.tsx's two dictionaries."""
    source = I18N.read_text(encoding="utf-8")

    # Each dictionary runs from its declaration to the line that closes it at column 0.
    start = re.search(rf"^const {name}[^=]*= \{{$", source, re.MULTILINE)
    if start is None:
        raise SystemExit(f"could not find the '{name}' dictionary in {I18N}")

    end = source.index("\n};", start.end())
    block = source[start.end():end]
    return set(re.findall(r'"error\.([a-z_]+)"', block))


def extension_errors(name: str) -> dict[str, str]:
    """The error.* entries of one of the popup's two dictionaries, code to message."""
    source = EXTENSION_I18N.read_text(encoding="utf-8")

    start = re.search(rf"^  {name}: \{{$", source, re.MULTILINE)
    if start is None:
        raise SystemExit(f"could not find the '{name}' dictionary in {EXTENSION_I18N}")

    end = source.index("\n  },", start.end())
    block = source[start.end():end]
    # Either quote style: an editor's formatter may rewrite the dictionary.
    entry = r"""(["'])error\.([a-z_]+)\1:\s*(["'])((?:\\.|(?!\3).)*)\3"""
    return {code: message for _, code, _, message in re.findall(entry, block)}


def main() -> int:
    codes = server_codes()
    print(f"\nServer error codes: {len(codes)}")
    check(len(codes) >= 20, f"ErrorCodes.cs defines {len(codes)} codes")

    english = dictionary_codes("en")
    romanian = dictionary_codes("ro")

    print(f"\nDashboard dictionaries: en {len(english)}, ro {len(romanian)}")

    for language, translated in (("English", english), ("Romanian", romanian)):
        missing = sorted(codes - translated)
        check(not missing, f"{language} covers every server code"
                           + (f" (missing: {', '.join(missing)})" if missing else ""))

    # A key with no code behind it is dead weight, and usually a typo in one that is
    # meant to be live. "unknown" and "title" are the two deliberate extras.
    allowed_extra = {"unknown", "title"}
    for language, translated in (("English", english), ("Romanian", romanian)):
        stray = sorted(translated - codes - allowed_extra)
        check(not stray, f"{language} defines no key without a code"
                         + (f" (stray: {', '.join(stray)})" if stray else ""))

    check(english == romanian,
          "both dictionaries define exactly the same error keys"
          + (f" (differ: {', '.join(sorted(english ^ romanian))})" if english != romanian else ""))

    # The interpolation the throttle message needs, in both languages. A translation
    # that drops the placeholder shows a sentence with no number in it.
    source = I18N.read_text(encoding="utf-8")
    # Counted on the dictionary entries only. errorMessage's own replace() call names
    # the placeholder too, and counting that would make the check pass even if a
    # translation had dropped it.
    with_placeholder = [
        line for line in source.splitlines()
        if '"error.too_many_attempts"' in line and "{seconds}" in line
    ]
    check(len(with_placeholder) == 2,
          "the retry message keeps its {seconds} placeholder in both languages"
          f" (found in {len(with_placeholder)} of 2 entries)")

    popup = {"English": extension_errors("en"), "Romanian": extension_errors("ro")}
    print(f"\nExtension dictionaries: en {len(popup['English'])}, ro {len(popup['Romanian'])}")

    for language, messages in popup.items():
        missing = sorted(codes - set(messages))
        check(not missing, f"the extension's {language} covers every server code"
                           + (f" (missing: {', '.join(missing)})" if missing else ""))

        stray = sorted(set(messages) - codes - allowed_extra)
        check(not stray, f"the extension's {language} defines no key without a code"
                         + (f" (stray: {', '.join(stray)})" if stray else ""))

        check("{seconds}" in messages.get("too_many_attempts", ""),
              f"the extension's {language} retry message keeps its {{seconds}} placeholder")

    # The contract is the thing another team would build against, so a code that is
    # not in it is a code they cannot handle.
    contract = CONTRACT.read_text(encoding="utf-8")
    problem = contract.index("    Problem:")
    enum_start = contract.index("          enum:", problem)
    enum_end = contract.index("        retryAfterSeconds", enum_start)
    documented = set(re.findall(r"- ([a-z_]+)", contract[enum_start:enum_end]))

    undocumented = sorted(codes - documented)
    check(not undocumented, "the OpenAPI contract lists every code"
                            + (f" (missing: {', '.join(undocumented)})" if undocumented else ""))

    invented = sorted(documented - codes)
    check(not invented, "the contract lists no code the server cannot emit"
                        + (f" (extra: {', '.join(invented)})" if invented else ""))

    # The document's own language. Setting it only in setLanguage meant a returning
    # Romanian user, whose choice is restored from storage without that function ever
    # running, got Romanian text under lang="en" -- so a screen reader read it with
    # English phonetics, which is the case the attribute exists for.
    i18n = I18N.read_text(encoding="utf-8")
    syncs_on_load = (
        "useEffect(() => {" in i18n
        and "document.documentElement.lang = language;" in i18n
    )
    check(syncs_on_load,
          "the document's lang attribute is synced on load, not only on change")

    print(f"\n{checks - len(failures)}/{checks} checks passed")
    if failures:
        print("\nFailures:")
        for failure in failures:
            print(f"  - {failure}")
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
