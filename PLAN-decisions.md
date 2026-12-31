# Plan: Decisions API for Junaid.GoogleGemini.Net

Status: the probe ran on 2026-12-31 and passed. No library code is written yet. This plan replaces section 5.5 of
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
| A1 | Decision 2, string input "The blue mug I ordered on Monday arrived cracked on Wednesday.", with one `noul`, one `choice` (3 options, one with `""` as its description, one ID with a space) and one `score` (3 levels) | 200, 220 tokens. `noul` 0.9956. `choice` "blue mug", 0.9863. `score` 1.348, `confidence` 0.5236, highest probability 0.6173. Each probability map sums to 1 |
| A2 | The same request again; check whether every number is equal | 200. Every number is equal. The order of the answers and of the map keys changed |
| A3 | The same input with only the `noul` question; compare `total_input_tokens` and `noul` with A1 | 200, 94 tokens. `noul` is equal to A1 |
| A4 | Call A1 on `gemini-decision-1` | 200, 244 tokens. `noul` 0.9756. `score` 1.627, `confidence` 0.6368, equal to the highest probability |
| A5 | `noul` with only `true_description`, and instructions as an array of two text blocks | 200, 95 tokens. `noul` 0.9918 |
| A6 | A `choice` option with `null` as its description | 200, 93 tokens. `null` is accepted. "blue" 0.9968 |
| B1 | Decision 2, one text block as an object, not in an array | 200, 94 tokens. Equal to A3 |
| B2 | Two text blocks, the first one a serialized JSON object | 200, 110 tokens. `noul` 0.9929 |
| B3 | Inline PNG (`ImageFixtures.RedCircle`), default resolution, choice question on shape and color | 200. "red_circle" 0.9975. 1,089 image tokens |
| B4 | The same PNG with `resolution: "low"` | 200. "red_circle" 0.9974. 256 image tokens |
| B5 | Inline PDF (`PdfFixtures.BuildThreePagePdf`), `noul`: does the document contain `PAGE-THREE-3333`? | 200. `noul` 0.9993. 1,560 image and 241 text tokens |
| B6 | The same with `processing` `{"type":"static","page_options":{"start_page":2,"end_page":2}}` | 200. 520 image and 133 text tokens, so the slice worked. `noul` 0.8799, which is a wrong yes: page 2 holds `PAGE-TWO-2222` |
| B7 | The same as B5 with `page_options` `{"content_layers":["page_text"]}` | 200. `noul` 0.9980. 171 text tokens and no image tokens |
| B8 | The same PDF through the Files API as `uri`, deleted in `finally` | 200. Equal to B5. The file delete returned 200 |
| B9 | Inline WAV, 2 seconds of silence (`AudioFixtures`), `noul`: does a person speak? | 200. `noul` 0.1595, `confidence` 0.8405. 60 audio tokens |
| B10 | Inline AVI (`VideoFixtures`) as `video/avi`, `noul`: is the picture red? | 200. `noul` 0.9904. 128 image and 10 audio tokens |
| B11 | Inline DOCX (`OfficeFixtures`), `noul` on the codeword | 200, 113 text tokens. `noul` 0.9816 |
| B12 | Inline XLSX (`OfficeFixtures`), `noul` on the codeword | 200, 116 text tokens. `noul` 0.9916 |
| B13 | Image by public URL `https://storage.googleapis.com/generativeai-downloads/images/spill.jpg`, `resolution: "low"` | 200. `noul` 0.9920. 266 image tokens |
| B14 | The B10 file as `video/x-msvideo`, the type that the library uses for `.avi`. Google lists only `video/avi` | 200. Accepted, and equal to B10 |
| C1 | Unknown model name | 404 `not_found` |
| C2 | Model `gemini-3.8-flash` | 404 `not_found` |
| C3 | Unknown top-level field | 400 `invalid_request`: `Unknown parameter 'unknown_field'.` |
| C4 | Question key `"bad key!"` | 400 `invalid_request`. The message gives the key rule |
| C5 | `choice` with one option | 400 `invalid_request`: `must have between 2 and 255 options` |
| C6 | `score` with one level | 400 `invalid_request`: `must have between 2 and 255 levels` |
| C7 | `choice` without `criteria` | 400 `invalid_request`: `missing field` |
| C8 | Empty `questions` map | 400 `invalid_request`: `Request must contain at least one question.` |
| C9 | Empty string input | 400 `invalid_request`: `Missing text in content of type text.` |
| C10 | `resolution: "ultra_high"` on the PDF | 400 `invalid_request`. The message lists `LOW`, `MEDIUM` and `HIGH` |
| C11 | An invalid API key (a fixed fake string) | 400 with the `generateContent` error shape: `code` is the number 400, `status` is `INVALID_ARGUMENT` |
| D1 | `GET models/gemini-decision-2`; print the body | 200. Method `createDecision`, input limit 262,144, output limit 1 |
| D2 | `GET models/gemini-decision-1`; print the body | 200. The same values as D1 |

For every call the probe prints the label, HTTP status, elapsed milliseconds and the complete
response body. After a 200 in A and B it also prints the names of any response fields that section 2
does not list, whether the `choice` and `score` probabilities sum to 1 (tolerance 0.02), and
`usage`. It never prints the request body, media data, the API key or the upload URL.

### What the results mean

Run 52981865136 on commit `053f843`, 2026-12-31, free key. All four tests passed. There was no HTTP
429. The successful calls used about 8,300 input tokens in total.

- The endpoint and its answer shapes match the reference. No response had a field that section 2
  does not list.
- Read answers, probabilities and legends by key. The order changes between equal requests.
- For `noul`, `confidence` is the higher of `noul` and `1 - noul`. A high value can mean a clear no.
- For `score`, the value is the average of the levels, weighted by their probabilities.
- A high number does not prove that the answer is right. B6 returned 0.88 for text on a page that we
  did not ask Google to read. Google's reference says that `start_page` is 1-indexed. The docs must
  tell users to test their thresholds on their own data.
- DOCX and XLSX work. The reference is right for these two types, and the guide's list is incomplete.
  B11 and B12 have no control question with a wrong codeword.
- The library does not need to change `video/x-msvideo` to `video/avi`.
- Errors have two shapes. C1 to C10 use the string `code`. C11 uses the numeric `code`. A service
  must read both.

Not tested: blocked input, YouTube URLs, large question maps, long input, the other Office types,
CSV, and billing on the paid tier.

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
