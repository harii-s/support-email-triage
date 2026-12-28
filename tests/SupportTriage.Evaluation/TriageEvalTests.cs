using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.AI.Evaluation;
using Microsoft.Extensions.AI.Evaluation.Reporting.Storage;
using Microsoft.Extensions.Configuration;
using SupportTriage.Poc;

namespace SupportTriage.Evaluation;

[TestClass]
public class TriageEvalTests
{
    // USD per 1M tokens.
    const double InputPricePerM = 0.33, OutputPricePerM = 0.71;
    // Gates.
    const double MinCategory = 0.85, MinPriority = 0.70, MinP0Recall = 0.95, MinValid = 1.0;

    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true, WriteIndented = true };

    [TestMethod]
    public async Task Golden_set_meets_gates()
    {
        var config = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .AddUserSecrets(Assembly.GetExecutingAssembly())
            .AddEnvironmentVariables()
            .Build();
        var live = bool.TryParse(config["Eval:Live"], out var l) && l;
        var root = FindRepoRoot();

        // Answer key. Only the evaluators and the scoring below read `expected`; the model only sees subject and body.
        var golden = JsonSerializer.Deserialize<GoldenFile>(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "golden-set.json")), Json)!.Emails;

        string mode, model, source;
        List<ResultRow> rows;
        if (live)
        {
            model = config["Llm:Model"] ?? "";
            (rows, source) = await RunLiveAsync(config, root, golden);
            mode = "live (response cache on)";
        }
        else
        {
            var file = config["Eval:ResultsFile"] is { Length: > 0 } f
                ? Path.Combine(root, "results", f)
                : Directory.GetFiles(Path.Combine(root, "results"), "results-*.json").Order().Last();
            var results = JsonSerializer.Deserialize<ResultsFile>(File.ReadAllText(file), Json)!;
            (rows, model, source, mode) = (results.Rows, results.Model, Path.GetFileName(file), "offline (no model calls)");
        }

        // Join rows to golden by id. A missing row or a null Result is scored as wrong.
        var byId = rows.ToDictionary(r => r.Id);
        IEvaluator[] evaluators = [new CategoryMatchEvaluator(), new PriorityMatchEvaluator()];
        int catHits = 0, priHits = 0, p0Total = 0, p0Hits = 0, falseP0 = 0, valid = 0;
        var misses = new List<string>();

        foreach (var email in golden)
        {
            byId.TryGetValue(email.Id, out var row);
            var result = row?.Result;
            if (result is not null) valid++;

            var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, result is null ? "" : JsonSerializer.Serialize(result)));
            var context = new ExpectedLabels(email.Expected.Category, email.Expected.Priority);
            var scores = new List<double>();
            foreach (var evaluator in evaluators)
            {
                var eval = await evaluator.EvaluateAsync([new ChatMessage(ChatRole.User, email.Subject)], response, null, [context]);
                scores.Add(eval.Metrics.Values.OfType<NumericMetric>().Single().Value ?? 0);
            }
            var (catOk, priOk) = (scores[0] == 1, scores[1] == 1);
            if (catOk) catHits++;
            if (priOk) priHits++;

            var actualPriority = result?.Priority?.ToString();
            if (email.Expected.Priority == "P0") { p0Total++; if (actualPriority == "P0") p0Hits++; }
            else if (actualPriority == "P0") falseP0++;

            if (!catOk || !priOk)
                misses.Add($"{email.Id}: expected {email.Expected.Category}/{email.Expected.Priority ?? "-"}, got " +
                           (result is null ? $"NONE ({row?.Error ?? "no row"})" : $"{result.Category}/{actualPriority ?? "-"}"));
        }

        var n = golden.Count;
        double category = (double)catHits / n, priority = (double)priHits / n, validRate = (double)valid / n;
        double p0Recall = p0Total == 0 ? 1 : (double)p0Hits / p0Total;
        var avgLatency = rows.Count == 0 ? 0 : rows.Average(r => r.LatencyMs);
        var cost = (rows.Sum(r => (double)r.InputTokens) * InputPricePerM + rows.Sum(r => (double)r.OutputTokens) * OutputPricePerM) / 1_000_000 / n;

        Log($"""
            Mode: {mode}   Source: {source}
            Model: {model}
            Category match: {category:P1} ({catHits}/{n})  gate >= {MinCategory:P0}
            Priority match: {priority:P1} ({priHits}/{n})  gate >= {MinPriority:P0}
            P0 recall:      {p0Recall:P1} ({p0Hits}/{p0Total})  gate >= {MinP0Recall:P0}
            Valid output:   {validRate:P1} ({valid}/{n})  gate = {MinValid:P0}
            False P0s: {falseP0}
            Avg latency: {avgLatency:F0} ms
            Cost per email: ${cost:F5}
            Misses ({misses.Count}):
            """ + string.Concat(misses.Select(m => "\n  " + m)));

        // Breakpoint here: every number is computed, nothing has failed yet.
        var failed = new List<string>();
        if (category < MinCategory) failed.Add($"category {category:P1} < {MinCategory:P0}");
        if (priority < MinPriority) failed.Add($"priority {priority:P1} < {MinPriority:P0}");
        if (p0Recall < MinP0Recall) failed.Add($"P0 recall {p0Recall:P1} < {MinP0Recall:P0}");
        if (validRate < MinValid) failed.Add($"valid output {validRate:P1} < {MinValid:P0}");
        Assert.IsEmpty(failed, "Gates failed: " + string.Join("; ", failed));
    }

    // Runs the POC's Triager against the real model through the Evaluation library's response cache,
    // then saves a normal results file so the run can be rescored offline later.
    static async Task<(List<ResultRow> Rows, string Source)> RunLiveAsync(IConfiguration config, string root, List<GoldenEmail> golden)
    {
        var rubric = Rubric.Load(Path.Combine(AppContext.BaseDirectory, "triage-rubric.json"));
        using var inner = ChatClientFactory.Create(config);
        var reporting = DiskBasedReportingConfiguration.Create(
            Path.Combine(root, ".eval-cache"), [new CategoryMatchEvaluator(), new PriorityMatchEvaluator()],
            new ChatConfiguration(inner), enableResponseCaching: true);
        await using var scenario = await reporting.CreateScenarioRunAsync("triage-golden-set");

        // The cache key includes the full request, so a changed prompt or rubric is a cache miss and calls the model.
        var interval = int.TryParse(config["Eval:MinIntervalMs"], out var ms) ? ms : 5000;
        var triager = new Triager(scenario.ChatConfiguration!.ChatClient, rubric, new RateLimitOptions(MinIntervalMs: interval));

        var rows = new List<ResultRow>();
        foreach (var email in golden)
        {
            try { rows.Add(await triager.TriageAsync(email.Id, email.Subject, email.Body)); }
            catch (Exception ex) { rows.Add(new ResultRow(email.Id, null, 0, 0, 0, 0, $"{ex.GetType().Name}: {ex.Message}")); }
        }

        var path = Path.Combine(root, "results", $"results-{DateTime.Now:yyyyMMdd-HHmmss}.json");
        var file = new ResultsFile(config["Llm:Provider"] ?? "", config["Llm:Model"] ?? "", rubric.RubricVersion, DateTimeOffset.UtcNow, rows);
        File.WriteAllText(path, JsonSerializer.Serialize(file, Json));
        return (rows, Path.GetFileName(path));
    }

    static void Log(string text)
    {
        Console.WriteLine(text);
    }

    static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "SupportTriage.slnx")))
                return dir.FullName;
        throw new InvalidOperationException("Cannot find SupportTriage.slnx above the test folder.");
    }

    record ExpectedFile(string Category, string? Priority);
    record GoldenEmail(string Id, string Subject, string Body, ExpectedFile Expected);
    record GoldenFile(List<GoldenEmail> Emails);
    record ResultsFile(string Provider, string Model, string RubricVersion, DateTimeOffset RanAtUtc, List<ResultRow> Rows);
}
