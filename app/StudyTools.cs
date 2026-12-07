using System.IO;
using System.Text.Json;

namespace JustForYou;

// The transport is in-process. The model only receives a function description and its selected results.
internal sealed class StudyTools(Workspace workspace, StudyGoal? goal,
    List<(SourceRef Source, string Name, string Excerpt)> sources)
{
    private const string Search = "search_study_sources";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private int nextId;

    internal object Discover()
    {
        var initialized = Request("initialize", new
        {
            protocolVersion = "2025-11-25", capabilities = new { },
            clientInfo = new { name = "Nur Fur Dich tutor", version = "1" }
        });
        if (initialized.GetProperty("protocolVersion").GetString() != "2025-11-25")
            throw new InvalidDataException("Unsupported study tool protocol.");
        Dispatch(JsonSerializer.SerializeToElement(new { jsonrpc = "2.0", method = "notifications/initialized" }, Json));
        var tool = Request("tools/list", new { }).GetProperty("tools")[0];
        return new
        {
            type = "function", name = tool.GetProperty("name"), description = tool.GetProperty("description"),
            parameters = tool.GetProperty("inputSchema"), strict = true
        };
    }

    internal string Call(string name, string arguments)
    {
        if (name != Search || arguments.Length > 1200)
            return "The study tool request is invalid.";
        try
        {
            using var parsed = JsonDocument.Parse(arguments);
            var result = Request("tools/call", new { name, arguments = parsed.RootElement });
            return result.GetProperty("content")[0].GetProperty("text").GetString()!;
        }
        catch (JsonException)
        {
            return "The study tool arguments were not valid JSON.";
        }
    }

    private JsonElement Request(string method, object arguments)
    {
        var id = ++nextId;
        var request = JsonSerializer.SerializeToElement(new { jsonrpc = "2.0", id, method, @params = arguments }, Json);
        var response = Dispatch(request);
        if (response.GetProperty("id").GetInt32() != id)
            throw new InvalidDataException("Study tool response ID did not match the request.");
        return response.GetProperty("result");
    }

    private JsonElement Dispatch(JsonElement request)
    {
        var method = request.GetProperty("method").GetString();
        if (method == "notifications/initialized")
            return default;
        object result = method switch
        {
            "initialize" => new
            {
                protocolVersion = "2025-11-25", capabilities = new { tools = new { } },
                serverInfo = new { name = "Study sources", version = "1" }
            },
            "tools/list" => new
            {
                tools = new[] { new
                {
                    name = Search,
                    description = "Look up numbered PDF excerpts in the active study workspace.",
                    inputSchema = new
                    {
                        type = "object", additionalProperties = false, required = new[] { "query" },
                        properties = new { query = new { type = "string", description = "A short topic or search phrase." } }
                    }
                } }
            },
            "tools/call" => SearchSources(request.GetProperty("params")),
            _ => throw new InvalidDataException("Unknown study tool method.")
        };
        return JsonSerializer.SerializeToElement(new { jsonrpc = "2.0", id = request.GetProperty("id"), result }, Json);
    }

    private object SearchSources(JsonElement parameters)
    {
        var arguments = parameters.GetProperty("arguments");
        if (arguments.ValueKind != JsonValueKind.Object || !arguments.TryGetProperty("query", out var query) ||
            query.ValueKind != JsonValueKind.String || query.GetString()?.Trim() is not { Length: > 0 and <= 200 } term)
            return Result("Provide a search phrase of up to 200 characters.", isError: true);

        var matches = Documents.FindSources(workspace, term, goal);
        var snippets = matches.Select(match =>
        {
            var index = sources.FindIndex(entry => entry.Source == match.Source);
            if (index < 0)
            {
                index = sources.Count;
                sources.Add(match);
            }
            return new { number = index + 1, page = match.Source.Page, excerpt = match.Excerpt };
        }).ToArray();
        return Result(JsonSerializer.Serialize(snippets, Json), isError: false);
    }

    private static object Result(string text, bool isError) => new { content = new[] { new { type = "text", text } }, isError };
}
