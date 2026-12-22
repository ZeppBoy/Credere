using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Credere.Api.Auth;

namespace Credere.Integration.Tests.Api.Workflow;

/// <summary>Sends JSON to the API and reads JSON back, with the headers of docs/api.md (Conventions).</summary>
internal sealed class WorkflowClient(HttpClient http)
{
    /// <summary>Every scope: the demo banker.</summary>
    internal static IReadOnlyList<string> Banker => CredereScopes.All;

    /// <summary>The three read scopes: the demo viewer.</summary>
    internal static IReadOnlyList<string> Viewer => CredereScopes.Reads;

    internal async Task<HttpResponseMessage> GetAsync(string path, Guid? correlationId = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        AddCorrelation(request, correlationId);
        return await http.SendAsync(request).ConfigureAwait(false);
    }

    /// <summary>Sends a GET with a header exactly as given, so a test can send a malformed value.</summary>
    internal async Task<HttpResponseMessage> GetRawHeaderAsync(string path, string name, string value)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.TryAddWithoutValidation(name, value);
        return await http.SendAsync(request).ConfigureAwait(false);
    }

    internal Task<HttpResponseMessage> PostAsync(string path, object? body, Guid? key = null, Guid? correlationId = null) =>
        PostRawAsync(path, body is null ? null : JsonSerializer.Serialize(body), key ?? Guid.NewGuid(), correlationId);

    /// <summary>Posts the text as it is, so a test can send malformed JSON; the key is omitted when it is <see langword="null"/>.</summary>
    internal async Task<HttpResponseMessage> PostRawAsync(string path, string? json, Guid? key, Guid? correlationId = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key.Value.ToString("D"));
        }

        AddCorrelation(request, correlationId);
        return await http.SendAsync(request).ConfigureAwait(false);
    }

    internal static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    internal static async Task<T> ReadAsync<T>(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>().ConfigureAwait(false))!;

    private static void AddCorrelation(HttpRequestMessage request, Guid? correlationId)
    {
        if (correlationId is not null)
        {
            request.Headers.Add("X-Correlation-Id", correlationId.Value.ToString("D"));
        }
    }
}
