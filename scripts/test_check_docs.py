import importlib.util
import unittest
from pathlib import Path

spec = importlib.util.spec_from_file_location("check_docs", Path(__file__).with_name("check-docs.py"))
check_docs = importlib.util.module_from_spec(spec)
spec.loader.exec_module(check_docs)


class ExtractorTests(unittest.TestCase):
    def test_settings_are_found_in_literals_and_constants(self):
        source = 'config.GetValue("Clicks:DedupeSeconds", 30); const string K = "DataProtection:CertificatePath"; var x = "application/json";'
        self.assertEqual(
            check_docs.code_settings([source]) - check_docs.DYNAMIC_SETTINGS,
            {"Clicks:DedupeSeconds", "DataProtection:CertificatePath"},
        )

    def test_documented_settings_read_the_first_column_and_the_shared_section(self):
        md = (
            "| Setting | Env var |\n|---|---|\n"
            "| `Auth:Google:ClientId` / `ClientSecret` | `Auth__Google__ClientId` |\n"
            "| `Clicks:DedupeSeconds` | `Clicks__DedupeSeconds` |\n"
            "| — | `DATABASE_URL` |\n"
        )
        self.assertEqual(
            check_docs.documented_settings(md),
            {"Auth:Google:ClientId", "Auth:Google:ClientSecret", "Clicks:DedupeSeconds"},
        )

    def test_reserved_codes_come_from_the_set_initialiser(self):
        cs = 'static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)\n{\n "api", "qr-code-generator",\n // comment\n "links"\n};'
        self.assertEqual(check_docs.reserved_codes(cs), {"api", "qr-code-generator", "links"})

    def test_sitemap_paths_skip_the_home_page(self):
        cs = "<loc>{Origin(ctx)}/</loc> <loc>{Origin(ctx)}/self-host</loc> <loc>{Origin(ctx)}/privacy</loc>"
        self.assertEqual(check_docs.sitemap_paths(cs), ["/self-host", "/privacy"])

    def test_nav_files_are_the_md_targets(self):
        yml = "nav:\n  - Home: index.md\n  - API:\n      - Overview: api/index.md\n"
        self.assertEqual(check_docs.nav_files(yml), {"index.md", "api/index.md"})


if __name__ == "__main__":
    unittest.main()
