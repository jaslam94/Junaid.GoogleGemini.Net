using Junaid.GoogleGemini.Net.Infrastructure;
using Junaid.GoogleGemini.Net.Infrastructure.Utilities;
using Junaid.GoogleGemini.Net.Models.GoogleApi;
using Junaid.GoogleGemini.Net.Services.Interfaces;

namespace Junaid.GoogleGemini.Net.Services;

internal sealed class DecisionService : IDecisionService
{
    private readonly GeminiClient _client;

    public DecisionService(GeminiClient client)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
    }

    public Task<DecisionResponse> DecideAsync(
        string input,
        IReadOnlyDictionary<string, DecisionQuestion> questions,
        string? model = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(input))
        {
            throw new ArgumentException("Input is required.", nameof(input));
        }

        return DecideAsync([DecisionInput.FromText(input)], questions, model, cancellationToken);
    }

    public Task<DecisionResponse> DecideAsync(
        IReadOnlyList<DecisionInput> input,
        IReadOnlyDictionary<string, DecisionQuestion> questions,
        string? model = null,
        CancellationToken cancellationToken = default)
    {
        if (input is null || input.Count == 0)
        {
            throw new ArgumentException("Input is required.", nameof(input));
        }

        if (questions is null || questions.Count == 0)
        {
            throw new ArgumentException("At least one question is required.", nameof(questions));
        }

        var effectiveModel = model ?? GeminiConstants.Models.RecommendedDecision;
        ValidationUtilities.ValidateModelName(effectiveModel, nameof(model));

        var copiedQuestions = new Dictionary<string, DecisionQuestion>();
        foreach (var question in questions)
        {
            copiedQuestions[question.Key] = question.Value;
        }

        var request = new DecisionRequest
        {
            Model = effectiveModel,
            Input = new List<DecisionInput>(input),
            Questions = copiedQuestions,
        };

        return _client.PostDecisionAsync(request, cancellationToken);
    }
}
