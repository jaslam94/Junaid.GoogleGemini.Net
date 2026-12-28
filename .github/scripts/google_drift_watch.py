#!/usr/bin/env python3
"""Google drift watch.

Compares four public Google sources with snapshots that are stored in this repository:

1. The deprecations page. It lists every model, its shutdown date and its replacement. A changed
   date or a new row means Google changed a deadline.
2. The pricing page. It lists model prices, tier labels, blockquote notices and the Notes section.
   A changed price or notice can need a change in the cost table.
3. The release notes changelog. It lists dated changes, including model releases and API changes.
   Only sections dated 2026-10-01 or later are kept.
4. The Gemini API discovery document (v1beta). It lists every method, every field and every enum
   value. A new field or a new method means Google changed the API.

None of these sources needs an API key.

The watch does not read the model pages or the guides, such as the caching page. A pricing or
caching change can appear only on those pages first.

Why this exists. In 2026 Google shipped Gemini 4, moved a shutdown date and rerouted two models, and
this library found out by hand. On 11 December 2026 Google also announced a Gemini 4 cache-write
charge on the pricing page and in the changelog. This check turns "someone notices" into "a GitHub
issue opens".

Exit codes:
  0  Nothing changed.
  1  At least one source changed. The report file says what.
  2  At least one source is broken, and the other sources have no change. The report names each
     broken source and the reason.
  3  At least one source is broken, and at least one other source changed. The report covers both.

A broken source is a download error, a new page format or a missing snapshot. The watch does not
check a broken source.

Use --update after you review a change. It rewrites all four snapshots and exits 0. If any source
is broken, it writes no snapshot and exits 2.

The script uses only the Python standard library.
"""

import argparse
import json
import re
import sys
import time
import urllib.error
import urllib.request
from datetime import date, datetime
from html.parser import HTMLParser
from pathlib import Path

DISCOVERY_URL = "https://generativelanguage.googleapis.com/$discovery/rest?version=v1beta"
DEPRECATIONS_URL = "https://aistudio.google.com/docs/deprecations.md"
PRICING_URL = "https://aistudio.google.com/docs/pricing.md"
CHANGELOG_URL = "https://aistudio.google.com/docs/changelog.md"

REPO_ROOT = Path(__file__).resolve().parents[2]
SNAPSHOT_DIR = REPO_ROOT / ".github" / "drift"
DISCOVERY_SNAPSHOT = SNAPSHOT_DIR / "discovery-v1beta.txt"
DEPRECATIONS_SNAPSHOT = SNAPSHOT_DIR / "deprecations.txt"
PRICING_SNAPSHOT = SNAPSHOT_DIR / "pricing.txt"
CHANGELOG_SNAPSHOT = SNAPSHOT_DIR / "changelog.txt"

# A page that parses to fewer lines than this has probably changed its format. The check stops
# and reports that source as broken. It does not report "everything was removed".
MIN_DISCOVERY_LINES = 1000
MIN_DEPRECATION_ROWS = 40
MIN_PRICING_ROWS = 300
MIN_CHANGELOG_LINES = 30

CHANGELOG_SINCE = date(2026, 10, 1)

PRICING_TIERS = ("Standard", "Batch", "Flex", "Priority")

# GitHub rejects an issue body above 65,536 characters. Stay well below that.
MAX_REPORT_CHARS = 55000

# Keep each source section inside its own limit, so a rewrite of one page cannot crowd out the
# other sections. The total of these limits leaves room for the report header.
SECTION_LIMITS = {
    "deprecations": 9000,
    "pricing": 15000,
    "changelog": 15000,
    "discovery": 11000,
}

USER_AGENT = "junaid-googlegemini-net-drift-watch"


class SourceError(Exception):
    """A source could not be read or parsed, so the watch must report it as broken."""


def collapse_whitespace(text):
    """Collapse all whitespace runs to one space and trim the ends."""
    return re.sub(r"\s+", " ", text).strip()


def without_ai_agent_context(text):
    """Remove the leading "AI Agent Context" blockquote that both docs pages start with."""
    lines = text.splitlines()
    index = 0
    while index < len(lines) and not lines[index].strip():
        index += 1
    if index < len(lines) and lines[index].strip().startswith(">"):
        end = index
        while end < len(lines) and lines[end].lstrip().startswith(">"):
            end += 1
        if "## AI Agent Context" in "\n".join(lines[index:end]):
            lines = lines[:index] + lines[end:]
    return "\n".join(lines)


def fetch(url):
    """Download a URL as text. Try three times, with a short wait between tries."""
    last_error = None
    for attempt in range(3):
        try:
            request = urllib.request.Request(url, headers={"User-Agent": USER_AGENT})
            with urllib.request.urlopen(request, timeout=60) as response:
                return response.read().decode("utf-8")
        except (urllib.error.URLError, TimeoutError, OSError) as error:
            last_error = error
            time.sleep(2 * (attempt + 1))
    raise RuntimeError(f"Could not download {url}: {last_error}")


# ---------------------------------------------------------------------------------------------
# Discovery document
# ---------------------------------------------------------------------------------------------

def enum_values(node):
    """Return the enum values of a schema node, including values on array items."""
    values = list(node.get("enum", []))
    items = node.get("items")
    if isinstance(items, dict):
        values.extend(items.get("enum", []))
    return values


def discovery_lines(document):
    """Turn the discovery document into a sorted list of simple text lines."""
    lines = set()

    def walk_resources(resources):
        for resource in resources.values():
            for method in resource.get("methods", {}).values():
                lines.add(f"method {method.get('httpMethod', '?')} {method.get('path', '?')}")
            walk_resources(resource.get("resources", {}))

    walk_resources(document.get("resources", {}))

    for schema_name, schema in document.get("schemas", {}).items():
        for value in enum_values(schema):
            lines.add(f"enum {schema_name} {value}")
        for property_name, node in schema.get("properties", {}).items():
            lines.add(f"prop {schema_name}.{property_name}")
            for value in enum_values(node):
                lines.add(f"enum {schema_name}.{property_name} {value}")

    return sorted(lines)


# ---------------------------------------------------------------------------------------------
# Deprecations page
# ---------------------------------------------------------------------------------------------

HEADING = re.compile(r"^(#{2,3})\s+(.*?)\s*(?:\{%.*?%\}|\{#[^}]*\})?\s*$")


class HtmlTableParser(HTMLParser):
    """Collect the rows of one HTML table body. Rows inside <thead> are skipped."""

    def __init__(self):
        super().__init__(convert_charrefs=True)
        self.rows = []
        self._in_thead = False
        self._row = None
        self._cell = None
        self._stack = []

    def _append(self, text):
        if self._cell is None:
            return
        if self._stack:
            self._stack[-1][2].append(text)
        else:
            self._cell.append(text)

    def handle_starttag(self, tag, attrs):
        tag = tag.lower()
        if tag == "thead":
            self._in_thead = True
        elif tag == "tr":
            if not self._in_thead:
                self._row = []
        elif tag in ("th", "td"):
            if not self._in_thead and self._row is not None:
                self._cell = []
                self._stack = []
        elif tag == "br":
            self._append(" ")
        elif tag in ("a", "code") and self._cell is not None:
            self._stack.append([tag, dict(attrs), []])

    def handle_endtag(self, tag):
        tag = tag.lower()
        if tag == "thead":
            self._in_thead = False
        elif tag in ("th", "td"):
            if self._cell is not None:
                self._row.append("".join(self._cell))
                self._cell = None
                self._stack = []
        elif tag == "tr":
            if self._row is not None:
                if self._row:
                    self.rows.append(self._row)
                self._row = None
        elif tag in ("a", "code") and self._stack:
            for index in range(len(self._stack) - 1, -1, -1):
                if self._stack[index][0] != tag:
                    continue
                entry = self._stack.pop(index)
                text = "".join(entry[2])
                if tag == "a" and entry[1].get("href"):
                    text = f"[{text}]({entry[1]['href']})"
                elif tag == "code":
                    text = f"`{text}`"
                self._append(text)
                break

    def handle_data(self, data):
        self._append(data)


def html_table_rows(text):
    """Return the body rows of the HTML table in text."""
    parser = HtmlTableParser()
    parser.feed(text)
    parser.close()
    return parser.rows


def deprecation_lines(text):
    """Turn the deprecations page into a sorted list of rows, one per model or agent.

    The page can contain Markdoc tables and HTML tables. Both kinds can appear on one page.

    A Markdoc table starts with {% table %} and ends with {% /table %}. Rows are separated by a
    line that holds only '---'. Each cell is a line that starts with '*'. The first row is the
    header.

    An HTML table is a <table> block. Rows inside <thead> are the header, and the parser skips
    them by tag, not by cell type. The first body row of a table can use <th> cells. Cell text
    can sit on its own lines with blank lines around it. The parser keeps backticks and links,
    decodes HTML entities, and collapses whitespace to one space.

    Headings can end with a Markdoc attribute ({% ... %}) or an HTML id ({#...}). The parser
    strips both suffixes before it uses a heading as the section name.
    """
    rows = []
    section_h2 = ""
    section_h3 = ""
    mode = None
    html_lines = []
    table_rows = []
    current = []

    def section_name():
        return f"{section_h2} / {section_h3}" if section_h3 else section_h2

    def add_rows(raw_rows):
        section = section_name()
        for row in raw_rows:
            cells = [re.sub(r"\s+", " ", cell).strip() for cell in row]
            # rstrip matters. A row with no replacement ends in an empty cell, and a snapshot file
            # reader strips trailing spaces. Without this, those rows never match their snapshot.
            rows.append(" | ".join([section] + cells).rstrip())

    def finish_markdoc_table():
        nonlocal current, table_rows
        if current:
            table_rows.append(current)
        add_rows(table_rows[1:])  # skip the header row
        table_rows = []
        current = []

    def finish_html_table(block):
        add_rows(html_table_rows(block))

    for raw in text.splitlines():
        stripped = raw.strip()

        if mode == "markdoc":
            if stripped.startswith("{% /table"):
                finish_markdoc_table()
                mode = None
            elif stripped == "---":
                table_rows.append(current)
                current = []
            elif stripped.startswith("*"):
                current.append(stripped[1:].strip())
            elif stripped and current:
                current[-1] += " " + stripped  # a cell that continues on the next line
            continue

        if mode == "html":
            html_lines.append(raw)
            if re.search(r"</table\s*>", raw, re.IGNORECASE):
                finish_html_table("\n".join(html_lines))
                html_lines = []
                mode = None
            continue

        match = HEADING.match(raw)
        if match:
            heading = match.group(2)
            if len(match.group(1)) == 2:
                section_h2 = heading
                section_h3 = ""
            else:
                section_h3 = heading
            continue

        if stripped.startswith("{% table"):
            mode = "markdoc"
            table_rows = []
            current = []
        elif re.match(r"<table\b", stripped, re.IGNORECASE):
            html_lines = [raw]
            if re.search(r"</table\s*>", raw, re.IGNORECASE):
                finish_html_table(raw)
                html_lines = []
            else:
                mode = "html"

    return sorted(rows)


# ---------------------------------------------------------------------------------------------
# Pricing page
# ---------------------------------------------------------------------------------------------

def notes_items(lines):
    """Return one collapsed text item for each paragraph or list item in the Notes section."""
    items = []
    current = []

    def flush():
        if current:
            text = collapse_whitespace(" ".join(current))
            if text:
                items.append(text)
            current.clear()

    for raw in lines:
        stripped = raw.strip()
        if not stripped:
            flush()
            continue
        match = re.match(r"^\*\s+(.*)$", stripped)
        if match:
            flush()
            current.append(match.group(1).strip())
        else:
            current.append(stripped)
    flush()
    return items


def pricing_snapshot(text):
    """Turn the pricing page into sorted snapshot lines and the count of table body rows.

    A table row reads: section | tier | cells. The tier is the last non-empty line before the
    table when that line is exactly Standard, Batch, Flex or Priority. Otherwise the tier is
    empty. Headings reset the tier.

    A blockquote reads: section | notice | text. The warning above the first model section uses
    Page as its section. The Notes section adds one line per paragraph or list item, in the form
    Notes | note | text.

    Other prose is ignored, because marketing edits would make noise.
    """
    lines = without_ai_agent_context(text).splitlines()
    out = []
    table_row_count = 0
    section_h2 = ""
    section_h3 = ""
    last_non_empty = ""
    mode = None
    html_lines = []
    table_tier = ""
    blockquote_lines = []
    in_notes = False
    notes_lines = []

    def section_name():
        return f"{section_h2} / {section_h3}" if section_h3 else section_h2

    def add_table_rows(raw_rows, tier):
        nonlocal table_row_count
        section = section_name()
        for row in raw_rows:
            cells = [collapse_whitespace(cell) for cell in row]
            out.append(" | ".join([section, tier] + cells).rstrip())
            table_row_count += 1

    def flush_blockquote():
        nonlocal blockquote_lines, last_non_empty
        if not blockquote_lines:
            return
        parts = []
        for raw in blockquote_lines:
            stripped = raw.strip()
            if stripped.startswith(">"):
                stripped = stripped[1:]
            parts.append(stripped.strip())
        content = collapse_whitespace(" ".join(part for part in parts if part))
        if content:
            section = section_name() or "Page"
            out.append(f"{section} | notice | {content}")
        last_non_empty = blockquote_lines[-1].strip()
        blockquote_lines = []

    def flush_notes():
        nonlocal notes_lines
        for item in notes_items(notes_lines):
            out.append(f"Notes | note | {item}")
        notes_lines = []

    for raw in lines:
        stripped = raw.strip()

        if mode == "html":
            html_lines.append(raw)
            if re.search(r"</table\s*>", raw, re.IGNORECASE):
                add_table_rows(html_table_rows("\n".join(html_lines)), table_tier)
                html_lines = []
                mode = None
            continue

        if blockquote_lines and not stripped.startswith(">"):
            flush_blockquote()

        match = HEADING.match(raw)
        if match:
            if in_notes:
                flush_notes()
                in_notes = False
            heading = match.group(2)
            if len(match.group(1)) == 2:
                section_h2 = heading
                section_h3 = ""
            else:
                section_h3 = heading
            last_non_empty = ""
            if heading == "Notes":
                in_notes = True
            continue

        if in_notes:
            notes_lines.append(raw)
            last_non_empty = stripped
            continue

        if stripped.startswith(">"):
            blockquote_lines.append(raw)
            last_non_empty = stripped
            continue

        if re.match(r"<table\b", stripped, re.IGNORECASE):
            table_tier = last_non_empty if last_non_empty in PRICING_TIERS else ""
            html_lines = [raw]
            if re.search(r"</table\s*>", raw, re.IGNORECASE):
                add_table_rows(html_table_rows(raw), table_tier)
                html_lines = []
            else:
                mode = "html"
            last_non_empty = ""
            continue

        if stripped:
            last_non_empty = stripped

    flush_blockquote()
    if in_notes:
        flush_notes()

    return sorted(out), table_row_count


def pricing_lines(text):
    """Return the sorted pricing snapshot lines for the page."""
    return pricing_snapshot(text)[0]


# ---------------------------------------------------------------------------------------------
# Changelog
# ---------------------------------------------------------------------------------------------

def changelog_date(heading):
    """Parse the visible date of a level-2 changelog heading."""
    match = re.match(r"^([A-Za-z]+)\s+(\d{1,2}),?\s+(\d{4})$", heading.strip())
    if not match:
        raise SourceError(f"Changelog heading is not a date: {heading}")
    visible = f"{match.group(1)} {match.group(2)} {match.group(3)}"
    try:
        return datetime.strptime(visible, "%B %d %Y").date()
    except ValueError as error:
        raise SourceError(f"Changelog heading is not a date: {heading}") from error


def changelog_lines(text):
    """Turn the release notes changelog into sorted lines, one per top-level list item.

    Each line reads: YYYY-MM-DD | text. Continuation lines, nested list items and later
    paragraphs of the same item belong to that item. Text outside a list item becomes its own
    line. Only sections dated CHANGELOG_SINCE or later are kept. A level-2 heading that is not a
    date makes the source broken.
    """
    lines = without_ai_agent_context(text).splitlines()
    out = []
    current_date = None
    include = False
    item = []
    outside = []

    def flush_item():
        nonlocal item
        if item and include:
            out.append(f"{current_date.isoformat()} | {collapse_whitespace(' '.join(item))}")
        item = []

    def flush_outside():
        nonlocal outside
        if outside and include:
            out.append(f"{current_date.isoformat()} | {collapse_whitespace(' '.join(outside))}")
        outside = []

    for raw in lines:
        match = HEADING.match(raw)
        if match and len(match.group(1)) == 2:
            flush_item()
            flush_outside()
            current_date = changelog_date(match.group(2))
            include = current_date >= CHANGELOG_SINCE
            continue

        if current_date is None or not include:
            continue

        if not raw.strip():
            flush_outside()
            continue

        if raw.startswith("*"):
            flush_outside()
            flush_item()
            item = [raw[1:].strip()]
            continue

        if raw[0] in " \t":
            content = raw.strip()
            if item:
                content = re.sub(r"^\*\s+", "", content)
                item.append(content)
            else:
                outside.append(content)
            continue

        flush_item()
        outside.append(raw.strip())

    flush_item()
    flush_outside()
    return sorted(out)


# ---------------------------------------------------------------------------------------------
# Snapshots and comparison
# ---------------------------------------------------------------------------------------------

def read_snapshot(path):
    """Read a snapshot file. Comment lines start with '#'. A missing file is an empty snapshot."""
    if not path.exists():
        return None
    lines = []
    for raw in path.read_text(encoding="utf-8").splitlines():
        line = raw.strip()
        if line and not line.startswith("#"):
            lines.append(line)
    return lines


def write_snapshot(path, header, lines):
    path.parent.mkdir(parents=True, exist_ok=True)
    text = "".join(f"# {line}\n" for line in header) + "".join(f"{line}\n" for line in lines)
    path.write_text(text, encoding="utf-8", newline="\n")


def compare(old, new):
    old_set, new_set = set(old), set(new)
    return sorted(new_set - old_set), sorted(old_set - new_set)


# ---------------------------------------------------------------------------------------------
# Report
# ---------------------------------------------------------------------------------------------

def neutralize_mentions(text):
    """Break GitHub mention tokens with a zero-width space after each @."""
    return text.replace("@", "@\u200b")


def format_report_row(row):
    """Wrap a row in a code span with enough backticks, and break mention tokens."""
    text = neutralize_mentions(collapse_whitespace(row))
    runs = [len(match) for match in re.findall(r"`+", text)]
    fence = "`" * (max(runs, default=0) + 1)
    return f"{fence} {text} {fence}"


def build_section(title, intro, blocks, limit):
    """Build one report section and cut its rows to fit the section character limit."""
    blocks = [(heading, rows) for heading, rows in blocks if rows]
    total_rows = sum(len(rows) for _, rows in blocks)
    lines = [f"## {title}", ""]
    if intro:
        lines.extend(intro)
        lines.append("")

    accepted = 0
    stopped = False
    reserve = 160
    for heading, rows in blocks:
        if stopped:
            break
        block_lines = []
        if heading:
            block_lines.extend([f"### {heading}", ""])
        accepted_here = 0
        for row in rows:
            row_line = f"- {format_report_row(row)}"
            candidate = lines + block_lines + [row_line]
            if len("\n".join(candidate)) + 1 + reserve > limit:
                stopped = True
                break
            block_lines.append(row_line)
            accepted += 1
            accepted_here += 1
        if accepted_here:
            lines.extend(block_lines)
            lines.append("")

    missing = total_rows - accepted
    if missing:
        noun = "row was" if missing == 1 else "rows were"
        lines.append(f"{missing} {noun} cut from this section. Run the script locally for the rest.")
        lines.append("")

    return "\n".join(lines).rstrip() + "\n"


def deprecation_section(added, removed):
    blocks = []
    if added:
        blocks.append(("Added or changed rows", added))
    if removed:
        blocks.append(("Removed or replaced rows", removed))
    intro = [
        "Each row reads: section, model, release date, shutdown date, replacement.",
        "A changed row shows as one removed row and one added row.",
    ]
    return build_section("Deprecations page", intro, blocks, SECTION_LIMITS["deprecations"])


def pricing_section(added, removed):
    blocks = []
    if added:
        blocks.append(("Added or changed rows", added))
    if removed:
        blocks.append(("Removed or replaced rows", removed))
    intro = [
        "Each table row reads: section, tier, then the row cells.",
        "A blockquote row reads: section, notice, text.",
        "A Notes row reads: Notes, note, text.",
        "A changed row shows as one removed row and one added row.",
        "A pricing change can need a change in GeminiCostGovernor.DefaultPricing.",
    ]
    return build_section("Pricing page", intro, blocks, SECTION_LIMITS["pricing"])


def changelog_section(added, removed):
    blocks = []
    if added:
        blocks.append(("Added or changed rows", added))
    if removed:
        blocks.append(("Removed or replaced rows", removed))
    intro = [
        "Each row reads: date, text.",
        f"Only sections dated {CHANGELOG_SINCE.isoformat()} or later are tracked.",
        "A changed row shows as one removed row and one added row.",
    ]
    return build_section("Changelog", intro, blocks, SECTION_LIMITS["changelog"])


def discovery_section(added, removed, old_revision, new_revision):
    blocks = []
    if added:
        blocks.append(("Added", added))
    if removed:
        blocks.append(("Removed", removed))
    intro = [
        f"Revision: `{old_revision}` in the snapshot, `{new_revision}` now.",
        "Each row is one method, field or enum value.",
    ]
    return build_section(
        "Gemini API discovery document (v1beta)",
        intro,
        blocks,
        SECTION_LIMITS["discovery"],
    )


def broken_section(source_name, reason, limit):
    reason = collapse_whitespace(reason)
    if len(reason) > 600:
        reason = reason[:597] + "..."
    intro = [
        "This source was not checked.",
        f"Reason: {format_report_row(reason)}",
    ]
    return build_section(f"{source_name} (broken)", intro, [], limit)


def write_report(path, sections):
    header = [
        "# Google drift report",
        "",
        "Google changed something that this library depends on, or a source could not be checked.",
        "The sections below say what. A broken source was not checked.",
        "Read each change, decide if the library needs a code change, and then update the snapshots:",
        "",
        "```",
        "python3 .github/scripts/google_drift_watch.py --update",
        "```",
        "",
    ]
    parts = ["\n".join(header)]
    parts.extend(section.rstrip("\n") for section in sections)
    text = "\n".join(parts) + "\n"
    if len(text) > MAX_REPORT_CHARS:
        text = text[:MAX_REPORT_CHARS] + "\n\n(The report was cut. Run the script locally for the rest.)\n"
    Path(path).write_text(text, encoding="utf-8", newline="\n")


# ---------------------------------------------------------------------------------------------
# Main
# ---------------------------------------------------------------------------------------------

def source_definitions():
    """Return the four sources in report order, using the current module paths."""
    return [
        {
            "key": "deprecations",
            "name": "Deprecations page",
            "url": DEPRECATIONS_URL,
            "snapshot": DEPRECATIONS_SNAPSHOT,
            "arg": "deprecations_file",
        },
        {
            "key": "pricing",
            "name": "Pricing page",
            "url": PRICING_URL,
            "snapshot": PRICING_SNAPSHOT,
            "arg": "pricing_file",
        },
        {
            "key": "changelog",
            "name": "Changelog",
            "url": CHANGELOG_URL,
            "snapshot": CHANGELOG_SNAPSHOT,
            "arg": "changelog_file",
        },
        {
            "key": "discovery",
            "name": "Gemini API discovery document (v1beta)",
            "url": DISCOVERY_URL,
            "snapshot": DISCOVERY_SNAPSHOT,
            "arg": "discovery_file",
        },
    ]


def read_source_text(file_path, url):
    """Read a source from a test file or download it."""
    if file_path:
        return Path(file_path).read_text(encoding="utf-8")
    return fetch(url)


def parse_source(key, text):
    """Parse one source and check its minimum size. Raises SourceError when it is broken."""
    if key == "deprecations":
        lines = deprecation_lines(text)
        if len(lines) < MIN_DEPRECATION_ROWS:
            raise SourceError(
                f"Format changed. Found {len(lines)} deprecation rows (need {MIN_DEPRECATION_ROWS})."
            )
        return {"lines": lines}
    if key == "pricing":
        lines, table_row_count = pricing_snapshot(text)
        if table_row_count < MIN_PRICING_ROWS:
            raise SourceError(
                f"Format changed. Found {table_row_count} pricing table rows (need {MIN_PRICING_ROWS})."
            )
        return {"lines": lines}
    if key == "changelog":
        lines = changelog_lines(text)
        if len(lines) < MIN_CHANGELOG_LINES:
            raise SourceError(
                f"Format changed. Found {len(lines)} changelog lines (need {MIN_CHANGELOG_LINES})."
            )
        return {"lines": lines}
    if key == "discovery":
        try:
            document = json.loads(text)
        except ValueError as error:
            raise SourceError(f"Invalid JSON: {error}") from error
        if not isinstance(document, dict):
            raise SourceError("Discovery document is not a JSON object.")
        lines = discovery_lines(document)
        if len(lines) < MIN_DISCOVERY_LINES:
            raise SourceError(
                f"Format changed. Found {len(lines)} discovery lines (need {MIN_DISCOVERY_LINES})."
            )
        return {"lines": lines, "revision": document.get("revision", "unknown")}
    raise ValueError(f"Unknown source key: {key}")


def snapshot_revision(path):
    """Read the revision comment from the discovery snapshot."""
    for raw in path.read_text(encoding="utf-8").splitlines():
        if raw.startswith("# Revision:"):
            return raw.split(":", 1)[1].strip()
    return "unknown"


def main(argv):
    parser = argparse.ArgumentParser(
        description="Compare Google's API, deprecation, pricing and changelog pages with the snapshots."
    )
    parser.add_argument(
        "--update",
        action="store_true",
        help="Rewrite all four snapshots and exit 0. Writes nothing if a source is broken.",
    )
    parser.add_argument("--report", default="drift-report.md", help="Where to write the Markdown report.")
    parser.add_argument("--discovery-file", help="Read the discovery document from this file. For tests.")
    parser.add_argument("--deprecations-file", help="Read the deprecations page from this file. For tests.")
    parser.add_argument("--pricing-file", help="Read the pricing page from this file. For tests.")
    parser.add_argument("--changelog-file", help="Read the changelog from this file. For tests.")
    args = parser.parse_args(argv)

    sources = source_definitions()
    loaded = {}
    broken = {}
    for source in sources:
        key = source["key"]
        try:
            text = read_source_text(getattr(args, source["arg"]), source["url"])
            loaded[key] = parse_source(key, text)
        except (RuntimeError, OSError, ValueError, SourceError) as error:
            broken[key] = str(error)

    if args.update:
        if broken:
            for source in sources:
                key = source["key"]
                if key in broken:
                    print(f"{source['name']}: {broken[key]}", file=sys.stderr)
            print("No snapshots were written because a source is broken.", file=sys.stderr)
            return 2
        discovery = loaded["discovery"]
        deprecations = loaded["deprecations"]
        pricing = loaded["pricing"]
        changelog = loaded["changelog"]
        write_snapshot(
            DISCOVERY_SNAPSHOT,
            [
                f"Source: {DISCOVERY_URL}",
                f"Revision: {discovery['revision']}",
                "One line per method, field or enum value. Written by google_drift_watch.py --update.",
            ],
            discovery["lines"],
        )
        write_snapshot(
            DEPRECATIONS_SNAPSHOT,
            [
                f"Source: {DEPRECATIONS_URL}",
                "One line per table row. Written by google_drift_watch.py --update.",
            ],
            deprecations["lines"],
        )
        write_snapshot(
            PRICING_SNAPSHOT,
            [
                f"Source: {PRICING_URL}",
                "Table rows: section | tier | cells. Blockquotes: section | notice | text. Notes: Notes | note | text.",
                "Written by google_drift_watch.py --update.",
            ],
            pricing["lines"],
        )
        write_snapshot(
            CHANGELOG_SNAPSHOT,
            [
                f"Source: {CHANGELOG_URL}",
                f"One line per list item or outside paragraph for sections dated {CHANGELOG_SINCE.isoformat()} or later.",
                "Written by google_drift_watch.py --update.",
            ],
            changelog["lines"],
        )
        print(
            "Snapshots updated: "
            f"{len(deprecations['lines'])} deprecation rows, "
            f"{len(pricing['lines'])} pricing lines, "
            f"{len(changelog['lines'])} changelog lines, "
            f"{len(discovery['lines'])} discovery lines."
        )
        return 0

    results = {}
    for source in sources:
        key = source["key"]
        if key in broken:
            continue
        snapshot_path = source["snapshot"]
        old = read_snapshot(snapshot_path)
        if old is None:
            broken[key] = f"Snapshot file is missing: {snapshot_path.name}"
            continue
        added, removed = compare(old, loaded[key]["lines"])
        results[key] = (added, removed)

    changed = any(added or removed for added, removed in results.values())
    has_broken = bool(broken)
    if has_broken and changed:
        code = 3
    elif has_broken:
        code = 2
    elif changed:
        code = 1
    else:
        code = 0

    for source in sources:
        key = source["key"]
        if key in broken:
            print(f"{source['name']}: {broken[key]}", file=sys.stderr)
        else:
            added, removed = results[key]
            print(
                f"{source['name']}: {len(added)} added or changed, "
                f"{len(removed)} removed or replaced."
            )

    if code == 0:
        print("No drift.")
        return 0

    sections = []
    for source in sources:
        key = source["key"]
        if key in broken:
            sections.append(broken_section(source["name"], broken[key], SECTION_LIMITS[key]))
            continue
        added, removed = results[key]
        if not (added or removed):
            continue
        if key == "deprecations":
            sections.append(deprecation_section(added, removed))
        elif key == "pricing":
            sections.append(pricing_section(added, removed))
        elif key == "changelog":
            sections.append(changelog_section(added, removed))
        elif key == "discovery":
            old_revision = snapshot_revision(source["snapshot"])
            new_revision = loaded["discovery"].get("revision", "unknown")
            sections.append(discovery_section(added, removed, old_revision, new_revision))

    write_report(args.report, sections)
    if code == 3:
        print(f"Drift found and a source is broken. Report written to {args.report}.")
    elif code == 2:
        print(f"A source is broken. Report written to {args.report}.")
    else:
        print(f"Drift found. Report written to {args.report}.")
    return code


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
