using System.Text.Json;

namespace SupportTriage.Poc;

public record CategoryDef(string Name, string Definition, string Example);

public record PriorityDef(string Name, string Label, string Definition, string Example);

public record WorkedExample(string Email, string Category, string Priority, string Why);

public record Rubric(
    string RubricVersion,
    string Product,
    List<CategoryDef> Categories,
    string PriorityGuidance,
    string ManyUsersDefinition,
    List<PriorityDef> Priorities,
    Dictionary<string, string[]> AllowedCombinations,
    Dictionary<string, string> CombinationNotes,
    List<string> Rules,
    List<WorkedExample> WorkedExamples)
{
    static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static Rubric Load(string? path = null)
    {
        path ??= Path.Combine(AppContext.BaseDirectory, "triage-rubric.json");
        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize<Rubric>(stream, Options)
            ?? throw new InvalidOperationException($"Rubric file is empty: {path}");
    }

    /// <summary>True if the category/priority pair is allowed by the rubric table. NotActionable requires a null priority.</summary>
    public bool IsAllowed(Category category, Priority? priority)
    {
        if (!AllowedCombinations.TryGetValue(category.ToString(), out var allowed))
            return false;
        if (priority is null)
            return allowed.Length == 0;
        return allowed.Contains(priority.Value.ToString());
    }
}
