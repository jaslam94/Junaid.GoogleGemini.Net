# Plan: Decisions API for Junaid.GoogleGemini.Net

Status: probe phase. No library code is written yet. This plan replaces section 5.5 of
`PLAN-gemini-landscape-2026-11.md`. That section had older facts (Decision 1 only, no YouTube, lower
rate limits). I did not edit the old file.

## 1. Goal

Add typed support for Google's Decisions API if the probe shows that the endpoint and its shapes
behave as documented. The API answers `noul` (yes or no), `choice` and `score` questions about
text, images, audio, video and documents.

## 2. Facts from Google's pages, read on 2026-12-31

Sources, all under `https://aistudio.google.com`:

- `/docs/decisions-api.md`
- `/docs/models/gemini-decision-2.md`
- `/docs/pricing.md`
- `/docs/rate-limits.md`
- `/docs/api-errors.md`
- `/api-reference/decisions.md`
- `/api-reference/decisions/create-decision.md`

Request: `POST https://generativelanguage.googleapis.com/v1beta/decisions`, with the
`x-goog-api-key` header and `snake_case` JSON.

- `model`: `gemini-decision-2` (2026-12-15) or `gemini-decision-1` (2026-11-11). No shutdown date.
- `input`: a string, one content block, or an array of blocks. Blocks use the Interactions API
  format:
  - `text`: `{type, text}`.
  - `image`, `audio`, `video` or `document`: `{type, data or uri, mime_type}`, plus optional
    `resolution` (not for audio) and `processing`.
  - No conversation history, tool blocks or thought blocks. No `gs://` URIs.
- `questions`: a map of 1 to 1,000 questions. Keys match `[A-Za-z0-9_-]+` and are 1 to 64
  characters. The model never sees the keys. Each question has `type`, `instructions` (a string,
  a text block or an array of text blocks) and `criteria`:
  - `noul`: `criteria` optional, `{true_description, false_description}`.
  - `choice`: `criteria` required, a map of 2 to 255 option IDs to descriptions. `""` is allowed.
    Option IDs are 1 to 128 characters. Google sorts them in UTF-8 byte order.
  - `score`: `criteria` required, an array of 2 to 255 non-empty level descriptions, lowest first.

Response: `{"answers": {key: answer}, "usage": {...}}`.

- `noul`: `{type, noul, confidence}`.
- `choice`: `{type, choice, probabilities, confidence}`.
- `score`: `{type, score, legend, probabilities, confidence}`. `legend` and `probabilities` use
  `"0"`, `"1"` and so on as keys.
- `usage` has the Interactions API shape. `total_output_tokens` is always 0.
- Decision 1 returns `noul` from 0.01 to 0.99, and its score `confidence` is the highest
  probability. Decision 2 covers 0 to 1, and its score `confidence` reflects the spread. Google says
  sibling questions can shift its numbers a little.

Limits and prices:

- Input limit: 262,144 tokens. Inline data: 100 MB per request, 50 MB for PDF. External URLs:
  15 MB each.
- `resolution`: `low`, `medium`, `high`; `ultra_high` for images only. `ultra_high` on video or PDF
  returns HTTP 400.
- Price for both models: $0.10 per 1M input tokens. No output price. Free tier: free of charge.
- Rate limits for both models: free tier 200 RPM, 50,000 TPM, 10,000 RPD; Tier 1 4,500 RPM,
  3,000,000 TPM, 150,000 RPD.
- Not supported: caching, Batch, Flex, Priority, tools, thinking.
- Errors: `{"error": {"code": "<string>", "message": "..."}}`, as in the Interactions API.

Drift: the `v1beta` discovery document (revision 20261229) has no `decisions` method or schema.
`google_drift_watch.py` cannot see a change to this endpoint's schema.

## 3. Where Google's pages differ

1. Blocked input. The guide says HTTP 400 with code `safety`, `prohibited_content`, `blocklist`,
   `image_safety` or `content_blocked`. The reference says `prompt_feedback`
   `{block_reason, block_reason_message}` with empty `answers`.
2. Document types. The guide says `application/pdf` only. The reference also lists CSV, DOCX, DOC,
   DOTX, ODT, XLSX, XLS, ODS, PPTX, PPT and ODP.

## 4. Probe questions

The opt-in probe is `DecisionsProbeLiveTests` in the integration test project. It uses raw JSON,
one `HttpClient` per test, no retry handler and `[RequiresFreeProbeOptIn]` because it runs on the
free key. It uses only synthetic input. It continues after an error. On HTTP 429 or 503 it waits 20
seconds and retries once. It fails a test only when A1, A4 or a model lookup in D does not return
HTTP 200. It keeps the total under 40,000 input tokens.

Run it on its own:

```shell
gh workflow run integration.yml --ref BRANCH -f filter=FullyQualifiedName~DecisionsProbe
```

| Group | Call | Result |
|---|---|---|
| A1 | Decision 2, string input "The blue mug I ordered on Monday arrived cracked on Wednesday.", with one `noul`, one `choice` (3 options, one with `""` as its description, one ID with a space) and one `score` (3 levels) | |
| A2 | The same request again; check whether every number is equal | |
| A3 | The same input with only the `noul` question; compare `total_input_tokens` and `noul` with A1 | |
| A4 | Call A1 on `gemini-decision-1` | |
| A5 | `noul` with only `true_description`, and instructions as an array of two text blocks | |
| A6 | A `choice` option with `null` as its description | |
| B1 | Decision 2, one text block as an object, not in an array | |
| B2 | Two text blocks, the first one a serialized JSON object | |
| B3 | Inline PNG (`ImageFixtures.RedCircle`), default resolution, choice question on shape and color | |
| B4 | The same PNG with `resolution: "low"` | |
| B5 | Inline PDF (`PdfFixtures.BuildThreePagePdf`), `noul`: does the document contain `PAGE-THREE-3333`? | |
| B6 | The same with `processing` `{"type":"static","page_options":{"start_page":2,"end_page":2}}` | |
| B7 | The same as B5 with `page_options` `{"content_layers":["page_text"]}` | |
| B8 | The same PDF through the Files API as `uri`, deleted in `finally` | |
| B9 | Inline WAV, 2 seconds of silence (`AudioFixtures`), `noul`: does a person speak? | |
| B10 | Inline AVI (`VideoFixtures`) as `video/avi`, `noul`: is the picture red? | |
| B11 | Inline DOCX (`OfficeFixtures`), `noul` on the codeword | |
| B12 | Inline XLSX (`OfficeFixtures`), `noul` on the codeword | |
| B13 | Image by public URL `https://storage.googleapis.com/generativeai-downloads/images/spill.jpg`, `resolution: "low"` | |
| B14 | The B10 file as `video/x-msvideo`, the type that the library uses for `.avi`. Google lists only `video/avi` | |
| C1 | Unknown model name | |
| C2 | Model `gemini-3.8-flash` | |
| C3 | Unknown top-level field | |
| C4 | Question key `"bad key!"` | |
| C5 | `choice` with one option | |
| C6 | `score` with one level | |
| C7 | `choice` without `criteria` | |
| C8 | Empty `questions` map | |
| C9 | Empty string input | |
| C10 | `resolution: "ultra_high"` on the PDF | |
| C11 | An invalid API key (a fixed fake string) | |
| D1 | `GET models/gemini-decision-2`; print the body | |
| D2 | `GET models/gemini-decision-1`; print the body | |

For every call the probe prints the label, HTTP status, elapsed milliseconds and the complete
response body. After a 200 in A and B it also prints the names of any response fields that section 2
does not list, whether the `choice` and `score` probabilities sum to 1 (tolerance 0.02), and
`usage`. It never prints the request body, media data, the API key or the upload URL.

## 5. Design questions for the maintainer

No decisions yet.

a. Service shape. `TranscriptionService` and `GeminiClient.PostInteractionAsync` are the closest
   code. They already handle the string error code, the usage mapping, the cost governor, rate
   limits and telemetry. Would a Decisions service get a new `IGeminiClient` member, or reuse an
   existing path? Adding a member to a public interface can break users who implement
   `IGeminiClient` themselves, and package validation compares the public API with `6.17.0`.
b. How should the library report blocked input, so that both documented forms reach the caller
   clearly: an HTTP 400 error with one of the safety codes, or a 200 with `prompt_feedback` and empty
   `answers`?
c. How should the library model the three answer types on `net8.0`, `net10.0` and `netstandard2.0`:
   one answer type with nullable members, a discriminator, or a custom converter?
d. A later adapter. `Microsoft.Extensions.AI.Abstractions` 11.1.0 has an experimental
   `IDecisionClient` (`MEAI001`; dotnet/extensions PRs #7795, #7796, #7999, and #7957 for OpenAI).
   Our adapter references 10.6.0, and 11.0.0 does not have the type. Record this as separate work.
