"""Tests for google_drift_watch.py. They use small inline fixtures and no network."""

import contextlib
import io
import json
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

import google_drift_watch  # noqa: E402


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


class MainTests(unittest.TestCase):
    def test_main_returns_2_when_page_has_no_tables(self):
        document = {
            "revision": "test",
            "resources": {},
            "schemas": {
                "Big": {"properties": {f"field{i}": {"type": "STRING"} for i in range(1001)}}
            },
        }
        with tempfile.TemporaryDirectory() as temp:
            temp_path = Path(temp)
            discovery_path = temp_path / "discovery.json"
            deprecations_path = temp_path / "deprecations.md"
            report_path = temp_path / "report.md"
            discovery_path.write_text(json.dumps(document), encoding="utf-8")
            deprecations_path.write_text(
                "# Gemini deprecations\n\nThis page has no tables.\n", encoding="utf-8"
            )

            stdout = io.StringIO()
            stderr = io.StringIO()
            with contextlib.redirect_stdout(stdout), contextlib.redirect_stderr(stderr):
                code = google_drift_watch.main(
                    [
                        "--discovery-file",
                        str(discovery_path),
                        "--deprecations-file",
                        str(deprecations_path),
                        "--report",
                        str(report_path),
                    ]
                )

            self.assertEqual(2, code)
            self.assertIn("deprecation rows (need 40)", stderr.getvalue())
            self.assertFalse(report_path.exists())


if __name__ == "__main__":
    unittest.main()
