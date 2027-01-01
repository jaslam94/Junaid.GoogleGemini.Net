namespace Junaid.GoogleGemini.Net.Infrastructure.Utilities
{
    /// <summary>
    /// Consolidated constants for the Gemini API
    /// </summary>
    public static class GeminiConstants
    {
        #region API Configuration

        /// <summary>
        /// Default Gemini API base URL. Uses v1beta, where the modern features live (structured
        /// output, thinking config, grounding, context caching, the Files API, etc.).
        /// </summary>
        public const string DefaultBaseUrl = "https://generativelanguage.googleapis.com/v1beta/";

        /// <summary>
        /// Environment variable name for API key
        /// </summary>
        public const string ApiKeyEnvironmentVariable = "GeminiApiKey";

        /// <summary>
        /// HTTP header name for API key authentication
        /// </summary>
        public const string ApiKeyHeaderName = "x-goog-api-key";

        #endregion API Configuration

        #region Model Information

        /// <summary>
        /// Constants for available Gemini models
        /// </summary>
        public static class Models
        {
            // Gemini 4 family. These names are informational, like the rest of this class.
            /// <summary>
            /// GA (December 18, 2026): Gemini Helium, the successor to <see cref="Gemini4Hydrogen"/>.
            /// Google says it has a free tier and a paid tier, and that it thinks at <c>high</c> by
            /// default. Live-verified on 2026-12-27 (run 52078992752): Helium answered with
            /// <c>ModelVersion</c> <c>gemini-helium</c>, and it accepted <see cref="ThinkingLevels.Minimal"/>
            /// and <see cref="ThinkingLevels.XHigh"/>. Google says it accepts the thinking levels minimal,
            /// low, medium, high and xhigh, and that it is the only Gemini 4 model that supports minimal.
            /// It takes text, image, video, audio and documents, and returns text. Google says it has a
            /// 1,048,576-token context window shared by input and output, with 65,536 output tokens per
            /// request. Google says it ignores in-range temperature, topP and topK. Live-verified on
            /// 2026-12-27: explicit caching returned HTTP 400. Google says implicit caching works for
            /// prompts of 4,096 tokens or more. Google says video parts default to AUTO only for supported
            /// Google SDK versions. Direct REST callers and third-party SDKs get STATIC when they omit the
            /// field. Live-verified on 2026-12-27: an explicit AUTO on a short video clip was accepted.
            /// Google says AUTO together with <c>VideoMetadata</c> returns HTTP 400. When you omit
            /// <c>DocumentMetadata</c>, Google says Helium sends and bills page images only. The earlier
            /// Gemini 4 models send page images and extracted text. Google lists $1.50 input, $7.50 output
            /// and $0.075 cached per million tokens, with no dated change.
            /// </summary>
            public const string GeminiHelium = "gemini-helium";
            /// <summary>
            /// The fast, everyday Gemini 4 model. Google names <see cref="GeminiHelium"/> as its
            /// successor. Google has not deprecated Hydrogen. It has a free tier and a paid tier. It
            /// thinks at <c>high</c> by default, so a call can use more tokens than the same call on
            /// <see cref="Gemini38Flash"/>. It accepts the thinking levels low, medium, high and xhigh
            /// (see <see cref="ThinkingLevels.XHigh"/>), and returns HTTP 400 for minimal (live-verified,
            /// 2026-11-16). It ignores temperature, topP and topK. Explicit caching is not supported.
            /// Implicit caching works for prompts of 4,096 tokens or more.
            /// </summary>
            public const string Gemini4Hydrogen = "gemini-4-hydrogen";
            /// <summary>
            /// The most capable Gemini 4 model, for complex coding, math and long agent runs. It has no
            /// free tier. It thinks at <c>medium</c> by default. It accepts the thinking levels low,
            /// medium and high, and returns HTTP 400 for minimal and for xhigh (live-verified,
            /// 2026-11-16). Explicit caching is not supported. Implicit caching works for prompts of 4,096
            /// tokens or more. The price doubles at 00:00 UTC on December 1, 2026.
            /// </summary>
            public const string Gemini4Carbon = "gemini-4-carbon";
            /// <summary>
            /// Deprecated by Google. From December 15, 2026 Google routes every request for this model to
            /// <see cref="Gemini4Carbon"/> and bills it at that model's rates. Use
            /// <see cref="Gemini4Carbon"/>, or <see cref="Gemini4Neon"/> for faster responses.
            /// The efficient Gemini 4 reasoning model. Google says it answers faster and uses fewer tokens
            /// per turn than <see cref="Gemini4Carbon"/>. It has no free tier. It thinks at
            /// <c>medium</c> by default. It accepts the thinking levels low, medium and high, and returns
            /// HTTP 400 for xhigh (live-verified, 2026-11-16). Google says only
            /// <see cref="GeminiHelium"/> supports minimal among the Gemini 4 models. Argon returned
            /// HTTP 400 for minimal in a live test on 2026-12-06 (run
            /// 47672969781). Explicit caching is not supported.
            /// Implicit caching works for prompts of 4,096 tokens or more. The price doubles at 00:00 UTC
            /// on December 1, 2026.
            /// </summary>
            [Obsolete("Google deprecated gemini-4-argon. From 2026-12-15 it routes to gemini-4-carbon and bills at that model's rates. Use Models.Gemini4Carbon, or Models.Gemini4Neon for faster responses.")]
            public const string Gemini4Argon = "gemini-4-argon";
            /// <summary>
            /// GA (November 18, 2026): the newest Gemini 4 model. It brings frontier-level intelligence
            /// with fast end-to-end task completion for software engineering, knowledge work and science.
            /// It has no free tier. It thinks at <c>high</c> by default, and it accepts the thinking levels
            /// low, medium, high and xhigh (see <see cref="ThinkingLevels.XHigh"/>). It takes text, image,
            /// video, audio and documents, and returns text. Explicit caching is not supported. Implicit
            /// caching works for prompts of 4,096 tokens or more. Its price is flat: it does not change on
            /// December 1, 2026 (checked on 2026-12-06).
            /// </summary>
            public const string Gemini4Neon = "gemini-4-neon";

            // Gemini 3 family. These names are informational; model names are not validated
            // against any allow-list, so newer models work without a library update.
            /// <summary>
            /// GA (September 2, 2026), the most capable Flash model: "engineered for long-horizon
            /// software engineering, autonomous agents, and complex enterprise workflows" per Google's
            /// own description. It has the same introductory pricing as <see cref="Gemini36Flash"/>
            /// through December 31, 2026. It accepts the thinking levels low, medium and high, and
            /// returns HTTP 400 for minimal (live-verified). It ignores temperature, topP and topK (see
            /// the deprecation note on <c>GenerationConfig</c>).
            /// </summary>
            public const string Gemini38Flash = "gemini-3.8-flash";
            /// <summary>
            /// Deprecated by Google on October 8, 2026. Google now routes every request for this model
            /// to <see cref="Gemini38Flash"/>, so the response comes from 3.8 whatever name you send.
            /// Use <see cref="Gemini38Flash"/>.
            /// </summary>
            [Obsolete("Google deprecated gemini-3.7-flash on 2026-10-08 and routes it to gemini-3.8-flash. Use Models.Gemini38Flash.")]
            public const string Gemini37Flash = "gemini-3.7-flash";
            /// <summary>
            /// GA (July 2026): improved coding and agentic planning, and about 17% fewer tokens per
            /// response than gemini-3.5-flash. Superseded as the default by <see cref="Gemini38Flash"/>
            /// but still supported, with the same introductory pricing through December 31, 2026. Per
            /// Google's docs it accepts all four thinking levels (we did not test that). It ignores
            /// temperature, topP and topK (see the deprecation note on <c>GenerationConfig</c>).
            /// </summary>
            public const string Gemini36Flash = "gemini-3.6-flash";
            /// <summary>
            /// Deprecated by Google on October 8, 2026. Google now routes every request for this model
            /// to <see cref="Gemini36Flash"/>. Google lists three breaking changes for routed calls. A
            /// request that ends with a <c>model</c> turn (prefill) returns HTTP 400. In-range
            /// temperature and topP, and topK, are ignored, and out-of-range values return HTTP 400. A
            /// prompt that asks for raw XML or YAML before a tool call can end with the finish reason
            /// <c>MALFORMED_FUNCTION_CALL</c>. Use <see cref="Gemini38Flash"/> or
            /// <see cref="Gemini36Flash"/>.
            /// </summary>
            [Obsolete("Google deprecated gemini-3.5-flash on 2026-10-08 and routes it to gemini-3.6-flash. Use Models.Gemini38Flash or Models.Gemini36Flash.")]
            public const string Gemini35Flash = "gemini-3.5-flash";
            public const string Gemini31Pro = "gemini-3.1-pro-preview";
            /// <summary>The Gemini 3.1 Pro preview with its custom-tools variant. Same prices as
            /// <see cref="Gemini31Pro"/>, including the 200k-token tier and the Flex cached rate.</summary>
            public const string Gemini31ProCustomTools = "gemini-3.1-pro-preview-customtools";
            public const string Gemini3Flash = "gemini-3-flash-preview";
            /// <summary>
            /// GA (July 2026), the most cost-effective model in the 3.5 class. Also ignores
            /// temperature/topP/topK (see <see cref="Gemini36Flash"/>).
            /// </summary>
            public const string Gemini35FlashLite = "gemini-3.5-flash-lite";
            /// <summary>
            /// GA, cost-efficient for high volume. Google lists a shutdown date of May 7, 2027
            /// for this model. The recommended replacement is <see cref="Gemini35FlashLite"/>. The
            /// model still works today.
            /// </summary>
            public const string Gemini31FlashLite = "gemini-3.1-flash-lite";
            /// <summary>
            /// GA (October 6, 2026): Nano Banana 2.1, the update to <see cref="Gemini31FlashImage"/>.
            /// It improves text rendering and multi-turn character consistency. It accepts the wide and
            /// tall ratios 1:4, 4:1, 1:8 and 8:1 (live-verified at 1:8), and the sizes 1K, 2K and 4K. It
            /// rejects the 512 size. Thinking levels are minimal, medium (the default) and high. It has
            /// no free tier and does not support context caching. Live-tested 2026-10-10: simple prompts
            /// sometimes return <c>finishReason: IMAGE_RECITATION</c> with no image, so
            /// <see cref="RecommendedImage"/> still points at the older model.
            /// </summary>
            public const string GeminiNanoBanana21 = "gemini-nano-banana-2.1";
            /// <summary>Native image generation, Nano Banana 3 (released December 8, 2026). Google's
            /// deprecations page names it as the replacement for <see cref="Gemini31FlashImage"/>. Priced
            /// per token at the same input rate as 2.1 and the same image output rate. Caching is not
            /// listed, so the cached rate equals the input rate. This library has not tested the model
            /// against the real API.</summary>
            public const string GeminiNanoBanana3 = "gemini-nano-banana-3";
            /// <summary>
            /// Highest-quality native image generation (Nano Banana Pro). GA (May 2026, unsuffixed
            /// name); the earlier "-preview"-suffixed model ID this constant used to hold was shut
            /// down June 25, 2026. Pass this value, not the old preview string.
            /// </summary>
            public const string Gemini3ProImage = "gemini-3-pro-image";
            /// <summary>
            /// High-efficiency native image generation (Nano Banana 2). GA (May 2026, unsuffixed
            /// name); the earlier "-preview"-suffixed model ID this constant used to hold was shut
            /// down June 25, 2026. Pass this value, not the old preview string. Google deprecated this
            /// model on October 6, 2026 (no shutdown date yet). Its deprecations page now names
            /// <see cref="GeminiNanoBanana3"/> as the replacement.
            /// </summary>
            public const string Gemini31FlashImage = "gemini-3.1-flash-image";
            /// <summary>
            /// GA (June 2026), ultra-low-latency native image generation (Nano Banana 2 Lite): the
            /// fastest and most cost-effective image model, for high-volume or latency-sensitive use.
            /// </summary>
            public const string Gemini31FlashLiteImage = "gemini-3.1-flash-lite-image";

            // Text-to-speech. The two 3.8 models are GA (September 22, 2026) and live-verified, see
            // PLAN-tts-3-8.md. The three older models shut down on January 30, 2027, according to
            // Google's deprecations page on 2026-12-27. We first recorded November 17 in October, then
            // December 18 in November, and Google has moved the date again. Google calls its dates the
            // earliest possible shutdown, so do not wait for the last day. This library does not
            // enumerate voice names (e.g. "Kore") as constants: see PLAN-tts.md for why, and Google's
            // TTS voice list for the current full set.

            /// <summary>
            /// GA (September 22, 2026): Google's flagship TTS model, built for studio-grade voice, acting
            /// nuance and long-form audio. It covers over 130 languages. It reads the prompt as a verbatim
            /// transcript, so put delivery directions in <c>SpeechStyle</c>, not in the text. Input is
            /// limited to 8,192 tokens. It has a free tier.
            /// </summary>
            public const string Gemini38FlashTts = "gemini-3.8-flash-tts";
            /// <summary>
            /// GA (September 22, 2026): the faster, cheaper TTS model for high-volume and real-time use.
            /// It is Google's replacement for <c>gemini-3.1-flash-tts-preview</c> and covers over 100
            /// languages. It reads the prompt as a verbatim transcript, like <see cref="Gemini38FlashTts"/>.
            /// It has a free tier.
            /// </summary>
            public const string Gemini38FlashLiteTts = "gemini-3.8-flash-lite-tts";
            /// <summary>Shuts down January 30, 2027. Use <see cref="Gemini38FlashLiteTts"/> or <see cref="Gemini38FlashTts"/>.</summary>
            [Obsolete("Google shuts down gemini-2.5-flash-preview-tts on 2027-01-30. Use Models.Gemini38FlashLiteTts or Models.Gemini38FlashTts.")]
            public const string Gemini25FlashTts = "gemini-2.5-flash-preview-tts";
            /// <summary>Shuts down January 30, 2027. Use <see cref="Gemini38FlashTts"/>.</summary>
            [Obsolete("Google shuts down gemini-2.5-pro-preview-tts on 2027-01-30. Use Models.Gemini38FlashTts or Models.Gemini38FlashLiteTts.")]
            public const string Gemini25ProTts = "gemini-2.5-pro-preview-tts";
            /// <summary>Shuts down January 30, 2027. Use <see cref="Gemini38FlashLiteTts"/>, Google's named replacement.</summary>
            [Obsolete("Google shuts down gemini-3.1-flash-tts-preview on 2027-01-30. Use Models.Gemini38FlashLiteTts or Models.Gemini38FlashTts.")]
            public const string Gemini31FlashTts = "gemini-3.1-flash-tts-preview";

            // Speech-to-text. Google offers gemini-transcribe-1 on the Interactions API and on
            // generateContent. This library calls both models through the Interactions API (see
            // PLAN-stt.md), a different endpoint with its own request/response shape, and does not map
            // generateContent's audioTranscriptionConfig. Do not pass them to GenerateAsync or any
            // other generateContent-based method; use ITranscriptionService instead.
            // gemini-3.5-transcribe is GA (August 26, 2026), live-verified request/response shape, see
            // PLAN-stt.md. Not listed in ContentGenerationModels for that reason. Google released
            // gemini-transcribe-1 on 2026-12-10 as a drop-in upgrade, with no shutdown date for the old
            // model. Both have constants and pricing entries.
            public const string Gemini35Transcribe = "gemini-3.5-transcribe";

            /// <summary>
            /// Speech-to-text model released December 10, 2026. Google calls it a drop-in upgrade from
            /// <see cref="Gemini35Transcribe"/> with the same request schema, and recommends the upgrade.
            /// It accepts up to 8 hours of audio, up to 15 minutes with speaker diarization (up to 8
            /// speakers), up to 1,000 custom vocabulary terms and up to 93 languages. Smart mode cannot be
            /// combined with diarization or timestamps. For recordings of 1 to 8 hours Google recommends
            /// background mode; this library does not support background mode yet. Google offers the
            /// model on the Interactions API and on <c>generateContent</c>. This library calls it through
            /// the Interactions API and does not map <c>audioTranscriptionConfig</c>; use
            /// <see cref="Junaid.GoogleGemini.Net.Services.Interfaces.ITranscriptionService"/> rather
            /// than <c>GenerateAsync</c>.
            /// </summary>
            public const string GeminiTranscribe1 = "gemini-transcribe-1";

            /// <summary>
            /// Decisions API model released December 15, 2026. It answers noul, choice and score
            /// questions about text and media. Use
            /// <see cref="Junaid.GoogleGemini.Net.Services.Interfaces.IDecisionService"/>.
            /// </summary>
            public const string GeminiDecision2 = "gemini-decision-2";

            /// <summary>
            /// Decisions API model released November 11, 2026. Use
            /// <see cref="GeminiDecision2"/> for the newer model.
            /// </summary>
            public const string GeminiDecision1 = "gemini-decision-1";

            // Older models. Since September 18, 2026 Google limits access to the 2.5 models to projects
            // that used them before, so a new project can be refused. Use the Gemini 3 models above.
            /// <summary>
            /// Deprecated by Google on November 2, 2026. From December 1, 2026 Google routes every
            /// request for this model to <see cref="Gemini38Flash"/> and bills it at that model's
            /// rates. Google lists these breaking changes for the move: <c>thinking_level</c> replaces
            /// <c>thinking_budget</c>, the sampling parameters are removed, a final model turn
            /// (prefill) is rejected, and function calling and <c>thought_signature</c> are validated.
            /// Use <see cref="Gemini38Flash"/>.
            /// </summary>
            [Obsolete("Google deprecated gemini-2.5-pro on 2026-11-02. From 2026-12-01 it routes to gemini-3.8-flash and bills at that model's rates. Use Models.Gemini38Flash.")]
            public const string Gemini25Pro = "gemini-2.5-pro";
            /// <summary>
            /// Deprecated by Google on November 2, 2026. From December 1, 2026 Google routes every
            /// request for this model to <see cref="Gemini35FlashLite"/> and bills it at that model's
            /// rates. The breaking changes listed on <see cref="Gemini25Pro"/> apply here too. Use
            /// <see cref="Gemini35FlashLite"/>, or <see cref="Gemini38Flash"/> for more capability.
            /// </summary>
            [Obsolete("Google deprecated gemini-2.5-flash on 2026-11-02. From 2026-12-01 it routes to gemini-3.5-flash-lite and bills at that model's rates. Use Models.Gemini35FlashLite or Models.Gemini38Flash.")]
            public const string Gemini25Flash = "gemini-2.5-flash";
            /// <summary>Older low-cost model. Google limits access to projects that used the 2.5
            /// models before September 18, 2026. Audio input costs more than text input.</summary>
            public const string Gemini25FlashLite = "gemini-2.5-flash-lite";
            /// <summary>Google shut this model down on September 29, 2025. Use <see cref="Gemini38Flash"/>.</summary>
            [Obsolete("Google shut down gemini-1.5-pro on 2025-09-29. Use Models.Gemini38Flash.")]
            public const string Gemini15Pro = "gemini-1.5-pro";
            /// <summary>Google shut this model down on September 29, 2025. Use <see cref="Gemini38Flash"/>.</summary>
            [Obsolete("Google shut down gemini-1.5-flash on 2025-09-29. Use Models.Gemini38Flash.")]
            public const string Gemini15Flash = "gemini-1.5-flash";
            /// <summary>Google has retired this model. It is not in Google's current model list. Use <see cref="Gemini38Flash"/>.</summary>
            [Obsolete("Google has retired gemini-pro. Use Models.Gemini38Flash.")]
            public const string GeminiPro = "gemini-pro";
            /// <summary>Google has retired this model. It is not in Google's current model list. Use <see cref="Gemini38Flash"/>.</summary>
            [Obsolete("Google has retired gemini-1.0-pro. Use Models.Gemini38Flash.")]
            public const string Gemini10Pro = "gemini-1.0-pro";

            // Embeddings.
            /// <summary>Google shut this model down on October 30, 2025. Use <see cref="GeminiEmbedding2"/>.</summary>
            [Obsolete("Google shut down embedding-001 on 2025-10-30. Use Models.GeminiEmbedding2.")]
            public const string Embedding001 = "embedding-001";
            /// <summary>Google shut this model down on January 14, 2026. Use <see cref="GeminiEmbedding2"/>.</summary>
            [Obsolete("Google shut down text-embedding-004 on 2026-01-14. Use Models.GeminiEmbedding2.")]
            public const string TextEmbedding004 = "text-embedding-004";
            /// <summary>
            /// General-purpose text embedding model. Google lists a shutdown date of May 14, 2028
            /// for this model. The recommended replacement is <see cref="GeminiEmbedding2"/>. The
            /// model still works today.
            /// </summary>
            public const string GeminiEmbedding001 = "gemini-embedding-001";
            /// <summary>Multimodal embedding model (text, image, video, audio, PDF).</summary>
            public const string GeminiEmbedding2 = "gemini-embedding-2";

            /// <summary>A non-exhaustive list of common content-generation models (informational).</summary>
            public static readonly string[] ContentGenerationModels =
            {
                GeminiHelium,
                Gemini4Hydrogen,
                Gemini4Carbon,
                Gemini4Neon,
                Gemini38Flash,
                Gemini36Flash,
                Gemini31Pro,
                Gemini3Flash,
                Gemini35FlashLite,
                Gemini31FlashLite
            };

            /// <summary>A non-exhaustive list of common embedding models (informational).</summary>
            public static readonly string[] EmbeddingModels =
            {
                GeminiEmbedding2,
                GeminiEmbedding001
            };

            /// <summary>The recommended general-purpose model (GA).</summary>
            public static string Recommended => Gemini38Flash;

            /// <summary>The fastest / most cost-efficient model (GA).</summary>
            public static string Fastest => Gemini35FlashLite;

            /// <summary>
            /// The recommended model for image generation: the efficient flash variant, not the
            /// higher-cost "pro" one. This is still <see cref="Gemini31FlashImage"/>, which Google
            /// deprecated on October 6, 2026 without a shutdown date. We tried
            /// <see cref="GeminiNanoBanana21"/> as the default on 2026-10-10 and kept the old model:
            /// the newer one answered simple prompts with <c>finishReason: IMAGE_RECITATION</c> and no
            /// image ("A small red circle on a plain white background" failed 2 of 2 calls, and a plain
            /// blue rectangle failed 1 of 6), while the old model returned an image. Pass
            /// <see cref="GeminiNanoBanana21"/> explicitly to use it, and check
            /// <c>GenerateContentResponse.FinishReason</c> when no image comes back. Pass
            /// <see cref="Gemini3ProImage"/> for higher quality, or <see cref="Gemini31FlashLiteImage"/>
            /// for the fastest and cheapest option. Change this default once Google sets a shutdown
            /// date for the old model. Google's deprecations page now names <see cref="GeminiNanoBanana3"/>
            /// as the replacement. We have not tested that model.
            /// </summary>
            public static string RecommendedImage => Gemini31FlashImage;

            /// <summary>
            /// The recommended model for text-to-speech: <see cref="Gemini38FlashLiteTts"/>, the
            /// cheaper of the two 3.8 models. It has a free tier on Google's Standard rate. Pass
            /// <see cref="Gemini38FlashTts"/> explicitly for the highest voice quality. Before 6.8.0
            /// this was <c>gemini-2.5-flash-preview-tts</c>, which shuts down on January 30, 2027.
            /// </summary>
            public static string RecommendedTts => Gemini38FlashLiteTts;

            /// <summary>
            /// The recommended model for speech-to-text, <see cref="Gemini35Transcribe"/>. Google
            /// recommends <see cref="GeminiTranscribe1"/> as a drop-in upgrade as of December 10, 2026,
            /// but this property keeps the older model as the default. With speaker diarization, the new
            /// model accepts 15 minutes and the old model accepts 30, so a changed default could break
            /// diarized recordings between those two lengths. Google offers
            /// <see cref="GeminiTranscribe1"/> on the Interactions API and on <c>generateContent</c>.
            /// This library calls both models through the Interactions API and does not map
            /// <c>audioTranscriptionConfig</c>; use
            /// <see cref="Junaid.GoogleGemini.Net.Services.Interfaces.ITranscriptionService"/> rather
            /// than <c>GenerateAsync</c>.
            /// </summary>
            public static string RecommendedTranscription => Gemini35Transcribe;

            /// <summary>
            /// The recommended model for the Decisions API: <see cref="GeminiDecision2"/>. Use
            /// <see cref="Junaid.GoogleGemini.Net.Services.Interfaces.IDecisionService"/>.
            /// </summary>
            public static string RecommendedDecision => GeminiDecision2;
        }

        #endregion Model Information

        #region Safety Configuration

        /// <summary>
        /// Constants for safety categories in the Gemini API
        /// </summary>
        public static class SafetyCategories
        {
            /// <summary>
            /// Content intended to harass, bully, or abuse
            /// </summary>
            public const string Harassment = "HARM_CATEGORY_HARASSMENT";

            /// <summary>
            /// Content expressing hate, bias, or identity attacks
            /// </summary>
            public const string HateSpeech = "HARM_CATEGORY_HATE_SPEECH";

            /// <summary>
            /// Sexually explicit content
            /// </summary>
            public const string SexuallyExplicit = "HARM_CATEGORY_SEXUALLY_EXPLICIT";

            /// <summary>
            /// Content promoting dangerous or illegal activities
            /// </summary>
            public const string DangerousContent = "HARM_CATEGORY_DANGEROUS_CONTENT";

            /// <summary>
            /// Gets all valid safety categories supported by the Gemini API
            /// </summary>
            public static readonly string[] All =
            {
                Harassment,
                HateSpeech,
                SexuallyExplicit,
                DangerousContent
            };
        }

        /// <summary>
        /// Constants for safety thresholds in the Gemini API
        /// </summary>
        public static class SafetyThresholds
        {
            /// <summary>
            /// Use the default threshold for this safety category (threshold determined by the model)
            /// </summary>
            public const string Unspecified = "HARM_BLOCK_THRESHOLD_UNSPECIFIED";

            /// <summary>
            /// Block content with low probability of matching safety category
            /// </summary>
            public const string Low = "BLOCK_LOW_AND_ABOVE";

            /// <summary>
            /// Block content with medium or higher probability of matching safety category
            /// </summary>
            public const string Medium = "BLOCK_MEDIUM_AND_ABOVE";

            /// <summary>
            /// Block only content with high probability of matching safety category
            /// </summary>
            public const string High = "BLOCK_ONLY_HIGH";

            /// <summary>
            /// Do not block any content based on safety category
            /// </summary>
            public const string None = "BLOCK_NONE";
        }

        /// <summary>
        /// Constants for safety rating probabilities in the Gemini API responses
        /// </summary>
        public static class SafetyProbabilities
        {
            public const string Unspecified = "HARM_PROBABILITY_UNSPECIFIED";
            public const string Negligible = "NEGLIGIBLE";
            public const string Low = "LOW";
            public const string Medium = "MEDIUM";
            public const string High = "HIGH";

            /// <summary>
            /// Gets all probability levels in order from lowest to highest
            /// </summary>
            public static readonly string[] InOrder =
            {
                Negligible,
                Low,
                Medium,
                High
            };
        }

        #endregion Safety Configuration

        #region Embeddings

        /// <summary>
        /// Task types for embeddings. This tells the model how the vector will be used so it can optimize it.
        /// </summary>
        public static class EmbeddingTaskTypes
        {
            public const string RetrievalQuery = "RETRIEVAL_QUERY";
            public const string RetrievalDocument = "RETRIEVAL_DOCUMENT";
            public const string SemanticSimilarity = "SEMANTIC_SIMILARITY";
            public const string Classification = "CLASSIFICATION";
            public const string Clustering = "CLUSTERING";
            public const string QuestionAnswering = "QUESTION_ANSWERING";
            public const string FactVerification = "FACT_VERIFICATION";
            public const string CodeRetrievalQuery = "CODE_RETRIEVAL_QUERY";
        }

        #endregion Embeddings

        #region API Limits

        /// <summary>
        /// API limits and constraints
        /// </summary>
        public static class Limits
        {
            /// <summary>
            /// Maximum text input length for most models
            /// </summary>
            public const int MaxTextLength = 100000;

            /// <summary>
            /// Maximum image file size (20MB)
            /// </summary>
            public const int MaxImageSize = 20 * 1024 * 1024;

            /// <summary>
            /// Maximum number of messages in chat history
            /// </summary>
            public const int MaxChatMessages = 50;

            /// <summary>
            /// Maximum length per chat message
            /// </summary>
            public const int MaxMessageLength = 10000;

            /// <summary>
            /// Default rate limit requests per minute
            /// </summary>
            public const int DefaultRequestsPerMinute = 60;

            /// <summary>
            /// Default rate limit tokens per minute
            /// </summary>
            public const int DefaultTokensPerMinute = 60000;

            /// <summary>
            /// Maximum batch size for embedding requests
            /// </summary>
            public const int MaxEmbeddingBatchSize = 100;

            /// <summary>
            /// Maximum text length for embedding requests
            /// </summary>
            public const int MaxEmbeddingTextLength = 20000;
        }

        #endregion API Limits

        #region Default Values

        /// <summary>
        /// Default values for various configuration options
        /// </summary>
        public static class Defaults
        {
            /// <summary>
            /// Default timeout in seconds. Generous by default because current models (Gemini 3
            /// "thinking" models) can take well over a minute on a single call at a high reasoning
            /// depth; a short timeout produces spurious GeminiTimeoutExceptions.
            /// </summary>
            public const int TimeoutSeconds = 100;

            /// <summary>
            /// The largest value that <c>GeminiOptions.TimeoutSeconds</c> accepts: 3,600 seconds (one
            /// hour). Google's own guidance needs far more than the old limit of 300 seconds. Its
            /// Flex tier docs say to allow 10 minutes or more per call, and its Gemini 4 migration
            /// notes say to allow at least 15 minutes for hard prompts. Raise
            /// <c>TimeoutSeconds</c> for those calls. The default stays at <see cref="TimeoutSeconds"/>.
            /// </summary>
            public const int MaxTimeoutSeconds = 3600;

            /// <summary>
            /// Default maximum retries
            /// </summary>
            public const int MaxRetries = 3;

            /// <summary>
            /// The largest value that <c>GeminiOptions.MaxRetries</c> accepts. 0 turns retries off and
            /// is always valid.
            /// </summary>
            public const int MaxRetriesLimit = 5;

            /// <summary>
            /// Default temperature for content generation
            /// </summary>
            public const float Temperature = 0.7f;

            /// <summary>
            /// Default model for new requests (a current GA model).
            /// </summary>
            public const string Model = Models.Gemini38Flash;
        }

        #endregion Default Values

        #region Reasoning & Media

        /// <summary>
        /// Lifecycle stages from <c>response.modelStatus.modelStage</c>. The client logs one warning
        /// per model when the stage is <see cref="Legacy"/>, <see cref="Deprecated"/> or
        /// <see cref="Retired"/>.
        /// </summary>
        public static class ModelStages
        {
            public const string Unspecified = "MODEL_STAGE_UNSPECIFIED";
            public const string UnstableExperimental = "UNSTABLE_EXPERIMENTAL";
            public const string Experimental = "EXPERIMENTAL";
            public const string Preview = "PREVIEW";
            public const string Stable = "STABLE";
            public const string Legacy = "LEGACY";
            public const string Deprecated = "DEPRECATED";
            public const string Retired = "RETIRED";
        }

        /// <summary>Values for <c>TranscriptionOptions.Mode</c>.</summary>
        public static class TranscriptionModes
        {
            /// <summary>Lets the model edit the transcript, for example with <c>SourceText</c>.</summary>
            public const string Smart = "smart";

            /// <summary>A literal transcript with no edits.</summary>
            public const string Verbatim = "verbatim";
        }

        /// <summary>Values for <c>SpeechConfig.textNormalization</c>.</summary>
        public static class TextNormalizations
        {
            /// <summary>Accepted on both 3.8 TTS models on 2026-12-06 UTC.</summary>
            public const string Auto = "AUTO";

            /// <summary>Returned HTTP 400 on both 3.8 TTS models on 2026-12-06 UTC. Try your model.</summary>
            public const string Enabled = "ENABLED";

            /// <summary>Returned HTTP 400 on both 3.8 TTS models on 2026-12-06 UTC. Try your model.</summary>
            public const string Disabled = "DISABLED";
        }

        /// <summary>
        /// Values for <c>GeminiRequestOptions.ServiceTier</c>. Google charges Flex at half the
        /// Standard rate and Priority at 1.8 times it (pricing page, 2026-12-08). Flex cached input
        /// costs the same as Standard on <c>gemini-3.1-pro-preview</c> and
        /// <c>gemini-3-flash-preview</c>. A Flex request can be slow and can return HTTP 503 when
        /// capacity is full.
        /// </summary>
        public static class ServiceTiers
        {
            /// <summary>The default tier. The library sends nothing for this value unless you set it.</summary>
            public const string Standard = "standard";

            /// <summary>Half price, slower, and best effort. Google may return HTTP 503 when full.</summary>
            public const string Flex = "flex";

            /// <summary>1.8 times the Standard price, with higher rate limits.</summary>
            public const string Priority = "priority";
        }

        /// <summary>Values for <c>RequestCacheControl.Mode</c> (<c>cacheControl.mode</c>).</summary>
        public static class CacheControlModes
        {
            /// <summary>
            /// Stops new cache writes for this request while cached-read lookups still work. Google
            /// says this takes effect on 2027-01-12.
            /// </summary>
            public const string Off = "OFF";
        }

        /// <summary>
        /// Thinking levels for Gemini 3+ (<c>thinkingConfig.thinkingLevel</c>). Controls reasoning depth.
        /// Not every model accepts every level. Live-verified on 2026-10-10: <c>gemini-3.8-flash</c>
        /// accepts low, medium and high, and returns HTTP 400 for <see cref="Minimal"/>. Per Google,
        /// <c>gemini-3.6-flash</c> and <c>gemini-3.5-flash-lite</c> accept all four levels, and
        /// <c>gemini-nano-banana-2.1</c> accepts minimal, medium and high. To cut thinking on
        /// <c>gemini-3.8-flash</c>, <c>GeminiRequestOptions.ThinkingBudget = 0</c> was accepted (HTTP 200)
        /// and usually produced no thought tokens, but one call in eight still thought. Google's docs do not
        /// describe that, so treat it as observed behavior, not a guarantee. Google says
        /// <c>gemini-helium</c> accepts all five levels and is the only Gemini 4 model that supports
        /// <see cref="Minimal"/>. Live-verified on 2026-12-27: <c>gemini-helium</c> accepts
        /// <see cref="Minimal"/> and <see cref="XHigh"/>. The other four Gemini 4 models
        /// (<c>gemini-4-hydrogen</c>, <c>gemini-4-carbon</c>, <c>gemini-4-argon</c> and
        /// <c>gemini-4-neon</c>) do not support <see cref="Minimal"/>. <c>gemini-4-hydrogen</c> and
        /// <c>gemini-4-carbon</c> returned HTTP 400 for it in live tests on 2026-11-16. Argon and Neon
        /// returned HTTP 400 for it on 2026-12-06 (run 47672969781). Google says <c>gemini-4-neon</c>
        /// and <c>gemini-4-hydrogen</c> accept <see cref="XHigh"/>.
        /// </summary>
        public static class ThinkingLevels
        {
            /// <summary>Not supported by <c>gemini-3.8-flash</c> or by the four older Gemini 4 models (HTTP 400). Live-verified on 2026-12-27: <c>gemini-helium</c> accepts it. Google says it is the only Gemini 4 model that does.</summary>
            public const string Minimal = "minimal";
            public const string Low = "low";
            public const string Medium = "medium";
            public const string High = "high";
            /// <summary>
            /// <c>gemini-4-neon</c> and <c>gemini-4-hydrogen</c> accept this level.
            /// <c>gemini-4-carbon</c> and <c>gemini-4-argon</c> return HTTP 400 (live-verified for
            /// Carbon and Argon on 2026-11-16). Live-verified on 2026-12-27: <c>gemini-helium</c>
            /// accepts it too.
            /// </summary>
            public const string XHigh = "xhigh";
        }

        /// <summary>
        /// Upper case levels for <c>Part.MediaResolution.Level</c> (<c>Part.mediaResolution.level</c>).
        /// The generation-level <see cref="MediaResolutions"/> values are lower case and apply to
        /// <c>generationConfig.mediaResolution</c>. Live-verified on 2026-12-06: only
        /// <c>ULTRA_HIGH</c> showed an effect. <c>HIGH</c> matched the default. <c>LOW</c> and
        /// <c>MEDIUM</c> are untested.
        /// </summary>
        public static class PartMediaResolutionLevels
        {
            public const string Low = "MEDIA_RESOLUTION_LOW";
            public const string Medium = "MEDIA_RESOLUTION_MEDIUM";
            public const string High = "MEDIA_RESOLUTION_HIGH";
            public const string UltraHigh = "MEDIA_RESOLUTION_ULTRA_HIGH";
        }

        /// <summary>
        /// Media resolution settings for image/video/PDF parts (Gemini 3+).
        /// </summary>
        public static class MediaResolutions
        {
            public const string Low = "media_resolution_low";
            public const string Medium = "media_resolution_medium";
            public const string High = "media_resolution_high";
            public const string UltraHigh = "media_resolution_ultra_high";
        }

        #endregion Reasoning & Media

        #region Image Generation

        /// <summary>
        /// Output modalities for <c>generationConfig.responseModalities</c>. Set <c>[Text, Image]</c>
        /// (or just <c>[Image]</c> on models that allow image-only output) to get generated images back
        /// as <c>inlineData</c> parts, see <c>GenerateContentResponse.Images()</c>. Set <c>[Audio]</c>
        /// on a TTS model to get generated speech back the same way, see
        /// <c>GenerateContentResponse.Audio()</c>.
        /// </summary>
        public static class ResponseModalities
        {
            public const string Text = "TEXT";
            public const string Image = "IMAGE";
            public const string Audio = "AUDIO";
        }

        /// <summary>
        /// Aspect ratios for <c>generationConfig.imageConfig.aspectRatio</c> (Gemini 3+ image models).
        /// </summary>
        public static class ImageAspectRatios
        {
            public const string Square = "1:1";
            public const string Landscape3x2 = "3:2";
            public const string Portrait2x3 = "2:3";
            public const string Portrait3x4 = "3:4";
            public const string Landscape4x3 = "4:3";
            public const string Portrait4x5 = "4:5";
            public const string Landscape5x4 = "5:4";
            public const string Portrait9x16 = "9:16";
            public const string Widescreen16x9 = "16:9";
            public const string Ultrawide21x9 = "21:9";

            /// <summary>Tall strip. Listed in Google's API reference for <c>gemini-nano-banana-2.1</c> (GA October 2026).</summary>
            public const string Tall1x4 = "1:4";
            /// <summary>Wide strip. Added with <c>gemini-nano-banana-2.1</c> (GA October 2026).</summary>
            public const string Wide4x1 = "4:1";
            /// <summary>Very tall strip. Live-verified on <c>gemini-nano-banana-2.1</c> (GA October 2026).</summary>
            public const string Tall1x8 = "1:8";
            /// <summary>Very wide strip. Added with <c>gemini-nano-banana-2.1</c> (GA October 2026).</summary>
            public const string Wide8x1 = "8:1";
        }

        /// <summary>
        /// Resolutions for <c>generationConfig.imageConfig.imageSize</c> (Gemini 3+ image models).
        /// </summary>
        public static class ImageSizes
        {
            /// <summary>
            /// The API accepts <c>512</c> as a value, and Google documents it for
            /// <c>gemini-3.1-flash-image</c>. <c>gemini-nano-banana-2.1</c> rejects it with HTTP 400
            /// ("Image size 512 is not supported for this model"), live-verified on 2026-10-10.
            /// </summary>
            public const string FiveTwelve = "512";
            public const string OneK = "1K";
            public const string TwoK = "2K";
            public const string FourK = "4K";
        }

        #endregion Image Generation

        #region Audio & Video

        /// <summary>
        /// Output encodings for <c>generationConfig.responseFormat.audio.mimeType</c> on the Gemini 3.8
        /// TTS models. Live-verified on 2026-10-10: without this setting a unary call returns
        /// <c>audio/wav</c> and a streaming call returns <c>audio/l16</c>.
        /// </summary>
        public static class AudioFormats
        {
            /// <summary>
            /// Raw 16-bit linear PCM, returned as <c>audio/l16; rate=24000; channels=1</c>. This is the
            /// shape <c>GeneratedAudio.ToWav()</c> wraps in a WAV header.
            /// </summary>
            public const string Pcm16 = "AUDIO_L16";
            /// <summary>A WAV file with a RIFF header. This is the default for a unary 3.8 TTS call.</summary>
            public const string Wav = "AUDIO_WAV";
            /// <summary>8-bit G.711 mu-law, for telephony. <c>ToWav()</c> does not convert this format.</summary>
            public const string Mulaw = "AUDIO_MULAW";
            /// <summary>8-bit G.711 A-law, for telephony. <c>ToWav()</c> does not convert this format.</summary>
            public const string Alaw = "AUDIO_ALAW";
        }

        /// <summary>
        /// Values for <c>Part.MediaProcessing</c>, which controls how the model reads a video part.
        /// <see cref="Static"/> and <see cref="Agentic"/> were live-tested on 2026-10-10 against short
        /// clips. <see cref="Auto"/> was live-verified on 2026-12-27 on Gemini Helium. See
        /// <c>Part.MediaProcessing</c> for what we saw.
        /// </summary>
        public static class MediaProcessing
        {
            /// <summary>Fixed-rate frame extraction. All frames go into the context.</summary>
            public const string Static = "STATIC";
            /// <summary>
            /// Let the server pick static or agentic processing. Google says Gemini Helium uses this
            /// default only for supported Google SDK versions when the field is omitted. Direct REST
            /// callers and third-party SDKs get STATIC. Google says an explicit AUTO always works.
            /// Live-verified on 2026-12-27: Gemini Helium accepted an explicit AUTO on a short video
            /// clip. The answer was correct, and the call used 189 prompt tokens. Google says AUTO
            /// together with <c>VideoMetadata</c> returns HTTP 400, so set STATIC when you send video
            /// metadata.
            /// </summary>
            public const string Auto = "AUTO";
            /// <summary>
            /// The model navigates the video on demand and asks for transcripts, frames or audio as it
            /// needs them. Google calls this "recommended for most use cases" and claims up to 88%
            /// fewer tokens on long videos. On two 10-second clips it used slightly more. On one 5-minute
            /// screen recording it used 81% fewer (4,483 tokens against 24,149). It bills the loaded media as
            /// tool-use tokens (<c>UsageMetadata.ToolUsePromptTokenCount</c>).
            /// </summary>
            public const string Agentic = "AGENTIC";
        }

        /// <summary>
        /// Values for <c>Part.DocumentMetadata.ContentLayers</c> (<c>documentMetadata.contentLayers</c>).
        /// When you omit <c>DocumentMetadata</c>, Google says Gemini Helium sends and bills
        /// <see cref="PageImage"/> only. Google says Hydrogen, Carbon and Neon send and bill page images
        /// and extracted text. Set both values to send both layers. Google says passing
        /// <see cref="PageText"/> alone omits rendered page images, and explicitly requesting it bills
        /// the extracted text tokens. Live-verified on 2026-12-27: Gemini Helium accepted both
        /// <c>["PAGE_IMAGE"]</c> and <c>["PAGE_IMAGE", "PAGE_TEXT"]</c> on a three-page PDF. The calls
        /// used 1,660 and 1,684 prompt tokens.
        /// </summary>
        public static class DocumentContentLayers
        {
            /// <summary>Rendered page images.</summary>
            public const string PageImage = "PAGE_IMAGE";
            /// <summary>Extracted text from the document.</summary>
            public const string PageText = "PAGE_TEXT";
        }

        #endregion Audio & Video
    }
}