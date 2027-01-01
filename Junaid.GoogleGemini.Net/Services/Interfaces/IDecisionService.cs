using Junaid.GoogleGemini.Net.Models.GoogleApi;

namespace Junaid.GoogleGemini.Net.Services.Interfaces;

/// <summary>
/// Answers <c>noul</c> (yes or no), <c>choice</c> and <c>score</c> questions with Google's Decisions
/// API (<c>POST /v1beta/decisions</c>). Use <see cref="IReadOnlyList{DecisionInput}"/> input for
/// media or several text blocks. The string overload sends one text block.
/// <para>
/// The service sends requests through the shared HTTP pipeline. A custom
/// <see cref="Infrastructure.Interfaces.IGeminiClient"/> does not affect it. HTTP pipeline handlers
/// do.
/// </para>
/// <para>
/// Blocked input throws <see cref="Exceptions.GeminiContentException"/> with
/// <see cref="Exceptions.GeminiContentException.BlockReason"/>. Other API failures throw
/// <see cref="Exceptions.GeminiApiException"/>.
/// </para>
/// </summary>
public interface IDecisionService
{
    /// <summary>Sends one text block and a map of questions.</summary>
    /// <param name="input">The text to judge. It must not be null or empty.</param>
    /// <param name="questions">One to 1,000 questions. It must not be null or empty.</param>
    /// <param name="model">
    /// The model. Null uses <see cref="Infrastructure.Utilities.GeminiConstants.Models.RecommendedDecision"/>.
    /// A blank name throws <see cref="ArgumentException"/>.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<DecisionResponse> DecideAsync(
        string input,
        IReadOnlyDictionary<string, DecisionQuestion> questions,
        string? model = null,
        CancellationToken cancellationToken = default);

    /// <summary>Sends one or more input blocks and a map of questions.</summary>
    /// <param name="input">The input blocks. It must not be null or empty.</param>
    /// <param name="questions">One to 1,000 questions. It must not be null or empty.</param>
    /// <param name="model">
    /// The model. Null uses <see cref="Infrastructure.Utilities.GeminiConstants.Models.RecommendedDecision"/>.
    /// A blank name throws <see cref="ArgumentException"/>.
    /// </param>
    /// <param name="cancellationToken">Cancellation token.</param>
    Task<DecisionResponse> DecideAsync(
        IReadOnlyList<DecisionInput> input,
        IReadOnlyDictionary<string, DecisionQuestion> questions,
        string? model = null,
        CancellationToken cancellationToken = default);
}
