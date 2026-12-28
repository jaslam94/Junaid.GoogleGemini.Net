"""Tests for google_drift_watch.py. They use small inline fixtures and no network."""

import contextlib
import io
import json
import re
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

sys.path.insert(0, str(Path(__file__).resolve().parent))

import google_drift_watch  # noqa: E402


def html_table(rows, headers=("Feature", "Free Tier", "Paid Tier")):
    head = "<thead><tr>" + "".join(f"<th>{h}</th>" for h in headers) + "</tr></thead>"
    body = "".join(
        "<tr>" + "".join(f"<td>{cell}</td>" for cell in row) + "</tr>"
        for row in rows
    )
    return f"<table>{head}<tbody>{body}</tbody></table>"


def make_discovery(revision="test", field_count=1001):
    document = {
        "revision": revision,
        "resources": {},
        "schemas": {
            "Big": {
                "properties": {
                    f"field{i}": {"type": "STRING"} for i in range(field_count)
                }
            }
        },
    }
    return json.dumps(document)


def make_deprecations(row_count=40):
    rows = [
        (
            f"`model-{i}`",
            "January 1, 2026",
            "No shutdown date announced",
            "",
        )
        for i in range(row_count)
    ]
    return (
        "## Gemini 4 models\n\n"
        + html_table(
            rows,
            ("Model", "Release date", "Shutdown date", "Recommended replacement"),
        )
        + "\n"
    )


def make_pricing(row_count=300):
    rows = [(f"Feature {i}", "Free", f"${i}") for i in range(row_count)]
    return "## Gemini Test\n\nStandard\n\n" + html_table(rows) + "\n"


def make_changelog(item_count=30):
    lines = ["## December 22, 2026 {#12-22-2026}", ""]
    lines.extend(f"*   Item number {i}" for i in range(item_count))
    return "\n".join(lines) + "\n"


class DeprecationLinesTests(unittest.TestCase):
    def test_markdoc_table(self):
        text = (
            "## Audio models\n"
            "\n"
            "{% table %}\n"
            "* Model\n"
            "* Release date\n"
            "* Shutdown date\n"
            "* Recommended replacement\n"
            "---\n"
            "* `gemini-2.5-flash-preview-tts`\n"
            "* May 20, 2025\n"
            "* December 18, 2026\n"
            "* `gemini-3.8-flash-tts` or `gemini-3.8-flash-lite-tts`\n"
            "---\n"
            "* `gemini-transcribe-1`\n"
            "* December 10, 2026\n"
            "* No shutdown date announced\n"
            "*\n"
            "{% /table %}\n"
        )

        rows = google_drift_watch.deprecation_lines(text)

        self.assertEqual(
            [
                "Audio models | `gemini-2.5-flash-preview-tts` | May 20, 2025 | "
                "December 18, 2026 | `gemini-3.8-flash-tts` or `gemini-3.8-flash-lite-tts`",
                "Audio models | `gemini-transcribe-1` | December 10, 2026 | "
                "No shutdown date announced |",
            ],
            rows,
        )

    def test_html_table_with_th_first_body_row(self):
        text = (
            "## Gemini 4 models {#gemini-4-models}\n"
            "\n"
            "<table>\n"
            "<thead>\n"
            "<tr>\n"
            "<th>\n\nModel\n\n</th>\n"
            "<th>\n\nRelease date\n\n</th>\n"
            "<th>\n\nShutdown date\n\n</th>\n"
            "<th>\n\nRecommended replacement\n\n</th>\n"
            "</tr>\n"
            "</thead>\n"
            "<tbody>\n"
            "<tr>\n"
            "<th>\n\n`gemini-helium`\n\n</th>\n"
            "<th>\n\nDecember 18, 2026\n\n</th>\n"
            "<th>\n\nNo shutdown date announced\n\n</th>\n"
            "<th></th>\n"
            "</tr>\n"
            "<tr>\n"
            "<td>\n\n`gemini-4-live`\n\n</td>\n"
            "<td>\n\nDecember 2, 2026\n\n</td>\n"
            "<td>\n\nNo shutdown date announced\n\n</td>\n"
            "<td></td>\n"
            "</tr>\n"
            "</tbody>\n"
            "</table>\n"
        )

        rows = google_drift_watch.deprecation_lines(text)

        self.assertEqual(
            [
                "Gemini 4 models | `gemini-4-live` | December 2, 2026 | "
                "No shutdown date announced |",
                "Gemini 4 models | `gemini-helium` | December 18, 2026 | "
                "No shutdown date announced |",
            ],
            rows,
        )

    def test_empty_replacement_cell(self):
        text = (
            "## Embedding models\n"
            "\n"
            "<table>\n"
            "<thead><tr><th>Model</th><th>Release date</th><th>Shutdown date</th>"
            "<th>Recommended replacement</th></tr></thead>\n"
            "<tbody>\n"
            "<tr><td>`model-a`</td><td>July 14, 2025</td>"
            "<td>No shutdown date announced</td><td></td></tr>\n"
            "</tbody>\n"
            "</table>\n"
        )

        rows = google_drift_watch.deprecation_lines(text)

        self.assertEqual(
            ["Embedding models | `model-a` | July 14, 2025 | No shutdown date announced |"],
            rows,
        )
        self.assertFalse(rows[0].endswith(" "))

    def test_heading_suffixes(self):
        text = (
            "## Gemini 4 models {#gemini-4-models}\n"
            "### Deprecated models {#gemini-4-deprecated-models}\n"
            "\n"
            "<table>\n"
            "<thead><tr><th>Model</th><th>Release date</th><th>Shutdown date</th>"
            "<th>Recommended replacement</th></tr></thead>\n"
            "<tbody>\n"
            "<tr><td>`gemini-4-argon`</td><td>October 13, 2026</td>"
            "<td>December 15, 2026</td><td>`gemini-4-carbon`</td></tr>\n"
            "</tbody>\n"
            "</table>\n"
            "\n"
            "## Gemini 2.5 Flash models {% #gemini-25-flash-models %}\n"
            "### Deprecated models {% #deprecated-models %}\n"
            "\n"
            "{% table %}\n"
            "* Model\n"
            "* Release date\n"
            "* Shutdown date\n"
            "* Recommended replacement\n"
            "---\n"
            "* `gemini-2.5-flash`\n"
            "* June 17, 2025\n"
            "* December 1, 2026\n"
            "* `gemini-3.5-flash-lite`\n"
            "{% /table %}\n"
        )

        rows = google_drift_watch.deprecation_lines(text)

        self.assertEqual(
            [
                "Gemini 2.5 Flash models / Deprecated models | `gemini-2.5-flash` | "
                "June 17, 2025 | December 1, 2026 | `gemini-3.5-flash-lite`",
                "Gemini 4 models / Deprecated models | `gemini-4-argon` | October 13, 2026 | "
                "December 15, 2026 | `gemini-4-carbon`",
            ],
            rows,
        )

    def test_html_entities_and_links(self):
        text = (
            "## Gemini Decision models\n"
            "\n"
            "<table>\n"
            "<thead><tr><th>Model</th><th>Link</th><th>Shutdown date</th>"
            "<th>Recommended replacement</th></tr></thead>\n"
            "<tbody>\n"
            "<tr><td><code>gemini-decision-1</code></td>"
            "<td>[`gemini-decision-1`](/docs/models/gemini-decision-1)</td>"
            "<td>No shutdown date announced &amp; more</td><td></td></tr>\n"
            "</tbody>\n"
            "</table>\n"
        )

        rows = google_drift_watch.deprecation_lines(text)

        self.assertEqual(
            [
                "Gemini Decision models | `gemini-decision-1` | "
                "[`gemini-decision-1`](/docs/models/gemini-decision-1) | "
                "No shutdown date announced & more |",
            ],
            rows,
        )


class PricingLinesTests(unittest.TestCase):
    def test_tiers_notices_notes_and_ai_agent_context(self):
        text = (
            "> ## AI Agent Context\n"
            "> - Full documentation index: https://aistudio.google.com/llms.txt\n"
            "\n"
            "# Gemini Developer API pricing\n"
            "\n"
            "> **Warning:**\n"
            ">\n"
            "> Starting January 12, 2027, cache writes\n"
            "> cost 1.25x.\n"
            "\n"
            "## Gemini Carbon {#gemini-4-carbon}\n"
            "\n"
            "Marketing prose that must be ignored.\n"
            "\n"
            "> **Note:** This model has no free tier.\n"
            ">\n"
            "> It bills every token.\n"
            "\n"
            "Standard\n\n"
            + html_table([("Input price", "Free", "$4.00")])
            + "\n\nBatch\n\n"
            + html_table([("Input price", "Not available", "$2.00")])
            + "\n\nFlex\n\n"
            + html_table([("Input price", "Not available", "$2.00")])
            + "\n\nPriority\n\n"
            + html_table([("Input price", "Not available", "$7.20")])
            + "\n\nNot a tier\n\n"
            + html_table([("Input price", "Free", "$2.00")])
            + "\n\n### Billing notes {#billing}\n\n"
            + html_table([("Input price", "Free", "$2.00")])
            + "\n\n## Gemini Neon {#gemini-4-neon}\n\n"
            + html_table([("Input price", "Free", "$3.00")])
            + "\n\n## Notes {#notes}\n\n"
            "*   **Agentic video understanding:** Uses\n"
            "    fewer tokens.\n"
            "\n"
            "*   Prices may differ.\n"
            "\n"
            "A plain paragraph\n"
            "with a second line.\n"
        )

        lines, table_count = google_drift_watch.pricing_snapshot(text)

        self.assertEqual(7, table_count)
        self.assertEqual(
            sorted(
                [
                    "Page | notice | **Warning:** Starting January 12, 2027, cache writes cost 1.25x.",
                    "Gemini Carbon | notice | **Note:** This model has no free tier. It bills every token.",
                    "Gemini Carbon | Standard | Input price | Free | $4.00",
                    "Gemini Carbon | Batch | Input price | Not available | $2.00",
                    "Gemini Carbon | Flex | Input price | Not available | $2.00",
                    "Gemini Carbon | Priority | Input price | Not available | $7.20",
                    "Gemini Carbon |  | Input price | Free | $2.00",
                    "Gemini Carbon / Billing notes |  | Input price | Free | $2.00",
                    "Gemini Neon |  | Input price | Free | $3.00",
                    "Notes | note | **Agentic video understanding:** Uses fewer tokens.",
                    "Notes | note | Prices may differ.",
                    "Notes | note | A plain paragraph with a second line.",
                ]
            ),
            lines,
        )
        self.assertNotIn("AI Agent Context", "\n".join(lines))
        self.assertNotIn("Marketing prose", "\n".join(lines))


class ChangelogLinesTests(unittest.TestCase):
    def test_items_paragraphs_nested_items_and_outside_text(self):
        text = (
            "## December 22, 2026 {#12-22-2026}\n\n"
            "Section intro outside the list.\n\n"
            "*   **First item** starts here\n"
            "    and continues.\n\n"
            "    Later paragraph of the first item.\n\n"
            "    *   Nested item one\n"
            "    *   Nested item two\n\n"
            "*   Second item\n"
            "    second line.\n\n"
            "Trailing outside text\n"
            "on two lines.\n"
        )

        lines = google_drift_watch.changelog_lines(text)

        self.assertEqual(
            sorted(
                [
                    "2026-12-22 | Section intro outside the list.",
                    "2026-12-22 | **First item** starts here and continues. "
                    "Later paragraph of the first item. Nested item one Nested item two",
                    "2026-12-22 | Second item second line.",
                    "2026-12-22 | Trailing outside text on two lines.",
                ]
            ),
            lines,
        )

    def test_date_cutoff_missing_comma_and_visible_date(self):
        text = (
            "## December 13 2026 {#12-13-2023}\n\n"
            "*   Missing comma item\n\n"
            "## October 1, 2026 {#wrong-id}\n\n"
            "*   Boundary item\n\n"
            "## September 30, 2026 {#09-30-2026}\n\n"
            "*   Too old item\n\n"
            "## December 13 2023 {#12-13-23}\n\n"
            "*   Very old missing comma\n"
        )

        lines = google_drift_watch.changelog_lines(text)

        self.assertEqual(
            [
                "2026-10-01 | Boundary item",
                "2026-12-13 | Missing comma item",
            ],
            lines,
        )

    def test_invalid_heading_is_broken(self):
        with self.assertRaises(google_drift_watch.SourceError) as context:
            google_drift_watch.changelog_lines("## Not a date\n\n*   Item\n")

        self.assertIn("Not a date", str(context.exception))


class ReportTests(unittest.TestCase):
    def test_section_limits_cut_rows_and_report_the_missing_count(self):
        self.assertLess(
            sum(google_drift_watch.SECTION_LIMITS.values()),
            google_drift_watch.MAX_REPORT_CHARS,
        )
        builders = {
            "deprecations": lambda rows: google_drift_watch.deprecation_section(rows, []),
            "pricing": lambda rows: google_drift_watch.pricing_section(rows, []),
            "changelog": lambda rows: google_drift_watch.changelog_section(rows, []),
            "discovery": lambda rows: google_drift_watch.discovery_section(
                rows, [], "old", "new"
            ),
        }

        for key, builder in builders.items():
            with self.subTest(section=key):
                rows = [f"@user{i} " + ("long row text " * 20) for i in range(400)]
                section = builder(rows)

                self.assertLessEqual(len(section), google_drift_watch.SECTION_LIMITS[key])
                self.assertIn("cut from this section", section)
                shown = sum(1 for line in section.splitlines() if line.startswith("- "))
                match = re.search(r"(\d+) rows? (?:was|were) cut", section)
                self.assertIsNotNone(match)
                self.assertEqual(len(rows), shown + int(match.group(1)))
                self.assertNotIn("@user", section)
                for line in section.splitlines():
                    if line.startswith("- "):
                        self.assertRegex(line, r"^- `+ .* `+$")

    def test_report_row_breaks_mentions_and_wraps_markdown(self):
        row = "Model | @octocat | `code` **bold**\nsecond line"
        text = google_drift_watch.deprecation_section([row], [])

        self.assertNotIn("@octocat", text)
        self.assertIn("@\u200b", text)
        self.assertIn("- `` ", text)
        self.assertNotIn("\nsecond line", text)


class MainTests(unittest.TestCase):
    def setUp(self):
        self.tempdir = tempfile.TemporaryDirectory()
        self.addCleanup(self.tempdir.cleanup)
        self.temp = Path(self.tempdir.name)
        self.files = {
            "discovery": self.temp / "discovery.json",
            "deprecations": self.temp / "deprecations.md",
            "pricing": self.temp / "pricing.md",
            "changelog": self.temp / "changelog.md",
        }
        self.snapshots = {
            "discovery": self.temp / "discovery.txt",
            "deprecations": self.temp / "deprecations.txt",
            "pricing": self.temp / "pricing.txt",
            "changelog": self.temp / "changelog.txt",
        }
        self.report = self.temp / "report.md"
        self.stack = contextlib.ExitStack()
        self.addCleanup(self.stack.close)
        for name, path in (
            ("DISCOVERY_SNAPSHOT", self.snapshots["discovery"]),
            ("DEPRECATIONS_SNAPSHOT", self.snapshots["deprecations"]),
            ("PRICING_SNAPSHOT", self.snapshots["pricing"]),
            ("CHANGELOG_SNAPSHOT", self.snapshots["changelog"]),
        ):
            self.stack.enter_context(mock.patch.object(google_drift_watch, name, path))
        self.write_default_sources()

    def write_default_sources(self):
        self.files["discovery"].write_text(make_discovery(), encoding="utf-8")
        self.files["deprecations"].write_text(make_deprecations(), encoding="utf-8")
        self.files["pricing"].write_text(make_pricing(), encoding="utf-8")
        self.files["changelog"].write_text(make_changelog(), encoding="utf-8")

    def write_matching_snapshots(self):
        document = json.loads(self.files["discovery"].read_text(encoding="utf-8"))
        google_drift_watch.write_snapshot(
            self.snapshots["discovery"],
            ["Source: test", f"Revision: {document.get('revision', 'unknown')}"],
            google_drift_watch.discovery_lines(document),
        )
        google_drift_watch.write_snapshot(
            self.snapshots["deprecations"],
            ["Source: test"],
            google_drift_watch.deprecation_lines(
                self.files["deprecations"].read_text(encoding="utf-8")
            ),
        )
        google_drift_watch.write_snapshot(
            self.snapshots["pricing"],
            ["Source: test"],
            google_drift_watch.pricing_lines(
                self.files["pricing"].read_text(encoding="utf-8")
            ),
        )
        google_drift_watch.write_snapshot(
            self.snapshots["changelog"],
            ["Source: test"],
            google_drift_watch.changelog_lines(
                self.files["changelog"].read_text(encoding="utf-8")
            ),
        )

    def run_main(self, *extra):
        args = [
            "--discovery-file",
            str(self.files["discovery"]),
            "--deprecations-file",
            str(self.files["deprecations"]),
            "--pricing-file",
            str(self.files["pricing"]),
            "--changelog-file",
            str(self.files["changelog"]),
            "--report",
            str(self.report),
        ]
        args.extend(extra)
        stdout = io.StringIO()
        stderr = io.StringIO()
        with contextlib.redirect_stdout(stdout), contextlib.redirect_stderr(stderr):
            code = google_drift_watch.main(args)
        report = self.report.read_text(encoding="utf-8") if self.report.exists() else None
        return code, stdout.getvalue(), stderr.getvalue(), report

    def test_main_returns_0_when_there_is_no_drift(self):
        self.write_matching_snapshots()

        code, stdout, stderr, report = self.run_main()

        self.assertEqual(0, code)
        self.assertIn("No drift.", stdout)
        self.assertEqual("", stderr)
        self.assertIsNone(report)

    def test_main_returns_1_when_a_source_changed(self):
        self.write_matching_snapshots()
        self.files["deprecations"].write_text(make_deprecations(41), encoding="utf-8")

        code, stdout, stderr, report = self.run_main()

        self.assertEqual(1, code)
        self.assertIn("Drift found.", stdout)
        self.assertEqual("", stderr)
        self.assertIsNotNone(report)
        self.assertIn("## Deprecations page", report)
        self.assertIn("model-40", report)

    def test_main_returns_2_when_one_source_is_broken(self):
        self.write_matching_snapshots()
        self.files["pricing"].write_text("# Pricing\n\nNo tables.\n", encoding="utf-8")

        code, stdout, stderr, report = self.run_main()

        self.assertEqual(2, code)
        self.assertIn("A source is broken.", stdout)
        self.assertIn("Pricing page", stderr)
        self.assertIn("pricing table rows (need 300)", stderr)
        self.assertIsNotNone(report)
        self.assertIn("## Pricing page (broken)", report)
        self.assertIn("This source was not checked.", report)
        self.assertIn("pricing table rows (need 300)", report)
        self.assertNotIn("Deprecations page", report)

    def test_changelog_with_fewer_than_minimum_items_is_broken(self):
        self.write_matching_snapshots()
        self.files["changelog"].write_text(
            "## December 22, 2026 {#12-22-2026}\n\n*   Only one item\n",
            encoding="utf-8",
        )

        code, _, stderr, report = self.run_main()

        self.assertEqual(2, code)
        self.assertIn("Changelog", stderr)
        self.assertIn("changelog lines (need 30)", stderr)
        self.assertIsNotNone(report)
        self.assertIn("## Changelog (broken)", report)
        self.assertIn("This source was not checked.", report)
        self.assertIn("changelog lines (need 30)", report)

    def test_missing_snapshot_makes_only_that_source_broken(self):
        self.write_matching_snapshots()
        self.snapshots["pricing"].unlink()

        code, _, stderr, report = self.run_main()

        self.assertEqual(2, code)
        self.assertIn("Pricing page", stderr)
        self.assertIn("Snapshot file is missing", stderr)
        self.assertIsNotNone(report)
        self.assertIn("## Pricing page (broken)", report)
        self.assertIn("Snapshot file is missing", report)
        self.assertNotIn("Deprecations page", report)

    def test_main_returns_3_and_reports_change_and_broken_source(self):
        self.write_matching_snapshots()
        self.files["pricing"].write_text(make_pricing(10), encoding="utf-8")
        changelog = self.files["changelog"].read_text(encoding="utf-8")
        self.files["changelog"].write_text(
            changelog + "\n*   New changelog change for code three\n", encoding="utf-8"
        )

        code, stdout, _, report = self.run_main()

        self.assertEqual(3, code)
        self.assertIn("Drift found and a source is broken.", stdout)
        self.assertIsNotNone(report)
        self.assertIn("## Pricing page (broken)", report)
        self.assertIn("This source was not checked.", report)
        self.assertIn("pricing table rows (need 300)", report)
        self.assertIn("## Changelog", report)
        self.assertIn("New changelog change for code three", report)
        self.assertLess(report.index("## Pricing page"), report.index("## Changelog"))

    def test_update_with_one_broken_source_writes_no_snapshot(self):
        self.files["pricing"].write_text(make_pricing(10), encoding="utf-8")
        self.snapshots["deprecations"].write_text("# old\nsentinel\n", encoding="utf-8")

        code, _, stderr, report = self.run_main("--update")

        self.assertEqual(2, code)
        self.assertIn("Pricing page", stderr)
        self.assertIn("No snapshots were written", stderr)
        self.assertIsNone(report)
        self.assertEqual(
            "# old\nsentinel\n",
            self.snapshots["deprecations"].read_text(encoding="utf-8"),
        )
        for name in ("discovery", "pricing", "changelog"):
            self.assertFalse(self.snapshots[name].exists())

    def test_update_writes_all_four_snapshots_when_sources_are_ok(self):
        code, stdout, stderr, report = self.run_main("--update")

        self.assertEqual(0, code)
        self.assertIn("Snapshots updated:", stdout)
        self.assertEqual("", stderr)
        self.assertIsNone(report)
        for path in self.snapshots.values():
            self.assertTrue(path.exists(), path)
        self.assertTrue(
            self.snapshots["pricing"]
            .read_text(encoding="utf-8")
            .startswith("# Source: https://aistudio.google.com/docs/pricing.md\n")
        )
        self.assertTrue(
            self.snapshots["changelog"]
            .read_text(encoding="utf-8")
            .startswith("# Source: https://aistudio.google.com/docs/changelog.md\n")
        )

    def test_cache_write_warning_and_changelog_item_give_exit_1_and_report(self):
        self.write_matching_snapshots()
        warning = (
            "> **Warning:**\n"
            ">\n"
            "> Starting January 12, 2027, cache writes on all Gemini 4 models cost 1.25x "
            "your service tier's base input rate.\n\n"
        )
        pricing = self.files["pricing"].read_text(encoding="utf-8")
        self.files["pricing"].write_text(warning + pricing, encoding="utf-8")
        changelog = self.files["changelog"].read_text(encoding="utf-8")
        self.files["changelog"].write_text(
            changelog
            + "\n*   **Gemini 4 cache writes**: New changelog item with the cache-write "
            "announcement.\n",
            encoding="utf-8",
        )

        code, _, _, report = self.run_main()

        self.assertEqual(1, code)
        self.assertIsNotNone(report)
        self.assertIn("## Pricing page", report)
        self.assertIn(
            "Starting January 12, 2027, cache writes on all Gemini 4 models cost 1.25x "
            "your service tier's base input rate.",
            report,
        )
        self.assertIn("## Changelog", report)
        self.assertIn("New changelog item with the cache-write announcement.", report)
        self.assertLess(report.index("## Pricing page"), report.index("## Changelog"))


if __name__ == "__main__":
    unittest.main()
