using System.ClientModel;
using System.ClientModel.Primitives;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using OpenAI;

namespace SupportTriage.Poc;

public static class ChatClientFactory
{
    /// <summary>
    /// Builds an IChatClient from configuration: Llm:Provider, Llm:Endpoint, Llm:ApiKey, Llm:Model.
    /// Groq and Microsoft Foundry both expose OpenAI-compatible endpoints, so switching is a config change.
    /// </summary>
    public static IChatClient Create(IConfiguration config)
    {
        var provider = Required(config, "Llm:Provider");
        var endpoint = Required(config, "Llm:Endpoint");
        var apiKey = Required(config, "Llm:ApiKey");
        var model = Required(config, "Llm:Model");

        if (provider is not ("Groq" or "Foundry"))
            throw new InvalidOperationException($"Unknown Llm:Provider '{provider}'. Expected Groq or Foundry.");

        // SDK retries are off: Triager owns 429 backoff, so retries stay visible and honor Retry-After once.
        var options = new OpenAIClientOptions { Endpoint = new Uri(endpoint), RetryPolicy = new ClientRetryPolicy(0) };
        var client = new OpenAIClient(new ApiKeyCredential(apiKey), options);
        return client.GetChatClient(model).AsIChatClient();
    }

    static string Required(IConfiguration config, string key) =>
        config[key] is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException(
                $"Missing config '{key}'. Set it in appsettings.json or, for secrets, with: dotnet user-secrets set \"{key}\" \"...\"");
}
