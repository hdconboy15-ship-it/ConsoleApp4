using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

const string defaultModel = "llama3.2:3b";
const string systemPrompt = "You are a helpful, honest AI assistant. Answer clearly and say when you are unsure.";

var model = args.FirstOrDefault()
    ?? Environment.GetEnvironmentVariable("OLLAMA_MODEL")
    ?? defaultModel;

var host = Environment.GetEnvironmentVariable("OLLAMA_HOST")?.TrimEnd('/')
    ?? "http://localhost:11434";

var endpoint = $"{host}/api/chat";
using var http = new HttpClient
{
    Timeout = Timeout.InfiniteTimeSpan
};

var conversation = new List<ChatMessage>
{
    new("system", systemPrompt)
};

Console.Title = "Local AI";
Console.WriteLine("Local AI Console");
Console.WriteLine($"Model: {model}");
Console.WriteLine("Ollama: " + host);
Console.WriteLine("No API key is used. Type /clear or /exit.");

while (true)
{
    Console.Write("\nYou: ");
    var input = Console.ReadLine()?.Trim();

    if (input is null || input.Equals("/exit", StringComparison.OrdinalIgnoreCase))
    {
        break;
    }

    if (input.Equals("/clear", StringComparison.OrdinalIgnoreCase))
    {
        conversation.Clear();
        conversation.Add(new ChatMessage("system", systemPrompt));
        Console.WriteLine("Conversation cleared.");
        continue;
    }

    if (input.Length == 0)
    {
        continue;
    }

    conversation.Add(new ChatMessage("user", input));
    Console.Write("AI: ");

    try
    {
        var reply = await StreamReplyAsync(http, endpoint, model, conversation);
        conversation.Add(new ChatMessage("assistant", reply));

        if (conversation.Count > 21)
        {
            var system = conversation[0];
            conversation.RemoveRange(1, conversation.Count - 21);
            conversation.Insert(0, system);
        }

        Console.WriteLine();
    }
    catch (HttpRequestException exception)
    {
        conversation.RemoveAt(conversation.Count - 1);
        Console.WriteLine();
        Console.Error.WriteLine($"Could not reach Ollama at {host}: {exception.Message}");
        Console.Error.WriteLine("Start Ollama with: ollama serve");
        Console.Error.WriteLine("Download the model with: ollama pull " + model);
    }
    catch (JsonException exception)
    {
        conversation.RemoveAt(conversation.Count - 1);
        Console.WriteLine();
        Console.Error.WriteLine("Invalid Ollama response: " + exception.Message);
    }
}

static async Task<string> StreamReplyAsync(
    HttpClient http,
    string endpoint,
    string model,
    List<ChatMessage> conversation)
{
    using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
    {
        Content = JsonContent.Create(new ChatRequest(model, conversation, true))
    };

    using var response = await http.SendAsync(
        request,
        HttpCompletionOption.ResponseHeadersRead);

    if (!response.IsSuccessStatusCode)
    {
        var error = await response.Content.ReadAsStringAsync();
        throw new HttpRequestException(
            $"Ollama returned {(int)response.StatusCode} ({response.ReasonPhrase}). {error}");
    }

    await using var stream = await response.Content.ReadAsStreamAsync();
    using var reader = new StreamReader(stream);
    var reply = new System.Text.StringBuilder();

    while (await reader.ReadLineAsync() is { } line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            continue;
        }

        var chunk = JsonSerializer.Deserialize<ChatChunk>(line);

        if (!string.IsNullOrEmpty(chunk?.Error))
        {
            throw new HttpRequestException(chunk.Error);
        }

        var text = chunk?.Message?.Content;
        if (!string.IsNullOrEmpty(text))
        {
            Console.Write(text);
            reply.Append(text);
        }
    }

    return reply.ToString();
}

sealed record ChatMessage(
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("content")] string Content);

sealed record ChatRequest(
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("messages")] List<ChatMessage> Messages,
    [property: JsonPropertyName("stream")] bool Stream);

sealed record ChatChunk(
    [property: JsonPropertyName("message")] ChatChunkMessage? Message,
    [property: JsonPropertyName("error")] string? Error);

sealed record ChatChunkMessage(
    [property: JsonPropertyName("content")] string? Content);
