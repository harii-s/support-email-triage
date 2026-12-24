using System.Text.Json.Serialization;

namespace SupportTriage.Poc;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Category
{
    Bug,
    Access,
    Billing,
    FeatureRequest,
    Question,
    NotActionable
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Priority
{
    P0,
    P1,
    P2,
    P3
}

/// <summary>Model output. Priority is null only for NotActionable.</summary>
public record TriageResult(
    Category Category,
    Priority? Priority,
    string Title,
    string Summary,
    Dictionary<string, string> ExtractedFields,
    double Confidence);

/// <summary>One line of the results file. Id is for joining with the golden set in M1.5; never sent to the model.</summary>
public record ResultRow(
    string Id,
    TriageResult? Result,
    int InputTokens,
    int OutputTokens,
    long LatencyMs,
    int Attempts,
    string? Error);
