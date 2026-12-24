using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using SupportTriage.Poc;

// Config: appsettings.json < user-secrets < environment variables.
var config = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: false)
    .AddUserSecrets(Assembly.GetExecutingAssembly())
    .AddEnvironmentVariables()
    .Build();

int IntSetting(string key, int fallback) => int.TryParse(config[key], out var v) ? v : fallback;

var limit = IntSetting("Run:Limit", 5);
var rateLimit = new RateLimitOptions(
    IntSetting("Run:MinIntervalMs", 5000),
    IntSetting("Run:MaxRateLimitRetries", 5),
    IntSetting("Run:BaseBackoffSeconds", 2),
    IntSetting("Run:MaxBackoffSeconds", 60));

var json = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, WriteIndented = true };

// Only id, subject and body are read from the golden set. `expected`, `rationale` and `tags` are never loaded.
var goldenPath = Path.Combine(AppContext.BaseDirectory, "golden-set.json");
var golden = JsonSerializer.Deserialize<GoldenFile>(File.ReadAllText(goldenPath), json)
    ?? throw new InvalidOperationException("golden-set.json is empty.");
var emails = golden.Emails.Take(limit).ToList();

var rubric = Rubric.Load();

// Dry run: print exactly what would be sent for the first email, then stop. No model call, no tokens.
if (config["Run:DryRun"] is "true" or "True")
{
    var first = emails[0];
    var dryMessages = Prompts.BuildMessages(Prompts.BuildSystemPrompt(rubric), first.Subject, first.Body);
    foreach (var m in dryMessages)
        Console.WriteLine($"===== {m.Role} =====\n{m.Text}\n");
    Console.WriteLine("Dry run: nothing was sent.");
    return;
}

// Resolve the results folder before any model call, so a bad setting fails before tokens are spent.
var repoRoot = FindRepoRoot();
var configuredDir = config["Run:ResultsDir"];
if (string.IsNullOrWhiteSpace(configuredDir) && repoRoot is null)
    throw new InvalidOperationException("Cannot find SupportTriage.slnx above the app folder. Set Run:ResultsDir.");
var resultsDir = string.IsNullOrWhiteSpace(configuredDir)
    ? Path.Combine(repoRoot!, "results")
    : Path.GetFullPath(configuredDir, repoRoot ?? AppContext.BaseDirectory);
Directory.CreateDirectory(resultsDir);

using var client = ChatClientFactory.Create(config);
var triager = new Triager(client, rubric, rateLimit);

Console.WriteLine($"Model: {config["Llm:Model"]} ({config["Llm:Provider"]}). Running {emails.Count} of {golden.Emails.Count} emails.");

var rows = new List<ResultRow>();
foreach (var email in emails)
{
    ResultRow row;
    try
    {
        row = await triager.TriageAsync(email.Id, email.Subject, email.Body);
    }
    catch (Exception ex)
    {
        // Anything not handled inside Triager (auth error, network, 429 retries exhausted): record it and carry on.
        row = new ResultRow(email.Id, null, 0, 0, 0, 0, $"{ex.GetType().Name}: {ex.Message}");
    }

    rows.Add(row);
    var outcome = row.Result is { } r ? $"{r.Category}/{r.Priority?.ToString() ?? "-"} ({r.Confidence:0.00})" : $"FAILED: {row.Error}";
    Console.WriteLine($"{row.Id}: {outcome} | {row.InputTokens}+{row.OutputTokens} tokens | {row.LatencyMs} ms | attempts {row.Attempts}");
}

var output = new ResultsFile(
    config["Llm:Provider"] ?? "",
    config["Llm:Model"] ?? "",
    rubric.RubricVersion,
    DateTimeOffset.UtcNow,
    rows);
var resultsPath = Path.Combine(resultsDir, $"results-{DateTime.Now:yyyyMMdd-HHmmss}.json");
File.WriteAllText(resultsPath, JsonSerializer.Serialize(output, json));

var ok = rows.Count(r => r.Result is not null);
Console.WriteLine();
Console.WriteLine($"Ran {rows.Count}: {ok} ok, {rows.Count - ok} failed.");
Console.WriteLine($"Tokens: {rows.Sum(r => r.InputTokens)} in, {rows.Sum(r => r.OutputTokens)} out. Avg latency: {(rows.Count == 0 ? 0 : (long)rows.Average(r => r.LatencyMs))} ms.");
Console.WriteLine($"Results: {resultsPath}");

// Walks up from the app folder to the folder holding SupportTriage.slnx. Null if not found.
static string? FindRepoRoot()
{
    for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        if (File.Exists(Path.Combine(dir.FullName, "SupportTriage.slnx")))
            return dir.FullName;
    return null;
}

record GoldenEmail(string Id, string Subject, string Body);
record GoldenFile(List<GoldenEmail> Emails);
record ResultsFile(string Provider, string Model, string RubricVersion, DateTimeOffset RanAtUtc, List<ResultRow> Rows);
