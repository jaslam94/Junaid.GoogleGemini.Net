using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Junaid.GoogleGemini.Net.Models.Requests;

namespace Junaid.GoogleGemini.Net.Infrastructure.Factories
{
    /// <summary>
    /// Factory for creating simple Gemini API requests without builder pattern overhead
    /// </summary>
    public static class RequestFactory
    {
        /// <summary>
        /// Creates a simple text request. When <see cref="GeminiRequestOptions.SpeakerVoices"/> or
        /// <see cref="GeminiRequestOptions.SpeechStyle"/> is set, the text may become several parts that
        /// carry <c>speechMetadata</c>. See <c>PLAN-tts-3-8.md</c>.
        /// </summary>
        public static GenerateContentRequest CreateTextRequest(string text, GeminiRequestOptions? options = null)
        {
            var content = new Content
            {
                Role = "user",
                Parts = SpeechScript.BuildTextParts(text, options)
            };

            return new GenerateContentRequest
            {
                Contents = new List<Content> { content },
                GenerationConfig = CreateGenerationConfig(options),
                SystemInstruction = BuildSystemInstruction(options),
                Tools = BuildTools(options),
                ToolConfig = options?.ToolConfig,
                CachedContent = options?.CachedContent,
                Store = options?.Store,
                Labels = options?.Labels,
                ServiceTier = options?.ServiceTier,
                CacheControl = BuildCacheControl(options),
                SafetySettings = options?.SafetySettings ?? GetDefaultSafetySettings()
            };
        }

        /// <summary>
        /// Creates a simple vision request (text + image)
        /// </summary>
        public static GenerateContentRequest CreateVisionRequest(
            string text, 
            FileObject image, 
            GeminiRequestOptions? options = null,
            bool streaming = false)
        {
            var parts = new List<Part>
            {
                new() { Text = text },
                new() 
                { 
                    InlineData = new InlineData
                    {
                        Data = Convert.ToBase64String(image.FileContent),
                        MimeType = FileUtilities.GetMimeType(image.FileName)
                    }
                }
            };

            var content = new Content
            {
                Role = "user",
                Parts = parts
            };

            return new GenerateContentRequest
            {
                Contents = new List<Content> { content },
                GenerationConfig = CreateGenerationConfig(options),
                SystemInstruction = BuildSystemInstruction(options),
                Tools = BuildTools(options),
                ToolConfig = options?.ToolConfig,
                CachedContent = options?.CachedContent,
                Store = options?.Store,
                Labels = options?.Labels,
                ServiceTier = options?.ServiceTier,
                CacheControl = BuildCacheControl(options),
                SafetySettings = options?.SafetySettings ?? ConfigurationUtilities.CreateSafetySettings(ConfigurationUtilities.GetDefaultSafetyThresholds())
            };
        }

        /// <summary>
        /// Creates a simple chat request from message history
        /// </summary>
        public static GenerateContentRequest CreateChatRequest(
            MessageObject[] messages, 
            GeminiRequestOptions? options = null)
        {
            var contents = messages.Select(msg => new Content
            {
                Role = msg.Role,
                Parts = new List<Part> { new() { Text = msg.Text } }
            }).ToList();

            return new GenerateContentRequest
            {
                Contents = contents,
                GenerationConfig = CreateGenerationConfig(options),
                SystemInstruction = BuildSystemInstruction(options),
                Tools = BuildTools(options),
                ToolConfig = options?.ToolConfig,
                CachedContent = options?.CachedContent,
                Store = options?.Store,
                Labels = options?.Labels,
                ServiceTier = options?.ServiceTier,
                CacheControl = BuildCacheControl(options),
                SafetySettings = options?.SafetySettings ?? GetDefaultSafetySettings()
            };
        }

        /// <summary>
        /// Builds a request directly from a list of <see cref="Content"/> items. Use this for full
        /// multi-turn control. It echoes back response parts (function calls, function responses, and
        /// Gemini 3 thought signatures) that the simpler text-based chat helpers can't represent.
        /// </summary>
        public static GenerateContentRequest CreateRequest(IEnumerable<Content> contents, GeminiRequestOptions? options = null)
        {
            return new GenerateContentRequest
            {
                Contents = contents.ToList(),
                GenerationConfig = CreateGenerationConfig(options),
                SystemInstruction = BuildSystemInstruction(options),
                Tools = BuildTools(options),
                ToolConfig = options?.ToolConfig,
                CachedContent = options?.CachedContent,
                Store = options?.Store,
                Labels = options?.Labels,
                ServiceTier = options?.ServiceTier,
                CacheControl = BuildCacheControl(options),
                SafetySettings = options?.SafetySettings ?? GetDefaultSafetySettings()
            };
        }

        /// <summary>Builds cacheControl from options, or null when no mode is set.</summary>
        private static RequestCacheControl? BuildCacheControl(GeminiRequestOptions? options) =>
            options?.CacheControlMode is { } mode
                ? new RequestCacheControl { Mode = mode }
                : null;

        /// <summary>
        /// Creates generation config from options
        /// </summary>
        private static GenerationConfig CreateGenerationConfig(GeminiRequestOptions? options)
        {
            // No options: send an empty config so the model uses its native defaults (notably
            // temperature 1.0 on Gemini 3, which advises against forcing a lower value).
            if (options == null)
            {
                return new GenerationConfig();
            }

            if (options.ResponseSchema is not null && options.ResponseJsonSchema is not null)
            {
                throw new InvalidOperationException("Set only one of ResponseSchema or ResponseJsonSchema, not both.");
            }

            return new GenerationConfig
            {
                Temperature = options.Temperature,
                MaxOutputTokens = options.MaxTokens,
                TopP = options.TopP,
                TopK = options.TopK,
                StopSequences = options.StopSequences,
                CandidateCount = options.CandidateCount,
                Seed = options.Seed,
                ResponseMimeType = options.ResponseMimeType,
                ResponseSchema = options.ResponseSchema,
                ResponseJsonSchema = options.ResponseJsonSchema,
                MediaResolution = options.MediaResolution,
                ThinkingConfig = BuildThinkingConfig(options),
                ResponseModalities = options.ResponseModalities,
                ImageConfig = BuildImageConfig(options),
                SpeechConfig = BuildSpeechConfig(options),
                ResponseFormat = BuildResponseFormat(options)
            };
        }

        /// <summary>Builds an audio response format from options, or null when no format is set.</summary>
        private static ResponseFormatConfig? BuildResponseFormat(GeminiRequestOptions options)
        {
            if (options.AudioFormat is null)
            {
                return null;
            }

            return new ResponseFormatConfig
            {
                Audio = new AudioResponseFormat { MimeType = options.AudioFormat }
            };
        }

        /// <summary>Builds an image config from options, or null when neither field is set.</summary>
        private static ImageConfig? BuildImageConfig(GeminiRequestOptions options)
        {
            if (options.ImageAspectRatio is null && options.ImageSize is null)
            {
                return null;
            }

            return new ImageConfig
            {
                AspectRatio = options.ImageAspectRatio,
                ImageSize = options.ImageSize
            };
        }

        /// <summary>
        /// Builds a speech config from options, or null when no voice or language is set.
        /// <see cref="GeminiRequestOptions.SpeakerVoices"/> takes priority over
        /// <see cref="GeminiRequestOptions.VoiceName"/> when both are set, since a script naming
        /// multiple speakers cannot sensibly also use one global voice.
        /// </summary>
        private static SpeechConfig? BuildSpeechConfig(GeminiRequestOptions options)
        {
            var languageCode = string.IsNullOrWhiteSpace(options.SpeechLanguageCode) ? null : options.SpeechLanguageCode;
            var textNormalization = string.IsNullOrWhiteSpace(options.TextNormalization) ? null : options.TextNormalization;

            if (options.SpeakerVoices is { Count: > 0 })
            {
                return new SpeechConfig
                {
                    LanguageCode = languageCode,
                    TextNormalization = textNormalization,
                    MultiSpeakerVoiceConfig = new MultiSpeakerVoiceConfig
                    {
                        SpeakerVoiceConfigs = options.SpeakerVoices
                            .Select(sv => new SpeakerVoiceConfig
                            {
                                Speaker = sv.Speaker,
                                VoiceConfig = CreateVoiceConfig(sv.VoiceName)
                            })
                            .ToList()
                    }
                };
            }

            if (options.VoiceName is not null)
            {
                return new SpeechConfig
                {
                    LanguageCode = languageCode,
                    TextNormalization = textNormalization,
                    VoiceConfig = CreateVoiceConfig(options.VoiceName)
                };
            }

            return languageCode is null && textNormalization is null
                ? null
                : new SpeechConfig { LanguageCode = languageCode, TextNormalization = textNormalization };
        }

        /// <summary>
        /// A custom voice id (<c>voice_...</c> or <c>voicekey_...</c>) goes in <c>voiceConfig.voice</c>.
        /// A named voice such as <c>Kore</c> goes in <c>prebuiltVoiceConfig</c>. Live-verified on
        /// 2026-10-10: the API looks up an id only through the first field.
        /// </summary>
        private static VoiceConfig CreateVoiceConfig(string voice) =>
            voice.StartsWith("voice_", StringComparison.Ordinal) || voice.StartsWith("voicekey_", StringComparison.Ordinal)
                ? new VoiceConfig { Voice = voice }
                : new VoiceConfig { PrebuiltVoiceConfig = new PrebuiltVoiceConfig { VoiceName = voice } };

        /// <summary>Builds a system-instruction content block from options, or null when none is set.</summary>
        private static Content? BuildSystemInstruction(GeminiRequestOptions? options)
        {
            if (string.IsNullOrWhiteSpace(options?.SystemInstruction))
            {
                return null;
            }

            return new Content
            {
                Parts = new List<Part> { new() { Text = options!.SystemInstruction } }
            };
        }

        /// <summary>
        /// Assembles the tools list: an explicit <see cref="GeminiRequestOptions.Tools"/> wins; otherwise
        /// tools are built from declared functions and the Enable* flags. Returns null when there are none.
        /// </summary>
        private static List<Tool>? BuildTools(GeminiRequestOptions? options)
        {
            if (options is null)
            {
                return null;
            }

            if (options.Tools is { Count: > 0 })
            {
                return options.Tools;
            }

            var tools = new List<Tool>();

            if (options.Functions is { Count: > 0 })
            {
                tools.Add(new Tool { FunctionDeclarations = options.Functions });
            }
            if (options.EnableGoogleSearch)
            {
                tools.Add(new Tool { GoogleSearch = new GoogleSearchTool() });
            }
            if (options.EnableUrlContext)
            {
                tools.Add(new Tool { UrlContext = new UrlContextTool() });
            }
            if (options.EnableCodeExecution)
            {
                tools.Add(new Tool { CodeExecution = new CodeExecutionTool() });
            }

            return tools.Count > 0 ? tools : null;
        }

        /// <summary>Builds a thinking config from options, or null when neither thinking option is set.</summary>
        private static ThinkingConfig? BuildThinkingConfig(GeminiRequestOptions options)
        {
            if (options.ThinkingBudget is null && options.ThinkingLevel is null && options.IncludeThoughts is null)
            {
                return null;
            }

            // The API rejects requests that set both; fail fast with a clear message.
            if (options.ThinkingBudget is not null && options.ThinkingLevel is not null)
            {
                throw new ArgumentException(
                    "Set only one of ThinkingBudget (Gemini 2.5) or ThinkingLevel (Gemini 3+), not both.",
                    nameof(options));
            }

            return new ThinkingConfig
            {
                ThinkingBudget = options.ThinkingBudget,
                ThinkingLevel = options.ThinkingLevel,
                IncludeThoughts = options.IncludeThoughts
            };
        }

        /// <summary>
        /// Gets default safety settings
        /// </summary>
        private static List<SafetySetting> GetDefaultSafetySettings()
        {
            return ConfigurationUtilities.CreateSafetySettings(ConfigurationUtilities.GetDefaultSafetyThresholds());
        }

        /// <summary>
        /// Creates a simple text request for token counting (without generation config or safety settings)
        /// </summary>
        public static CountTokensRequest CreateTokenCountingTextRequest(string text)
        {
            var content = new Content
            {
                Role = "user",
                Parts = new List<Part> { new() { Text = text } }
            };

            return new CountTokensRequest
            {
                Contents = new List<Content> { content }
            };
        }

        /// <summary>
        /// Creates a vision request for token counting (text + image, without generation config or safety settings)
        /// </summary>
        public static CountTokensRequest CreateTokenCountingVisionRequest(string text, FileObject image)
        {
            var parts = new List<Part>
            {
                new() { Text = text },
                new() 
                { 
                    InlineData = new InlineData
                    {
                        Data = Convert.ToBase64String(image.FileContent),
                        MimeType = FileUtilities.GetMimeType(image.FileName)
                    }
                }
            };

            var content = new Content
            {
                Role = "user",
                Parts = parts
            };

            return new CountTokensRequest
            {
                Contents = new List<Content> { content }
            };
        }

        /// <summary>
        /// Creates a chat request for token counting (without generation config or safety settings)
        /// </summary>
        public static CountTokensRequest CreateTokenCountingChatRequest(MessageObject[] messages)
        {
            var contents = messages.Select(msg => new Content
            {
                Role = msg.Role,
                Parts = new List<Part> { new() { Text = msg.Text } }
            }).ToList();

            return new CountTokensRequest
            {
                Contents = contents
            };
        }

        /// <summary>
        /// Creates a token-counting request directly from a raw list of <see cref="Content"/> turns
        /// (without generation config or safety settings). The counterpart to <see cref="CreateRequest"/>
        /// for the <c>countTokens</c> endpoint, used to estimate cost for the raw-<c>Content</c>
        /// overload of <c>IGeminiService.ChatAsync</c>, the same way the other
        /// <c>CreateTokenCounting*Request</c> methods support their matching generation overloads.
        /// </summary>
        public static CountTokensRequest CreateTokenCountingRequest(IEnumerable<Content> contents)
        {
            return new CountTokensRequest
            {
                Contents = contents.ToList()
            };
        }

        /// <summary>
        /// Creates an embedding request for single text input (without generation config or safety settings)
        /// </summary>
        public static SingleEmbedContentRequest CreateEmbeddingRequest(string text, EmbeddingOptions? options = null)
        {
            var content = new Content
            {
                Role = "user",
                Parts = new List<Part> { new() { Text = text } }
            };

            return new SingleEmbedContentRequest
            {
                Content = content,
                TaskType = options?.TaskType,
                Title = options?.Title,
                OutputDimensionality = options?.OutputDimensionality
            };
        }

        /// <summary>
        /// Creates embedding content for batch requests
        /// </summary>
        public static Content CreateEmbeddingContent(string text)
        {
            return new Content
            {
                Role = "user",
                Parts = new List<Part> { new() { Text = text } }
            };
        }

        /// <summary>
        /// Creates embedding content from an optional text instruction plus optional inline media
        /// and/or a Files API reference, for multimodal embedding models (e.g. gemini-embedding-2;
        /// see PLAN-embeddings-multimodal.md). At least one of <paramref name="text"/>,
        /// <paramref name="mediaBytes"/>, or <paramref name="fileUri"/> should be set; an all-null
        /// call produces an empty <see cref="Content"/> the API will reject.
        /// </summary>
        /// <remarks>
        /// A separate method, not an overload of <see cref="CreateEmbeddingContent(string)"/>: a
        /// second overload with an all-optional signature would be ambiguous with the existing
        /// single-string one for a plain <c>CreateEmbeddingContent("text")</c> call.
        /// </remarks>
        public static Content CreateMultimodalEmbeddingContent(
            string? text, byte[]? mediaBytes = null, string? mimeType = null, string? fileUri = null)
        {
            var parts = new List<Part>();
            if (!string.IsNullOrEmpty(text))
            {
                parts.Add(new Part { Text = text });
            }
            if (mediaBytes is not null)
            {
                parts.Add(new Part
                {
                    InlineData = new InlineData { MimeType = mimeType ?? string.Empty, Data = Convert.ToBase64String(mediaBytes) }
                });
            }
            if (fileUri is not null)
            {
                parts.Add(new Part { FileData = new FileData { MimeType = mimeType, FileUri = fileUri } });
            }

            return new Content { Role = "user", Parts = parts };
        }

        /// <summary>
        /// Creates an embedding request from a pre-built <see cref="Content"/> (e.g. from
        /// <see cref="CreateMultimodalEmbeddingContent"/>), the multimodal counterpart to
        /// <see cref="CreateEmbeddingRequest(string, EmbeddingOptions?)"/>.
        /// </summary>
        public static SingleEmbedContentRequest CreateEmbeddingRequest(Content content, EmbeddingOptions? options = null)
        {
            return new SingleEmbedContentRequest
            {
                Content = content,
                TaskType = options?.TaskType,
                Title = options?.Title,
                OutputDimensionality = options?.OutputDimensionality
            };
        }
    }
}