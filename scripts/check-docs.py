#!/usr/bin/env python3
"""Fail when the documentation falls behind the code.

Checks (see docs/documentation.md):
  1. every Markdown file in docs/ is in the mkdocs.yml nav (except docs/launch/);
  2. every configuration setting the code reads is in docs/configuration.md, and every setting in its table is read;
  3. every reserved short code is in docs/api/rules.md;
  4. every page in the sitemap is in docs/api/endpoints.md and web/public/llms.txt.

Routes are checked by tests/Ovi.Api.Tests/DocsTests.cs, which asks the running app for its OpenAPI document.
Standard library only, so CI needs no install.
"""
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
EXCLUDED_DIRS = ("launch",)  # kept in step with exclude_docs in mkdocs.yml

# Settings the code builds from a provider name ("Auth:" + provider + ":ClientId") or reads through a helper, so a plain
# search for string literals doesn't find them.
DYNAMIC_SETTINGS = {
    "Auth:Google:ClientId", "Auth:Google:ClientSecret", "Auth:GitHub:ClientId", "Auth:GitHub:ClientSecret",
    "ConnectionStrings:Default",
}
SETTING = re.compile(r'"([A-Z][A-Za-z]*(?::[A-Za-z]+)+)"')


def source_files():
    for path in (ROOT / "src" / "Ovi.Api").rglob("*.cs"):
        if not {"bin", "obj", "Migrations"} & set(path.parts):
            yield path


def code_settings(sources):
    """Settings the code knows: every string literal shaped like Section:Key (some are constants read elsewhere)."""
    found = set()
    for text in sources:
        found.update(SETTING.findall(text))
    return found | DYNAMIC_SETTINGS


def documented_settings(configuration_md):
    """The first column of the settings table, `A:B` or `A:B` / `C`."""
    found = set()
    for line in configuration_md.splitlines():
        if not line.startswith("| `"):
            continue
        first = line.split("|")[1]
        for name in re.findall(r"`([A-Z][A-Za-z]*(?::[A-Za-z]+)+)`", first):
            found.add(name)
        # "`Auth:Google:ClientId` / `ClientSecret`" lists the second key without its section.
        for name in re.findall(r"/ `([A-Za-z]+)`", first):
            found.add(re.sub(r"[A-Za-z]+$", name, re.findall(r"`([A-Z][A-Za-z]*(?::[A-Za-z]+)+)`", first)[0]))
    return found


def reserved_codes(code_generator_cs):
    block = re.search(r"Reserved\s*=\s*new\([^)]*\)\s*\{(.*?)\};", code_generator_cs, re.S)
    return set(re.findall(r'"([a-z0-9-]+)"', block.group(1))) if block else set()


def sitemap_paths(web_ui_setup_cs):
    return [p for p in re.findall(r"<loc>\{Origin\(ctx\)\}(/[^<]*)</loc>", web_ui_setup_cs) if p != "/"]


def nav_files(mkdocs_yml):
    return set(re.findall(r":\s*([\w./-]+\.md)\s*$", mkdocs_yml, re.M))


def docs_files():
    docs = ROOT / "docs"
    return {
        p.relative_to(docs).as_posix() for p in docs.rglob("*.md")
        if p.relative_to(docs).parts[0] not in EXCLUDED_DIRS
    }


def run():
    problems = []
    read = lambda *parts: (ROOT.joinpath(*parts)).read_text(encoding="utf-8")

    for missing in sorted(docs_files() - nav_files(read("mkdocs.yml"))):
        problems.append(f"docs/{missing} is not in the mkdocs.yml nav")
    for gone in sorted(nav_files(read("mkdocs.yml")) - docs_files()):
        problems.append(f"mkdocs.yml lists docs/{gone}, which doesn't exist")

    in_code = code_settings(p.read_text(encoding="utf-8") for p in source_files())
    in_docs = documented_settings(read("docs", "configuration.md"))
    for name in sorted(in_code - in_docs):
        problems.append(f"setting {name} is read by the code but missing from docs/configuration.md")
    for name in sorted(in_docs - in_code):
        problems.append(f"setting {name} is in docs/configuration.md but the code doesn't read it")

    rules = read("docs", "api", "rules.md")
    for code in sorted(reserved_codes(read("src", "Ovi.Api", "Links", "CodeGenerator.cs"))):
        if f"`{code}`" not in rules:
            problems.append(f"reserved code `{code}` is missing from docs/api/rules.md")

    endpoints, llms = read("docs", "api", "endpoints.md"), read("web", "public", "llms.txt")
    for page in sitemap_paths(read("src", "Ovi.Api", "Infrastructure", "WebUiSetup.cs")):
        if f"`{page}`" not in endpoints:
            problems.append(f"sitemap page {page} is missing from the sitemap row of docs/api/endpoints.md")
        if f"`{page}`" not in llms:
            problems.append(f"sitemap page {page} is missing from web/public/llms.txt")
    return problems


if __name__ == "__main__":
    found = run()
    for problem in found:
        print(f"docs out of date: {problem}", file=sys.stderr)
    if found:
        sys.exit(1)
    print("Docs match the code: nav, settings, reserved codes and sitemap pages.")
