# Files & context caching

## Files API

Upload large media once and reference it by URI instead of inlining bytes. Inject `IFileService`.

```csharp
var file = await files.UploadFileAsync(bytes, "video/mp4", "clip.mp4");

// Video/audio must finish processing before use:
await files.WaitUntilActiveAsync(file.Name!);

// Other operations:
var info = await files.GetFileAsync(file.Name!);
var list = await files.ListFilesAsync(pageSize: 20);
var bytes = await files.DownloadFileAsync(file.Name!);
await files.DeleteFileAsync(file.Name!);
```

Uploads use the resumable protocol over a dedicated HttpClient. Reference an uploaded file in a
request with a `FileData` part (`MimeType` + `FileUri`). `DownloadFileAsync` fetches a file's raw
bytes back; the [Batch API](batch-api.md) uses it internally to retrieve file-based results, but it
works for any uploaded file.

## Video and media processing

Set `Part.MediaProcessing` to choose how the model reads a video part. The values are in
`GeminiConstants.MediaProcessing`. Google ignores the field on parts that are not video.

- `AUTO` lets the server pick static or agentic processing. Google says Gemini Helium uses this
  default only for supported Google SDK versions when you omit the field. Direct REST callers and
  third-party SDKs get `STATIC` when they omit it. Google says an explicit `AUTO` always works.
  Live-verified on 2026-12-27 (run 52078992752): an explicit `AUTO` on a short video clip was
  accepted on Gemini Helium. The answer was correct, and the call used 189 prompt tokens. Google
  says `AUTO` together with `VideoMetadata` returns HTTP 400. Set `STATIC` when you send video
  metadata. The library does not block that combination.
- `STATIC` extracts frames at a fixed rate and puts all of them in the context. Leaving the field
  unset gives `STATIC` in this library. Google says this is also true on Gemini Helium, because the
  AUTO default applies only to its own SDKs.
- `AGENTIC` lets the model navigate the video and ask for transcripts, frames, or audio as it needs
  them. Google says it uses up to 88% fewer tokens on long videos.

We tested `STATIC` and `AGENTIC` on 2026-10-10 against `gemini-3.8-flash` with two real clips of
about 10 seconds:

- Unset and `STATIC` gave the same result (671 prompt tokens).
- `AGENTIC` answered correctly. Its response also holds `toolCall` and `toolResponse` parts, which
  the library does not model. `Text()` still returns the answer.
- `AGENTIC` reports the video as `ToolUsePromptTokenCount` and leaves `PromptTokenCount` at 11.
  Cost governance counts those tokens as input (see [Cost governance](cost-governance.md)). The
  OpenTelemetry token metrics do not (see [Observability](observability.md)).
- On these short clips, `AGENTIC` used slightly more input tokens (723 against 671).

On 2026-10-12 we tested one long video: a 5-minute screen recording of 20 MB, with the prompt
"Summarize what happens in this video in three sentences." The `STATIC` call used 24,149 tokens in
total. The `AGENTIC` call used 4,483, and 3,461 of those were tool-use tokens. That is 81% fewer. It is
one clip, one prompt and one run, so the saving on your video can differ. Short clips can cost more
in agentic mode, so use it for long videos.

Use the Files API for a large video. A file that you upload works in agentic mode with or without a
`MimeType` on the `FileData` part. For an external URL, set `MimeType`. Without it, the API returned
HTTP 400 ("mime_type must be set when media_processing is specified"). A public YouTube URL returned
HTTP 403 on our project.

## Context caching

Cache a large, reused payload (long context, system instruction, tools) once, then reference it by
name from later requests to save tokens and latency. Inject `ICachingService`.

```csharp
var cache = await caching.CreateAsync(new CachedContent
{
    Model = "models/gemini-3.8-flash",
    Contents = [ /* large shared context */ ],
    Ttl = "3600s",
});

var answer = await gemini.GenerateAsync(
    "Summarize the document.",
    new GeminiRequestOptions { CachedContent = cache.Name });

// Manage the cache:
await caching.UpdateTtlAsync(cache.Name!, "7200s");
var all = await caching.ListAsync();
await caching.DeleteAsync(cache.Name!);
```

The response's `Usage.CachedContentTokenCount` shows how many tokens were served from the cache.

> **Note:** context caching requires a billing-enabled API key. The free tier allows zero
> cached-content storage, so `CreateAsync` fails there with a `TotalCachedContentStorageTokensPerModelFreeTier`
> error. Cached content also has a per-model minimum token count (for example, roughly 1,024 for Gemini 2.5 Flash).

> **Note:** the Gemini 4 models (`gemini-helium`, `gemini-4-hydrogen`, `gemini-4-carbon`,
> `gemini-4-argon` and `gemini-4-neon`) do not support explicit caching. `CreateAsync` returned
> HTTP 400 ("Explicit caching is not supported") for Hydrogen and Carbon in our live tests on
> 2026-11-16. On 2026-12-06 we checked Argon and Neon too, and both returned the same error.
> Live-verified on 2026-12-27: `CreateAsync` returned HTTP 400 for Helium too. These models use
> implicit caching instead. It works for prompts of 4,096 tokens or more, and Google
> takes 95% off the cached input. You do not create anything. Google advises you to put large, common
> content at the start of the prompt, and to send requests with a similar prefix close together in
> time. `Usage.CachedContentTokenCount` shows what Google served from the cache.
>
> Google retired `gemini-4-argon` on 2026-12-15 and routes it to `gemini-4-carbon` at Carbon's rates.
> The table keeps the Argon entry for the routing period.

### Cache writes and opt-out

Google says that from 12 January 2027, tokens written to the implicit cache on Gemini 4 models cost
1.25 times the base input rate of the service tier. The minimum is 4,096 tokens. Cached reads stay
at 0.05 times the input rate, and written content stays cached for at least 5 minutes by default.
Batch jobs and Gemini 3 and earlier models do not change.

Opt out for a long prompt that will not repeat. The request pays the base input rate instead of
1.25x. Do not opt out for chats or agent loops that repeat a shared prefix. The 95% discount on
cached reads in later turns is usually worth more than the cache-write charge. Opt-out stops new
writes for that request only. Cached-read lookups still work.

```csharp
var response = await gemini.GenerateAsync(prompt, new GeminiRequestOptions
{
    Model = GeminiConstants.Models.Gemini4Hydrogen,
    CacheControlMode = GeminiConstants.CacheControlModes.Off,
});
```

Version 6.15.0 adds `GeminiRequestOptions.CacheControlMode`. The library sends
`"cacheControl": { "mode": "OFF" }` at the top level of the request body. Google accepts the field
now, and it takes effect from 12 January 2027. Google rejects `cacheControl` together with
`CachedContent` unless the mode is `OFF`. The cost governor applies the 1.25x upper-bound estimate
unless the request sets `OFF`. `IChatClient` callers with Extensions.AI 6.5.0 can set the same mode
through `RawRepresentationFactory`. See [Gemini-specific options](extensions-ai.md#gemini-specific-options).

## Office and OpenDocument files

Google now accepts Word, PowerPoint, Excel and OpenDocument files as input. Its document page says
to pass them the same way as a PDF, inline or through the Files API, with the right MIME type.
`FileUtilities.GetMimeType` maps these extensions since 6.9.0: `.docx`, `.doc`, `.dotx`, `.odt`,
`.pptx`, `.ppt`, `.odp`, `.xlsx`, `.xls` and `.ods`. Before 6.9.0 it returned
`application/octet-stream` for all of them.

```csharp
var bytes = await File.ReadAllBytesAsync("report.docx");
var contents = new List<Content>
{
    new()
    {
        Role = "user",
        Parts =
        [
            new Part
            {
                InlineData = new InlineData
                {
                    MimeType = FileUtilities.GetMimeType("report.docx"),
                    Data = Convert.ToBase64String(bytes),
                },
            },
            new Part { Text = "Summarize this document." },
        ],
    },
};
var response = await gemini.ChatAsync(contents);
```

We took the MIME strings and the behavior below from Google's document page (read on 2026-11-18).
On 2026-12-06 we sent small files that we built in memory through the library to `gemini-4-hydrogen`.
Each came back with the right codeword. The runs were 47656145149 and 47672461961. The files were
`.docx`, `.dotx`, `.odt`, `.pptx`, `.xlsx` and `.ods`. A Word, Word template or OpenDocument text
file used 590 prompt tokens. A PowerPoint file used 610. A spreadsheet used 107. We have not tested
`.doc`, `.ppt`, `.xls` and `.odp`, because we cannot build the old binary formats by hand. We also sent
a two second `.avi` file with both `video/x-msvideo` and `video/avi`. Google accepted both, so the
library keeps `video/x-msvideo`.

- **Word and PowerPoint files.** Gemini 4 reads an unsliced `.docx`, `.dotx`, `.odt`, `.pptx`, `.doc`,
  `.ppt` or `.odp` file as page or slide images. Google counts about 560 tokens a page. Gemini 3
  reads `.docx`, `.dotx`, `.odt` and `.pptx` as extracted text, so the same file can cost more on
  Gemini 4. Gemini 3 reads `.doc`, `.ppt` and `.odp` as images too.
- **Spreadsheets.** Gemini 4 reads all sheets of an unsliced `.xlsx`, `.xls` or `.ods` file, with
  values, formulas and sheet names. Gemini 3 reads `.xlsx` and `.xls` as CSV with values only.
- Google can now slice a document, spreadsheet, video or audio part. You choose a page range,
  worksheet, cell range or time interval, and Gemini bills only the slice. 6.10.0 adds the fields.
  See the next section.

## Process less, pay less

A sliced part costs less, because Google bills only the part it reads. Set the metadata on the part
and format the offsets with `GeminiDuration.FromSeconds`. The slicing probes ran on 2026-12-06 UTC in
runs 47685171639 and 47689127151.

- **Document content layers.** `DocumentMetadata.ContentLayers` takes
  `GeminiConstants.DocumentContentLayers` values: `PageImage` (`PAGE_IMAGE`) and `PageText`
  (`PAGE_TEXT`). When you omit `DocumentMetadata`, Google says Helium sends and bills page images
  only. Google says Hydrogen, Carbon and Neon send and bill page images and extracted text. Set
  `["PAGE_IMAGE", "PAGE_TEXT"]` on Helium to include extracted text. Google says that passing
  `PAGE_TEXT` alone omits rendered page images, and that explicitly requesting `PAGE_TEXT` bills the
  extracted text tokens. Live-verified on 2026-12-27: on a three-page PDF, `["PAGE_IMAGE"]` used
  1,660 prompt tokens and `["PAGE_IMAGE", "PAGE_TEXT"]` used 1,684. Both were accepted.
- **PDF pages.** `DocumentMetadata` with `StartPage` and `EndPage`. The pages are 1-based and
  inclusive. Live-verified: a 3-page PDF used 1,751 prompt tokens unsliced and 604 for pages 2 to 2.
- **Audio.** `AudioMetadata` with `StartOffset` and `EndOffset` as duration strings. Live-verified on
  `gemini-4-hydrogen` and `gemini-3.8-flash`: a 30-second silent clip used 1,008 prompt tokens, and
  the 0s to 10s slice used 377.
- **Spreadsheets.** `SpreadsheetMetadata` with `SheetIndex`, which is 1-based. Live-verified: a
  two-sheet workbook used 154 prompt tokens, and the sheet 2 slice used 116. Index 0 and cell ranges
  were not tested.
- **Video.** `VideoMetadata` with `StartOffset`, `EndOffset` and `Fps`. Live-verified at the same
  2 fps: the whole 2-second clip used 345 prompt tokens, and the 0s to 1s slice used 195.
- **Images, video and PDF.** `Part.MediaResolution` takes a level object. Use
  `GeminiConstants.PartMediaResolutionLevels`, for example `PartMediaResolutionLevels.High`.
  Live-verified on Hydrogen: `HIGH` used the same 1,136 prompt tokens as the unset default, of which
  1,089 were image tokens. `ULTRA_HIGH` used 2,256 prompt tokens, of which 2,209 were image tokens.
  The lower case value may be ignored, so do not rely on it.

```csharp
var contents = new List<Content>
{
    new()
    {
        Role = "user",
        Parts =
        [
            new Part
            {
                FileData = new FileData { MimeType = "application/pdf", FileUri = file.Uri },
                DocumentMetadata = new DocumentMetadata
                {
                    StartPage = 2,
                    EndPage = 2,
                    ContentLayers = [GeminiConstants.DocumentContentLayers.PageImage],
                },
                MediaResolution = new PartMediaResolution
                {
                    Level = GeminiConstants.PartMediaResolutionLevels.High,
                },
            },
            new Part { Text = "Summarize page 2." },
        ],
    },
};
var response = await gemini.ChatAsync(contents);
```

Google calls the function response object `FunctionResponse`. Its media items go in
`functionResponse.parts[]`. Version 6.16.0 adds `FunctionResponsePart.Parts` and
`FunctionResponseMediaPart` to map that list. The slicing fields belong on the item in `Parts`, not
directly on `functionResponse`. The five media fields on `FunctionResponsePart` are obsolete in
version 6.16.0, and Google rejects them with HTTP 400. Google says multimodal function responses
work on Gemini 3 series models. Live-verified on 2026-12-29 on `gemini-helium`: an inline PNG, a
sliced inline PDF and a Files API `fileData` item were read correctly. Audio, video, spreadsheets,
`mediaResolution` and `mediaProcessing` were not tested.

```csharp
new Part
{
    FunctionResponse = new FunctionResponsePart
    {
        Id = call.Id,
        Name = call.Name,
        Response = JsonNode.Parse("""{"status":"ok"}"""),
        Parts =
        [
            new FunctionResponseMediaPart
            {
                InlineData = new FunctionResponseBlob
                {
                    MimeType = "application/pdf",
                    Data = Convert.ToBase64String(pdf),
                },
                DocumentMetadata = new DocumentMetadata { StartPage = 2, EndPage = 2 },
            },
        ],
    },
}
```

In the page test the slice cut the prompt tokens by 65 percent. Measure your own files before you
rely on a number.
