using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI.Evaluation;
using SupportTriage.Poc;

namespace SupportTriage.Evaluation;

/// <summary>Answer-key labels for one email, passed to the evaluators as additional context.</summary>
public sealed class ExpectedLabels(string category, string? priority)
    : EvaluationContext("Expected labels", $"{category}/{priority ?? "-"}")
{
    public string Category { get; } = category;
    public string? Priority { get; } = priority;
}

/// <summary>Shared plumbing: the model response is the TriageResult as JSON; empty text means no valid result (scores 0).</summary>
public abstract class MatchEvaluator(string metricName) : IEvaluator
{
    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };

    public IReadOnlyCollection<string> EvaluationMetricNames { get; } = [metricName];

    public ValueTask<EvaluationResult> EvaluateAsync(
        IEnumerable<ChatMessage> messages, ChatResponse modelResponse, ChatConfiguration? chatConfiguration = null,
        IEnumerable<EvaluationContext>? additionalContext = null, CancellationToken cancellationToken = default)
    {
        var expected = additionalContext?.OfType<ExpectedLabels>().Single()
            ?? throw new InvalidOperationException("ExpectedLabels context is required.");
        var text = modelResponse.Text;
        var actual = string.IsNullOrWhiteSpace(text) ? null : JsonSerializer.Deserialize<TriageResult>(text, Json);

        var match = actual is not null && Matches(expected, actual);
        var metric = new NumericMetric(metricName, match ? 1 : 0, actual is null ? "no valid result" : null);
        return new ValueTask<EvaluationResult>(new EvaluationResult(metric));
    }

    protected abstract bool Matches(ExpectedLabels expected, TriageResult actual);
}

public sealed class CategoryMatchEvaluator() : MatchEvaluator("CategoryMatch")
{
    protected override bool Matches(ExpectedLabels expected, TriageResult actual) =>
        actual.Category.ToString() == expected.Category;
}

/// <summary>Null matches null (NotActionable has no priority).</summary>
public sealed class PriorityMatchEvaluator() : MatchEvaluator("PriorityMatch")
{
    protected override bool Matches(ExpectedLabels expected, TriageResult actual) =>
        actual.Priority?.ToString() == expected.Priority;
}
