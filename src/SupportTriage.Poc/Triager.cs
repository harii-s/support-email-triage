using System.ClientModel;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace SupportTriage.Poc;

/// <summary>Rate-limit settings. Defaults are conservative; set the real numbers from the Groq console limits page.</summary>
public record RateLimitOptions(
    int MinIntervalMs = 5000,
    int MaxRateLimitRetries = 5,
    int BaseBackoffSeconds = 2,
    int MaxBackoffSeconds = 60);

public class Triager(IChatClient client, Rubric rubric, RateLimitOptions? rateLimit = null)
{
    const int MaxAttempts = 2; // first try + one retry on invalid output

    readonly RateLimitOptions _rate = rateLimit ?? new RateLimitOptions();
    readonly string _systemPrompt = Prompts.BuildSystemPrompt(rubric);
    long _lastCallStartedAt; // Stopwatch timestamp of the previous call; calls run one at a time

    /// <summary>Triage one email. Only subject and body reach the model; id is just carried into the row.</summary>
    public async Task<ResultRow> TriageAsync(string id, string subject, string body, CancellationToken ct = default)
    {
        var messages = Prompts.BuildMessages(_systemPrompt, subject, body);
        long inputTokens = 0, outputTokens = 0;
        long latencyMs = 0; // model call time only: excludes throttle waits and 429 backoff
        string? lastError = null;

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            TriageResult? result = null;
            try
            {
                var (response, elapsedMs) = await CallModelAsync(messages, ct);
                latencyMs += elapsedMs;
                inputTokens += response.Usage?.InputTokenCount ?? 0;
                outputTokens += response.Usage?.OutputTokenCount ?? 0;

                if (response.TryGetResult(out var parsed))
                    result = parsed;
                else
                    lastError = "Model output could not be parsed into TriageResult.";
            }
            catch (JsonException ex)
            {
                lastError = $"Invalid JSON from model: {ex.Message}";
            }

            if (result is not null)
            {
                lastError = Validate(result);
                if (lastError is null)
                    return new ResultRow(id, result, (int)inputTokens, (int)outputTokens, latencyMs, attempt, null);
            }
        }

        return new ResultRow(id, null, (int)inputTokens, (int)outputTokens, latencyMs, MaxAttempts, lastError);
    }

    // Single seam for the model call: spaces calls apart, and retries with backoff on HTTP 429.
    // These retries are separate from the one invalid-output retry in TriageAsync.
    // Returns the response and the time of the successful request only (waits are not counted).
    async Task<(ChatResponse<TriageResult> Response, long ElapsedMs)> CallModelAsync(List<ChatMessage> messages, CancellationToken ct)
    {
        // Temperature 0: same email gives the same label from run to run, so the eval is repeatable.
        var options = new ChatOptions { Temperature = 0f };

        for (var retry = 0; ; retry++)
        {
            await ThrottleAsync(ct);
            try
            {
                var started = Stopwatch.GetTimestamp();
                var response = await client.GetResponseAsync<TriageResult>(messages, options, cancellationToken: ct);
                return (response, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            }
            catch (ClientResultException ex) when (ex.Status == 429 && retry < _rate.MaxRateLimitRetries)
            {
                var delay = BackoffDelay(ex, retry);
                Console.WriteLine($"  429 rate limited. Waiting {delay.TotalSeconds:F0}s (retry {retry + 1}/{_rate.MaxRateLimitRetries}).");
                await Task.Delay(delay, ct);
            }
        }
    }

    async Task ThrottleAsync(CancellationToken ct)
    {
        if (_lastCallStartedAt != 0)
        {
            var wait = TimeSpan.FromMilliseconds(_rate.MinIntervalMs) - Stopwatch.GetElapsedTime(_lastCallStartedAt);
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, ct);
        }
        _lastCallStartedAt = Stopwatch.GetTimestamp();
    }

    // Honors Retry-After (seconds) when the server sends it; otherwise exponential: base * 2^retry, capped.
    TimeSpan BackoffDelay(ClientResultException ex, int retry)
    {
        var raw = ex.GetRawResponse();
        if (raw is not null
            && raw.Headers.TryGetValue("Retry-After", out var header)
            && double.TryParse(header, System.Globalization.CultureInfo.InvariantCulture, out var seconds)
            && seconds >= 0)
            return TimeSpan.FromSeconds(Math.Min(seconds + 1, _rate.MaxBackoffSeconds));

        return TimeSpan.FromSeconds(Math.Min(_rate.BaseBackoffSeconds * Math.Pow(2, retry), _rate.MaxBackoffSeconds));
    }

    /// <summary>Returns null if valid, otherwise the reason it is invalid.</summary>
    string? Validate(TriageResult r)
    {
        if (!Enum.IsDefined(r.Category))
            return $"Unknown category: {r.Category}";
        if (r.Priority is { } p && !Enum.IsDefined(p))
            return $"Unknown priority: {p}";
        if (!rubric.IsAllowed(r.Category, r.Priority))
            return $"Combination not allowed: {r.Category} / {r.Priority?.ToString() ?? "none"}";
        if (string.IsNullOrWhiteSpace(r.Title))
            return "Title is empty.";
        if (string.IsNullOrWhiteSpace(r.Summary))
            return "Summary is empty.";
        if (double.IsNaN(r.Confidence) || r.Confidence is < 0 or > 1)
            return $"Confidence out of range: {r.Confidence}";
        return null;
    }
}
