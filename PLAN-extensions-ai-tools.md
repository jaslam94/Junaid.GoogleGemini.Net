# Plan: tools, data content and schemas in the Extensions.AI adapter

Status, 2026-12-11: built, for release as 6.13.0 and 6.4.0. The maintainer accepted D1 to D4.
The `ROADMAP.md` entry holds the probe results and run ids. Differences from this plan: the core and
the adapter went in one PR, the mapping is in `GeminiContentMapper.cs`, and the live tests are in
`AdapterLiveTests.cs`. The rest of this file is the plan as written before the work.

This plan is for a coding agent and for the maintainer. Read `CLAUDE.md` first and follow its
writing rules.

## 1. Goal

`GeminiChatClient` maps text only. It drops tools, function calls, function results, data and URI
content, response schemas and reasoning options, without an error. An agent framework cannot use the
adapter, because it cannot call a tool.

After this work:

- `ChatClientBuilder.UseFunctionInvocation()` runs a tool through Gemini 3 over two or more turns.
- `GetResponseAsync<T>()` returns JSON that matches `T`.
- An image, audio file or PDF in a `ChatMessage` reaches the model.
- The adapter never drops something the caller set without an error.

Ships as `Junaid.GoogleGemini.Net` 6.13.0 and `Junaid.GoogleGemini.Net.Extensions.AI` 6.4.0.

## 2. Facts

### Verified

- `IGeminiService.ChatAsync(IList<Content>)` and `StreamChatAsync(IList<Content>)` exist. They carry
  every part type, including `thoughtSignature`. The adapter calls the text-only overloads today.
- Discovery document, revision `20261210`:
  - `FunctionDeclaration.parametersJsonSchema` takes JSON Schema. It excludes `parameters`.
  - `GenerationConfig` has `responseJsonSchema` and `_responseJsonSchema`. The descriptions look
    swapped between the two. Google's Python SDK sends `responseJsonSchema`. It excludes
    `responseSchema` and needs `responseMimeType`. The schema keywords that work are limited.
  - `FunctionCall.id` is optional. `FunctionResponse.response` must be a JSON object.
- The core has `FunctionDeclaration.Parameters` and `GeminiRequestOptions.ResponseSchema`. It has no
  property for either JSON Schema field.
- `GenerateContentResponse.Text()` joins every part with text, including parts with `thought = true`.
  Google's Python SDK skips those parts.
- `Microsoft.Extensions.AI.Abstractions` 10.6.0 has `AIFunctionDeclaration.JsonSchema`,
  `FunctionCallContent`, `FunctionResultContent`, `TextReasoningContent.ProtectedData`,
  `ChatToolMode`, `ReasoningOptions` and `HostedWebSearchTool`.

### Not verified

We did not read Google's thought signature guide. The fetch was denied. What we know comes from this
repo: the migration guide says that Gemini 3 returns HTTP 400 when a function call signature is not
sent back, and the live test `FunctionCalling_Gemini3_RoundTripWithThoughtSignature` passes with the
signature. The probes in section 4 must settle the rest.

## 3. Maintainer decisions

Each has a recommendation. The work packages assume it.

| # | Question | Recommendation |
|---|---|---|
| D1 | A tool or content type that the adapter cannot send | Throw `NotSupportedException` and name the type. A silent drop is the defect we are fixing. This can break a caller who passes such a type today. |
| D2 | `ReasoningEffort.None` | Send `minimal`. `gemini-3.8-flash`, our default, and the Gemini 4 models reject it with HTTP 400. An error is better than thinking when the caller said not to. |
| D3 | Built-in tools | Map `HostedWebSearchTool` only. Leave code execution for later, because its response parts need their own mapping. |
| D4 | Thought parts in `Text()` | Skip them, as Google's SDK does. Say so in the release notes. |

## 4. Work package 0: live probes

Do this first. Write the probes as live tests on a branch and run them with
`gh workflow run integration.yml --ref <branch> -f paid=true -f filter=...`. The maintainer or Claude
runs them. OpenCode does not run live tests. Record every run id in this file.

| Probe | Question |
|---|---|
| P1 | Two-turn function call on `gemini-3.8-flash`, with and without the signature. Where does the signature sit for two parallel calls? In a stream, can it arrive on a part with empty text? |
| P2 | Does `parametersJsonSchema` accept the schema that `AIFunctionFactory.Create` builds? Use an enum, a nullable value, a nested object, a list and a default value. |
| P3 | Does `responseJsonSchema` accept the schema that `GetResponseAsync<T>` builds for the same shapes? |
| P4 | Can one request hold Google Search and a function declaration? |
| P5 | Which `thinkingLevel` values do 3.8 Flash and Gemini 4 Hydrogen accept? Try `minimal` and `xhigh`. |
| P6 | Does a function result without an `id` work when the call had none? |

Do not add a client-side guard for a limit that a probe did not show.

## 5. Work package 1: core (6.13.0)

All changes add to the public API. None removes from it.

1. `Models/GoogleApi/GenerateContentResponse.cs`: `GetTextInternal` skips parts where `Thought` is
   true (D4). Check the interaction with `GenerateAsync<T>` and `TryGetText`.
2. `Models/GoogleApi/Tool.cs`: add `FunctionDeclaration.ParametersJsonSchema` (`JsonNode?`).
3. `Models/GoogleApi/GenerationConfig.cs` and `Models/Requests/GeminiRequestOptions.cs`: add
   `ResponseJsonSchema` (`JsonNode?`). `Infrastructure/Factories/RequestFactory.cs` sends it. Setting
   it together with `ResponseSchema` throws `InvalidOperationException`.
4. Check that `GeminiJsonContext` serializes both new properties. Test on `net10.0` and `net48`.

## 6. Work package 2: adapter requests

File: `Junaid.GoogleGemini.Net.Extensions.AI/GeminiChatClient.cs`. Split the mapping into its own
file when it grows. Build `List<Content>` and call the `IList<Content>` overloads.

Messages, one `Content` per message, parts in their original order:

| Source | Part |
|---|---|
| `TextContent` | `Text` |
| `DataContent` | `InlineData` with the media type and base64 data |
| `UriContent` | `FileData` with the media type and URI |
| `FunctionCallContent` (role `model`) | `FunctionCall` with name and arguments, plus the stored signature |
| `FunctionResultContent` (role `user`) | `FunctionResponse` with name, id and an object response |
| `TextReasoningContent` with `ProtectedData` | the part that carried the signature |
| Any other content | throw (D1) |

Rules:

- `FunctionResultContent` has a call id but no name. Take the name from the earlier
  `FunctionCallContent` with the same call id. Throw `ArgumentException` when there is none.
- All results in one tool message go in one `user` turn.
- Gemini may send a call without an id. Create a call id for `Microsoft.Extensions.AI`, mark it as
  local, and do not send it to Google.
- A result that is not a JSON object goes in as `{"result": value}`. Serialize values with
  `AIJsonUtilities.DefaultOptions`.
- When a result carries only an exception, send `{"error": "The function failed."}`. Do not send the
  exception text.

Options:

| `ChatOptions` | Gemini |
|---|---|
| `Tools` (`AIFunctionDeclaration`) | `FunctionDeclarations` with `ParametersJsonSchema` |
| `Tools` (`HostedWebSearchTool`) | `EnableGoogleSearch` (D3) |
| `ToolMode` auto, none, require any | `FunctionCallingConfig.Mode` `AUTO`, `NONE`, `ANY` |
| `ToolMode` require one function | `ANY` with `AllowedFunctionNames` |
| `ResponseFormat` with a schema | `ResponseJsonSchema` and `application/json` |
| `Reasoning.Effort` | `ThinkingLevel`: `minimal`, `low`, `medium`, `high`, `xhigh` |
| `Reasoning.Output` other than none | `IncludeThoughts` |

`GeminiRequestOptions.Tools` wins over `Functions` and the `Enable*` flags in `RequestFactory`. Build
one list so that web search and functions both go out.

`FrequencyPenalty`, `PresencePenalty`, `AllowMultipleToolCalls`, `ConversationId` and
`ContinuationToken` have no mapping. Keep ignoring the first two, and say so in the guide. Gemini 3
rejects the penalty fields.

## 7. Work package 3: adapter responses

- Map the parts of the first candidate in order: text, thought (`TextReasoningContent`), function
  call (`FunctionCallContent`) and inline data (`DataContent`).
- Set `FinishReason` to `ChatFinishReason.ToolCalls` when the response holds a function call. Gemini
  reports `STOP`.
- Store each `thoughtSignature` on its content in `AdditionalProperties["gemini.thoughtSignature"]`.
  For a signature on a part with empty text, emit `TextReasoningContent` with `ProtectedData`.
  `RawRepresentation` is not enough, because a caller can save the history as JSON.
- Read the property back when its value is a `string` or a `JsonElement`.
- Streaming uses the same mapping. A signature must survive `ToChatResponse()`, which joins adjacent
  text. Prove this with a test before you rely on it.

## 8. Tests

Offline, in `tests/Junaid.GoogleGemini.Net.Tests/ExtensionsAI/`, with a fake handler. The pilot wrote
failing tests for tools, media and schema in
`..\gemini-testing\tests\Junaid.GoogleGemini.Net.Tests\Campaign\ExtensionsAI\`. Move them in.

Also add:

- A full tool loop with `UseFunctionInvocation()`. This needs the `Microsoft.Extensions.AI` 10.6.0
  package in the test project only.
- A signature round trip through `ToChatResponse()` and through JSON serialization of the history.
- Two parallel calls and their two results.
- One test for each type that must throw.
- `Text()` with a thought part, in the core tests.

Live, in `tests/Junaid.GoogleGemini.Net.IntegrationTests/LiveTests.cs`: a tool loop, the same loop
streamed, `GetResponseAsync<T>()` and one image input. Run them before the tag.

## 9. Documents

- `docs/articles/extensions-ai.md`: replace "Not mapped yet" with what still is not.
- `README.md`: remove the sentence that says the adapter does not send tools.
- Release notes for both packages. Call out three behaviour changes: tools now reach the model and a
  function loop will run them, unsupported types now throw, and `Text()` skips thoughts.
- `ROADMAP.md`: one entry, with the probe results.

## 10. Order and size

1. Probes (WP0). Stop and rewrite sections 6 and 7 if a probe disagrees with them.
2. Core (WP1). Open it as its own PR.
3. Requests and responses (WP2 and WP3) in one PR. Tool support does not work with one half.
4. Live tests, then release.

## 11. Out of scope

Code execution, file search and MCP tools. Multimodal function results. `ConversationId` and the
Interactions API. Embedding usage (a small core change that can ship with any release).
`gemini-transcribe-1`.

## 12. Risks

- Google can reject a schema that `Microsoft.Extensions.AI` builds. P2 and P3 show this early. If it
  does, the adapter must adjust the schema, and that is more work.
- A thought signature can get lost when a framework rewrites the history. The error is HTTP 400 on
  the next turn. The tests in section 8 cover the two common paths only.
- A caller who passes tools today gets text. After this release the model can ask for a call.
