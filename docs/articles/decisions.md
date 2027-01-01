# Decisions

Google's Decisions API (`POST /v1beta/decisions`) answers questions about text, images, audio,
video and documents. `IDecisionService` wraps the endpoint and returns typed answers for three
question types: `noul` (yes or no), `choice` and `score`. In the examples, `decisions` is
`IDecisionService`. `AddGemini` registers it with the other services. Version 6.18.0 adds it.

```csharp
var response = await decisions.DecideAsync(
    "The blue mug I ordered on Monday arrived cracked on Wednesday.",
    new Dictionary<string, DecisionQuestion>
    {
        ["cracked"] = DecisionQuestion.Noul(
            "Did the mug arrive cracked?",
            "The mug arrived cracked.",
            "The mug did not arrive cracked."),
        ["color"] = DecisionQuestion.Choice(
            "What color is the mug?",
            new Dictionary<string, string?>
            {
                ["red"] = "A red mug",
                ["blue"] = "A blue mug",
                ["green"] = "A green mug",
            }),
        ["damage"] = DecisionQuestion.Score(
            "How damaged is the mug?",
            ["Undamaged", "Slightly damaged", "Severely damaged"]),
    });

Console.WriteLine(response.GetChoice("color"));
```

The string overload sends one text block. Use the `IReadOnlyList<DecisionInput>` overload for media
or several text blocks. A null `model` uses `GeminiConstants.Models.RecommendedDecision`, which is
`gemini-decision-2`. Pass `gemini-decision-1` to use the older model.

## Question types

### Noul (yes or no)

`DecisionQuestion.Noul` makes a `noul` question. Both descriptions are optional. The criteria are
omitted when both are null, and one missing description is omitted on its own.

```csharp
var question = DecisionQuestion.Noul(
    "Did the mug arrive cracked?",
    trueDescription: "The mug arrived cracked.",
    falseDescription: "The mug did not arrive cracked.");

var response = await decisions.DecideAsync(mugSentence, new Dictionary<string, DecisionQuestion>
{
    ["cracked"] = question,
});
double noul = response.GetNoul("cracked");
```

`noul` is the probability of yes. Its `confidence` is the higher of `noul` and `1 - noul`, so a
high confidence can mean a clear no.

### Choice

`DecisionQuestion.Choice` takes a map of option IDs to descriptions. The map must have 2 to 255
options. An empty description or a null description is kept in the JSON. Google accepts both.

```csharp
var question = DecisionQuestion.Choice(
    "What color is the mug?",
    new Dictionary<string, string?>
    {
        ["red"] = "A red mug",
        ["blue"] = "A blue mug",
        ["unknown"] = null,
    });

var response = await decisions.DecideAsync(mugSentence, new Dictionary<string, DecisionQuestion>
{
    ["color"] = question,
});
string choice = response.GetChoice("color");
```

### Score

`DecisionQuestion.Score` takes 2 to 255 level descriptions. Put the lowest level first. The score
is the average of the levels, weighted by their probabilities.

```csharp
var question = DecisionQuestion.Score(
    "How damaged is the mug?",
    ["Undamaged", "Slightly damaged", "Severely damaged"]);

var response = await decisions.DecideAsync(mugSentence, new Dictionary<string, DecisionQuestion>
{
    ["damage"] = question,
});
double score = response.GetScore("damage");
```

## Several questions in one call

Send questions in one map. The model never sees the keys. Each key must match `[A-Za-z0-9_-]+` and be
1 to 64 characters.

```csharp
var response = await decisions.DecideAsync(
    "The blue mug I ordered on Monday arrived cracked on Wednesday.",
    new Dictionary<string, DecisionQuestion>
    {
        ["cracked"] = DecisionQuestion.Noul("Did the mug arrive cracked?"),
        ["color"] = DecisionQuestion.Choice(
            "What color is the mug?",
            new Dictionary<string, string?> { ["red"] = "Red", ["blue"] = "Blue" }),
        ["damage"] = DecisionQuestion.Score(
            "How damaged is the mug?",
            ["None", "Minor", "Severe"]),
    });
```

Read answers by key. The order of answers and map keys can change between equal requests. `Answers`
also carries `Type`, `Confidence`, `Probabilities` and `Legend` when Google returns them.

A confident answer can still be wrong. In our probe, Google returned 0.88 for a code that was not
on the page we asked it to read. Test your thresholds on your own data. Google says to recalibrate
thresholds when you change between the two models.

## Media input

Use `DecisionInput.FromBytes` for inline media and `DecisionInput.FromUri` for a Files API URI or a
public URL. The factory sets `Type` from the MIME type: `image/*` gives `image`, `audio/*` gives
`audio`, `video/*` gives `video`, and everything else gives `document`.

```csharp
var image = DecisionInput.FromBytes(File.ReadAllBytes("chart.png"), "image/png");
image.Resolution = "low";

var response = await decisions.DecideAsync(
    [image],
    new Dictionary<string, DecisionQuestion>
    {
        ["shape_color"] = DecisionQuestion.Choice(
            "What shape and color is in the image?",
            new Dictionary<string, string?>
            {
                ["red_circle"] = "A red circle",
                ["blue_square"] = "A blue square",
            }),
    });
```

`Resolution` accepts `low`, `medium` or `high`. `ultra_high` works for images only. Google returns
HTTP 400 for `ultra_high` on video or PDF. Do not use audio resolution.

Use `Processing` to read only some pages of a PDF. It is raw JSON (`JsonNode` from
`System.Text.Json.Nodes`). `start_page` counts from 1. This example reads page 2 only:

```csharp
var pdf = DecisionInput.FromBytes(pdfBytes, "application/pdf");
pdf.Processing = JsonNode.Parse("""
    {"type":"static","page_options":{"start_page":2,"end_page":2}}
    """);

var response = await decisions.DecideAsync(
    [pdf],
    new Dictionary<string, DecisionQuestion>
    {
        ["page_two"] = DecisionQuestion.Noul(
            "Does the document contain PAGE-TWO-2222?",
            "The document contains PAGE-TWO-2222.",
            "The document does not contain PAGE-TWO-2222."),
    });
```

The probe tested these live: PNG, PDF, WAV, AVI, DOCX, XLSX, a public image URL and a Files API
file. It did not test blocked input, YouTube URLs, large question maps, long input, CSV or the other
Office types. Google's reference also lists CSV, DOCX, DOC, DOTX, ODT, XLSX, XLS, ODS, PPTX, PPT and
ODP; the guide lists only PDF.

## Reading the answers

`DecisionResponse.GetNoul(key)`, `GetChoice(key)` and `GetScore(key)` return one typed value. An
unknown key throws `KeyNotFoundException`. Asking for the wrong type throws
`InvalidOperationException` with the key, the expected type and the real type. `DecisionAnswer`
keeps all answer fields nullable. An unknown answer `type` deserializes without an error.

## Errors and blocked input

Blocked input throws `GeminiContentException`. All other API errors throw `GeminiApiException`. For
those, read `InteractionErrorCode` first. If it is null, read `Status`. `StatusCode` is the HTTP
status. The numeric error shape fills `Error`, `Status` and `ErrorCode`.

Google documents two blocked-input forms:

- HTTP 400 with code `safety`, `prohibited_content`, `blocklist`, `image_safety` or
  `content_blocked`. The library throws `GeminiContentException` with `BlockReason` set to the code
  and the `GeminiApiException` as the inner exception.
- HTTP 200 with `prompt_feedback.block_reason`. The library records usage and spend, then throws
  `GeminiContentException` with `BlockReason` set to the code.

We have not seen a blocked response live. Both forms come from Google's pages.

## Cost

Both models cost $0.10 per 1,000,000 input tokens. Output tokens have no price. `DecideAsync`
records usage and spend through the shared cost governor, so `BudgetOptions` applies to it too.

## DI and HTTP handlers

`AddGemini` registers `IDecisionService`. The service sends requests through the configured
`HttpClient` pipeline for `GeminiClient`. A custom `IGeminiClient` does not affect this service.
Handlers on the HTTP pipeline do.
