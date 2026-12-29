using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;

namespace Junaid.GoogleGemini.Net.Models.GoogleApi;

/// <summary>
/// A single piece of content: text, inline binary data, a function call/result, etc.
/// </summary>
public class Part
{
    /// <summary>Text content.</summary>
    [JsonPropertyName("text")]
    public string? Text { get; set; }

    /// <summary>Inline binary data (e.g. an image), base64-encoded.</summary>
    [JsonPropertyName("inlineData")]
    public InlineData? InlineData { get; set; }

    /// <summary>A reference to a file uploaded via the Files API.</summary>
    [JsonPropertyName("fileData")]
    public FileData? FileData { get; set; }

    /// <summary>A function call requested by the model.</summary>
    [JsonPropertyName("functionCall")]
    public FunctionCallPart? FunctionCall { get; set; }

    /// <summary>A function result you send back to the model.</summary>
    [JsonPropertyName("functionResponse")]
    public FunctionResponsePart? FunctionResponse { get; set; }

    /// <summary>
    /// Code the model generated and ran (only present when the <c>code_execution</c> tool is enabled,
    /// e.g. via <see cref="Requests.GeminiRequestOptions.EnableCodeExecution"/>). Paired with a
    /// following <see cref="CodeExecutionResult"/> part carrying its output.
    /// </summary>
    [JsonPropertyName("executableCode")]
    public ExecutableCode? ExecutableCode { get; set; }

    /// <summary>
    /// The output of a preceding <see cref="ExecutableCode"/> part (only present when the
    /// <c>code_execution</c> tool is enabled).
    /// </summary>
    [JsonPropertyName("codeExecutionResult")]
    public CodeExecutionResult? CodeExecutionResult { get; set; }

    /// <summary>True when this part is a thought summary (only present when thoughts are included).</summary>
    [JsonPropertyName("thought")]
    public bool? Thought { get; set; }

    /// <summary>
    /// Encrypted "thought signature" (Gemini 3+). The API returns it on response parts and requires
    /// it to be echoed back in follow-up turns. For function calling, a missing signature causes a
    /// 400. Preserve the response parts (and this value) when building multi-turn history.
    /// </summary>
    [JsonPropertyName("thoughtSignature")]
    public string? ThoughtSignature { get; set; }

    /// <summary>
    /// Pages of a document part to read. Live-verified on 2026-12-06: pages 2 to 2 of a 3-page PDF
    /// cut the prompt from 1,751 to 604 tokens. Google's guide says pages are 1-based and inclusive.
    /// Null reads the whole document.
    /// </summary>
    [JsonPropertyName("documentMetadata")]
    public DocumentMetadata? DocumentMetadata { get; set; }

    /// <summary>
    /// The part of an audio file to read, as duration strings such as <c>"0s"</c> or <c>"12.5s"</c>.
    /// Live-verified on 2026-12-06 on <c>gemini-4-hydrogen</c> and <c>gemini-3.8-flash</c>. Null
    /// reads the whole file.
    /// </summary>
    [JsonPropertyName("audioMetadata")]
    public AudioMetadata? AudioMetadata { get; set; }

    /// <summary>
    /// The sheet of a spreadsheet part to read. Live-verified on 2026-12-06: <c>sheetIndex</c> is
    /// 1-based. Index 0 and cell ranges were not tested. Null reads all sheets.
    /// </summary>
    [JsonPropertyName("spreadsheetMetadata")]
    public SpreadsheetMetadata? SpreadsheetMetadata { get; set; }

    /// <summary>
    /// The part of a video to read. Live-verified on 2026-12-06: <c>startOffset</c>, <c>endOffset</c>
    /// and <c>fps</c> were accepted. At the same 2 fps, the whole 2-second clip used 345 prompt
    /// tokens, and the 0s to 1s slice used 195. Null reads the whole video.
    /// </summary>
    [JsonPropertyName("videoMetadata")]
    public VideoMetadata? VideoMetadata { get; set; }

    /// <summary>
    /// Per-part media resolution for an image, video or PDF part. Live-verified on 2026-12-06: the
    /// object form <c>{"level": "MEDIA_RESOLUTION_HIGH"}</c> was accepted. <c>HIGH</c> matched the
    /// default prompt token count, and <c>ULTRA_HIGH</c> doubled it. Use the upper case
    /// <c>GeminiConstants.PartMediaResolutionLevels</c> values. The lower case
    /// <c>MediaResolutions</c> values may be ignored here. Null leaves the generation-level setting.
    /// </summary>
    [JsonPropertyName("mediaResolution")]
    public PartMediaResolution? MediaResolution { get; set; }

    /// <summary>
    /// Speaker and delivery style for a text part sent to a Gemini 3.8 TTS model. The 3.8 models read
    /// the text as a verbatim transcript, so this is where a speaker name and a style such as
    /// "whispering" go. The older TTS models reject this field with HTTP 400. The library sets it for
    /// you when you use <c>GeminiRequestOptions.SpeakerVoices</c> or <c>SpeechStyle</c>.
    /// </summary>
    [JsonPropertyName("speechMetadata")]
    public SpeechMetadata? SpeechMetadata { get; set; }

    /// <summary>
    /// How the model reads a video part: one of the <c>GeminiConstants.MediaProcessing</c> values.
    /// Google ignores it on parts that are not video.
    /// <para>
    /// Google says <c>gemini-helium</c> uses <c>AUTO</c> for video parts by default only for supported
    /// Google SDK versions. Direct REST callers and third-party SDKs get <c>STATIC</c> when the field is
    /// omitted. Google says an explicit <c>AUTO</c> always works. Google says <c>AUTO</c> together with
    /// <see cref="VideoMetadata"/> returns HTTP 400, so set <c>STATIC</c> when you send video metadata.
    /// The library does not block that combination. Live-verified on 2026-12-27 (run 52078992752):
    /// Gemini Helium accepted an explicit <c>AUTO</c> on a short video clip. The answer was correct,
    /// and the call used 189 prompt tokens.
    /// </para>
    /// <para>
    /// <c>STATIC</c> and <c>AGENTIC</c> were live-tested on 2026-10-10 against <c>gemini-3.8-flash</c>
    /// with two clips of about 10 seconds. Leaving it unset and <c>STATIC</c> behaved the same (671
    /// prompt tokens). <c>AGENTIC</c> was
    /// accepted and answered correctly. Its response also carries extra <c>toolCall</c> and
    /// <c>toolResponse</c> parts, which this library does not model. <c>GenerateContentResponse.Text()</c>
    /// still returns the answer. The video tokens move out of <see cref="UsageMetadata.PromptTokenCount"/>
    /// into <see cref="UsageMetadata.ToolUsePromptTokenCount"/>. On these short clips <c>AGENTIC</c> used
    /// slightly more input tokens (723 against 671). Google says it uses up to 88% fewer on long videos.
    /// On one 5-minute screen recording it used 81% fewer (4,483 total tokens against 24,149). That is one
    /// clip, one prompt and one run, so treat it as an example and not a guarantee.
    /// </para>
    /// <para>
    /// Use the Files API for a large video. Live-verified on 2026-10-10: a file uploaded through the Files
    /// API works in agentic mode with or without <see cref="FileData.MimeType"/>. We could not get a clear
    /// rule for an external URL. A public YouTube URL returned HTTP 403 on our project. Without a
    /// <see cref="FileData.MimeType"/> it returned HTTP 400 ("mime_type must be set when media_processing
    /// is specified"), so set it for any URL.
    /// </para>
    /// </summary>
    [JsonPropertyName("mediaProcessing")]
    public string? MediaProcessing { get; set; }
}

/// <summary>Page range and content layers for a document part (<c>Part.documentMetadata</c>).</summary>
public class DocumentMetadata
{
    /// <summary>First page to read. Google's guide says pages are 1-based and inclusive.</summary>
    [JsonPropertyName("startPage")]
    public int? StartPage { get; set; }

    /// <summary>Last page to read, inclusive.</summary>
    [JsonPropertyName("endPage")]
    public int? EndPage { get; set; }

    /// <summary>
    /// Content layers to read from the document. Use the <c>GeminiConstants.DocumentContentLayers</c>
    /// values. When you omit <c>DocumentMetadata</c>, Google says Helium sends and bills page images
    /// only. Google says Hydrogen, Carbon and Neon send and bill page images and extracted text. Set
    /// <c>["PAGE_IMAGE", "PAGE_TEXT"]</c> to send both layers. A null value is not sent, so Google's
    /// default applies. Live-verified on 2026-12-27: Gemini Helium accepted both <c>["PAGE_IMAGE"]</c>
    /// and <c>["PAGE_IMAGE", "PAGE_TEXT"]</c> on a three-page PDF. The calls used 1,660 and 1,684
    /// prompt tokens.
    /// </summary>
    [JsonPropertyName("contentLayers")]
    public List<string>? ContentLayers { get; set; }
}

/// <summary>A time range for an audio part (<c>Part.audioMetadata</c>). Use <see cref="GeminiDuration"/> to format the strings.</summary>
public class AudioMetadata
{
    /// <summary>Start of the slice, for example <c>"0s"</c> or <c>"12.5s"</c>.</summary>
    [JsonPropertyName("startOffset")]
    public string? StartOffset { get; set; }

    /// <summary>End of the slice, for example <c>"10s"</c>.</summary>
    [JsonPropertyName("endOffset")]
    public string? EndOffset { get; set; }
}

/// <summary>The sheet to read from a spreadsheet part (<c>Part.spreadsheetMetadata</c>).</summary>
public class SpreadsheetMetadata
{
    /// <summary>
    /// 1-based sheet index. Live-verified on 2026-12-06. Index 0 and cell ranges were not tested.
    /// </summary>
    [JsonPropertyName("sheetIndex")]
    public int? SheetIndex { get; set; }
}

/// <summary>A time range for a video part (<c>Part.videoMetadata</c>). Use <see cref="GeminiDuration"/> to format the strings.</summary>
public class VideoMetadata
{
    /// <summary>Start of the slice, for example <c>"0s"</c>.</summary>
    [JsonPropertyName("startOffset")]
    public string? StartOffset { get; set; }

    /// <summary>End of the slice, for example <c>"1s"</c>.</summary>
    [JsonPropertyName("endOffset")]
    public string? EndOffset { get; set; }

    /// <summary>
    /// Frames per second to sample. Google's guide gives a maximum of 24. The library does not
    /// validate the value.
    /// </summary>
    [JsonPropertyName("fps")]
    public double? Fps { get; set; }
}

/// <summary>
/// Per-part media resolution (<c>Part.mediaResolution</c>). Set the level to one of the
/// <c>GeminiConstants.PartMediaResolutionLevels</c> values, for example
/// <c>MEDIA_RESOLUTION_HIGH</c>. Do not use the lower case <c>MediaResolutions</c> values here.
/// </summary>
public class PartMediaResolution
{
    /// <summary>One of the <c>GeminiConstants.PartMediaResolutionLevels</c> values, for example
    /// <c>MEDIA_RESOLUTION_HIGH</c>.</summary>
    [JsonPropertyName("level")]
    public string? Level { get; set; }
}

/// <summary>
/// Speaker and style for one text part, for Gemini 3.8 TTS models (<c>Part.speechMetadata</c>).
/// Live-verified on 2026-10-10, see <c>PLAN-tts-3-8.md</c>.
/// </summary>
public class SpeechMetadata
{
    /// <summary>
    /// The speaker for this turn. In a multi-speaker request it must match a name in
    /// <c>SpeakerVoices</c>, and every text part must set it.
    /// </summary>
    [JsonPropertyName("speaker")]
    public string? Speaker { get; set; }

    /// <summary>A short delivery direction for this turn, for example "whispering" or "cheerful".</summary>
    [JsonPropertyName("style")]
    public string? Style { get; set; }
}

/// <summary>References a file uploaded via the Files API.</summary>
public class FileData
{
    /// <summary>The file's MIME type.</summary>
    [JsonPropertyName("mimeType")]
    public string? MimeType { get; set; }

    /// <summary>The file URI returned by the upload (<see cref="FileResource.Uri"/>).</summary>
    [JsonPropertyName("fileUri")]
    public string? FileUri { get; set; }
}

/// <summary>A function call emitted by the model.</summary>
public class FunctionCallPart
{
    /// <summary>
    /// The call identifier the model assigned (for example <c>"call_148005"</c>). Gemini 3 models
    /// return it. Copy it into <see cref="FunctionResponsePart.Id"/> when you reply. A reply without it
    /// still worked on <c>gemini-3.8-flash</c> in a live test (2026-10-10), but Google's 3.8 migration
    /// checklist asks for it, and it is the only way to match replies to parallel calls of one function.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    /// <summary>The function name the model wants to call.</summary>
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    /// <summary>The arguments, as a JSON object.</summary>
    [JsonPropertyName("args")]
    public JsonNode? Args { get; set; }
}

/// <summary>A function result sent back to the model.</summary>
public class FunctionResponsePart
{
    /// <summary>
    /// The <see cref="FunctionCallPart.Id"/> of the call this response answers. Leave it null when the
    /// call had no id.
    /// </summary>
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    /// <summary>The function name being responded to.</summary>
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    /// <summary>The function result, as a JSON object.</summary>
    [JsonPropertyName("response")]
    public JsonNode? Response { get; set; }

    /// <summary>
    /// Media items attached to this function response. Google calls this field <c>parts</c>.
    /// Google says multimodal function responses work on Gemini 3 series models. Live-verified on
    /// 2026-12-29 on <c>gemini-helium</c>: an inline PNG, a sliced inline PDF and a Files API
    /// <c>fileData</c> item were read correctly.
    /// </summary>
    [JsonPropertyName("parts")]
    public List<FunctionResponseMediaPart>? Parts { get; set; }

    // Google's FunctionResponsePart is the item type in FunctionResponse.parts, not this class.
    // The five fields below stay here for compatibility, but Google rejects them at this level
    // with HTTP 400. Set them on an item in Parts instead.

    /// <summary>Pages of a document part to read. See <see cref="DocumentMetadata"/>.</summary>
    [Obsolete("Google rejects documentMetadata directly on functionResponse with HTTP 400. Set DocumentMetadata on an item in Parts instead.", false)]
    [JsonPropertyName("documentMetadata")]
    public DocumentMetadata? DocumentMetadata { get; set; }

    /// <summary>The part of an audio file to read. See <see cref="AudioMetadata"/>.</summary>
    [Obsolete("Google rejects audioMetadata directly on functionResponse with HTTP 400. Set AudioMetadata on an item in Parts instead.", false)]
    [JsonPropertyName("audioMetadata")]
    public AudioMetadata? AudioMetadata { get; set; }

    /// <summary>The sheet of a spreadsheet part to read. See <see cref="SpreadsheetMetadata"/>.</summary>
    [Obsolete("Google rejects spreadsheetMetadata directly on functionResponse with HTTP 400. Set SpreadsheetMetadata on an item in Parts instead.", false)]
    [JsonPropertyName("spreadsheetMetadata")]
    public SpreadsheetMetadata? SpreadsheetMetadata { get; set; }

    /// <summary>The part of a video to read. See <see cref="VideoMetadata"/>.</summary>
    [Obsolete("Google rejects videoMetadata directly on functionResponse with HTTP 400. Set VideoMetadata on an item in Parts instead.", false)]
    [JsonPropertyName("videoMetadata")]
    public VideoMetadata? VideoMetadata { get; set; }

    /// <summary>Per-part media resolution. See <see cref="PartMediaResolution"/>.</summary>
    [Obsolete("Google rejects mediaResolution directly on functionResponse with HTTP 400. Set MediaResolution on an item in Parts instead.", false)]
    [JsonPropertyName("mediaResolution")]
    public PartMediaResolution? MediaResolution { get; set; }
}

/// <summary>
/// One media item inside a function response (<c>functionResponse.parts[]</c>). Google calls this
/// type <c>FunctionResponsePart</c>. The library type <see cref="FunctionResponsePart"/> is the
/// parent <c>functionResponse</c> object, so this type uses the longer name.
/// </summary>
/// <remarks>
/// Google says multimodal function responses work on Gemini 3 series models. Live-verified on
/// 2026-12-29 on <c>gemini-helium</c>: an inline PNG, a sliced inline PDF and a Files API
/// <c>fileData</c> item were read correctly. Audio, video, spreadsheets, mediaResolution and
/// mediaProcessing were not tested.
/// </remarks>
public class FunctionResponseMediaPart
{
    /// <summary>Inline media bytes. See <see cref="FunctionResponseBlob"/>.</summary>
    [JsonPropertyName("inlineData")]
    public FunctionResponseBlob? InlineData { get; set; }

    /// <summary>A Files API reference. See <see cref="FunctionResponseFileData"/>.</summary>
    [JsonPropertyName("fileData")]
    public FunctionResponseFileData? FileData { get; set; }

    /// <summary>Pages of a document item to read. See <see cref="DocumentMetadata"/>.</summary>
    [JsonPropertyName("documentMetadata")]
    public DocumentMetadata? DocumentMetadata { get; set; }

    /// <summary>The part of an audio item to read. See <see cref="AudioMetadata"/>.</summary>
    [JsonPropertyName("audioMetadata")]
    public AudioMetadata? AudioMetadata { get; set; }

    /// <summary>The sheet of a spreadsheet item to read. See <see cref="SpreadsheetMetadata"/>.</summary>
    [JsonPropertyName("spreadsheetMetadata")]
    public SpreadsheetMetadata? SpreadsheetMetadata { get; set; }

    /// <summary>The part of a video item to read. See <see cref="VideoMetadata"/>.</summary>
    [JsonPropertyName("videoMetadata")]
    public VideoMetadata? VideoMetadata { get; set; }

    /// <summary>Per-item media resolution. See <see cref="PartMediaResolution"/>.</summary>
    [JsonPropertyName("mediaResolution")]
    public PartMediaResolution? MediaResolution { get; set; }

    /// <summary>
    /// How the model reads a video item: one of the <c>GeminiConstants.MediaProcessing</c> values.
    /// </summary>
    [JsonPropertyName("mediaProcessing")]
    public string? MediaProcessing { get; set; }
}

/// <summary>
/// Inline media inside a function response item (<c>functionResponse.parts[].inlineData</c>).
/// </summary>
public class FunctionResponseBlob
{
    /// <summary>The media MIME type, for example <c>image/png</c> or <c>application/pdf</c>.</summary>
    [JsonPropertyName("mimeType")]
    public string? MimeType { get; set; }

    /// <summary>The base64-encoded media bytes.</summary>
    [JsonPropertyName("data")]
    public string? Data { get; set; }

    /// <summary>
    /// Optional name. A structured <c>response</c> field can reference it with
    /// <c>{"$ref": "&lt;displayName&gt;"}</c>. Google allows one reference for each name.
    /// </summary>
    [JsonPropertyName("displayName")]
    public string? DisplayName { get; set; }
}

/// <summary>
/// A Files API reference inside a function response item
/// (<c>functionResponse.parts[].fileData</c>).
/// </summary>
public class FunctionResponseFileData
{
    /// <summary>The media MIME type, for example <c>application/pdf</c>.</summary>
    [JsonPropertyName("mimeType")]
    public string? MimeType { get; set; }

    /// <summary>The file URI returned by the Files API (<see cref="FileResource.Uri"/>).</summary>
    [JsonPropertyName("fileUri")]
    public string? FileUri { get; set; }

    /// <summary>
    /// Optional name. A structured <c>response</c> field can reference it with
    /// <c>{"$ref": "&lt;displayName&gt;"}</c>. Google allows one reference for each name.
    /// </summary>
    [JsonPropertyName("displayName")]
    public string? DisplayName { get; set; }
}

/// <summary>Code the model wrote and ran via the <c>code_execution</c> tool.</summary>
public class ExecutableCode
{
    /// <summary>The programming language of <see cref="Code"/> (e.g. <c>"PYTHON"</c>).</summary>
    [JsonPropertyName("language")]
    public string? Language { get; set; }

    /// <summary>The source code that was run.</summary>
    [JsonPropertyName("code")]
    public string? Code { get; set; }
}

/// <summary>The result of running a preceding <see cref="ExecutableCode"/> part.</summary>
public class CodeExecutionResult
{
    /// <summary>Whether execution succeeded (e.g. <c>"OUTCOME_OK"</c>, <c>"OUTCOME_FAILED"</c>).</summary>
    [JsonPropertyName("outcome")]
    public string? Outcome { get; set; }

    /// <summary>Stdout/stderr captured from running the code.</summary>
    [JsonPropertyName("output")]
    public string? Output { get; set; }
}
