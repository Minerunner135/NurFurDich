using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace NurFurDich;

internal sealed class StudyTools : IAsyncDisposable
{
    private readonly Process server;
    private readonly Workspace workspace;
    private readonly List<(SourceRef Source, string Name, string Excerpt)> sources;
    private int nextId;
    internal int ServerProcessId => server.Id;

    private StudyTools(Process server, Workspace workspace,
        List<(SourceRef Source, string Name, string Excerpt)> sources)
    {
        this.server = server;
        this.workspace = workspace;
        this.sources = sources;
    }

    internal static StudyTools Start(StudyStore store, Workspace workspace,
        List<(SourceRef Source, string Name, string Excerpt)> sources)
    {
        var executable = Environment.ProcessPath ?? throw new IOException("Could not locate the MCP server executable.");
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = StudyMcpServer.Utf8, StandardOutputEncoding = StudyMcpServer.Utf8
        };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "NurFurDich.dll"));
        start.ArgumentList.Add("--mcp-study-sources");
        start.ArgumentList.Add(store.StatePath);
        start.ArgumentList.Add(workspace.Id.ToString("D"));

        // The server only needs local workspace data. Keep inherited API credentials out of its environment.
        foreach (var key in start.Environment.Keys.Where(key =>
            key.Contains("KEY", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("TOKEN", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("SECRET", StringComparison.OrdinalIgnoreCase) ||
            key.Contains("PASSWORD", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(key);

        var process = Process.Start(start) ?? throw new IOException("Could not start the local MCP server.");
        process.BeginErrorReadLine();
        return new StudyTools(process, workspace, sources);
    }

    internal async Task Discover(CancellationToken cancel)
    {
        var initialized = await Request("initialize", new
        {
            protocolVersion = StudyMcpServer.ProtocolVersion, capabilities = new { },
            clientInfo = new { name = "Nur Für Dich tutor", version = "1" }
        }, cancel);
        if (initialized.GetProperty("protocolVersion").GetString() != StudyMcpServer.ProtocolVersion ||
            !initialized.GetProperty("capabilities").TryGetProperty("tools", out _))
            throw new InvalidDataException("The local MCP server does not support the expected tool protocol.");

        await Send(new { jsonrpc = "2.0", method = "notifications/initialized" }, cancel);
        var listed = await Request("tools/list", new { }, cancel);
        var tool = listed.GetProperty("tools").EnumerateArray().Single(entry =>
            entry.GetProperty("name").GetString() == StudyMcpServer.Search);
        if (!tool.GetProperty("inputSchema").GetProperty("properties").TryGetProperty("query", out _))
            throw new InvalidDataException("The local PDF search tool is missing its query parameter.");
    }

    internal async Task<string> Call(string name, string arguments, CancellationToken cancel)
    {
        if (name != StudyMcpServer.Search || arguments.Length > 1200)
            return "The study tool request is invalid.";

        JsonDocument parsed;
        try { parsed = JsonDocument.Parse(arguments); }
        catch (JsonException) { return "The study tool arguments were not valid JSON."; }

        using (parsed)
        {
            var result = await Request("tools/call", new { name, arguments = parsed.RootElement }, cancel);
            if (result.TryGetProperty("isError", out var error) && error.GetBoolean())
                return result.GetProperty("content")[0].GetProperty("text").GetString()!;

            var snippets = new List<object>();
            foreach (var match in result.GetProperty("structuredContent").GetProperty("matches").EnumerateArray().Take(4))
            {
                var reference = new SourceRef(match.GetProperty("materialId").GetGuid(), match.GetProperty("page").GetInt32());
                var material = workspace.Materials.FirstOrDefault(item => item.Id == reference.MaterialId);
                if (material is null || reference.Page < 1 || reference.Page > material.Pages.Count)
                    throw new InvalidDataException("The MCP server returned a page outside the active workspace.");
                var excerpt = match.GetProperty("excerpt").GetString() ?? "";
                if (!material.IsPdf || string.IsNullOrWhiteSpace(excerpt) ||
                    !material.Pages[reference.Page-1].Contains(excerpt, StringComparison.Ordinal))
                    throw new InvalidDataException("The excerpt does not match the active PDF.");
                var index = sources.FindIndex(entry => entry.Source == reference && entry.Excerpt == excerpt);
                if (index < 0)
                {
                    index = sources.Count;
                    sources.Add((reference, material.Name, excerpt));
                }
                snippets.Add(new { number = index + 1, page = reference.Page, excerpt });
            }
            return JsonSerializer.Serialize(snippets);
        }
    }

    private async Task<JsonElement> Request(string method, object arguments, CancellationToken cancel)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var id = ++nextId;
        try
        {
            await Send(new { jsonrpc = "2.0", id, method, @params = arguments }, timeout.Token);
            var line = await server.StandardOutput.ReadLineAsync(timeout.Token)
                ?? throw new IOException("The MCP server closed the connection.");
            using var document = JsonDocument.Parse(line);
            var reply = document.RootElement;
            if (reply.GetProperty("jsonrpc").GetString() != "2.0" || reply.GetProperty("id").GetInt32() != id)
                throw new InvalidDataException("The MCP response did not match the request.");
            if (reply.TryGetProperty("error", out var error))
                throw new IOException(error.GetProperty("message").GetString());
            return reply.GetProperty("result").Clone();
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            throw new IOException("The MCP server did not respond in time.");
        }
    }

    private async Task Send(object message, CancellationToken cancel)
    {
        await server.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), cancel);
        await server.StandardInput.FlushAsync(cancel);
    }

    public async ValueTask DisposeAsync()
    {
        using (server)
        {
            try { server.StandardInput.Close(); }
            catch (IOException) { }
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            try { await server.WaitForExitAsync(deadline.Token); }
            catch (OperationCanceledException)
            {
                try { server.Kill(); }
                catch (InvalidOperationException) { }
                await server.WaitForExitAsync();
            }
        }
    }
}

internal static class StudyMcpServer
{
    internal const string ProtocolVersion = "2025-11-25";
    internal const string Search = "search_study_sources";
    internal static readonly Encoding Utf8 = new UTF8Encoding(false);

    // The bundled stdio server and the model share one tool contract. Start the
    // server only if the model needs an additional search after the local pass.
    private const string Description = "Search the active workspace's PDFs if the supplied excerpts are insufficient.";
    private static readonly object QuerySchema = new
    {
        type = "object", additionalProperties = false, required = new[] { "query" },
        properties = new { query = new { type = "string", description = "Specific terms including acronyms. Use 'overview' only for a general summary." } }
    };
    internal static readonly object Function = new
    {
        type = "function", name = Search, description = Description, parameters = QuerySchema, strict = true
    };

    internal static async Task Run(string statePath, Guid workspaceId)
    {
        using var input = new StreamReader(Console.OpenStandardInput(), Utf8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), Utf8) { AutoFlush = true, NewLine = "\n" };
        var data = JsonSerializer.Deserialize<StudyData>(await File.ReadAllTextAsync(statePath));
        var workspace = data?.Workspaces.SingleOrDefault(item => item.Id == workspaceId)
            ?? throw new InvalidDataException("The active workspace is unavailable on disk.");
        workspace.Materials.RemoveAll(m => !m.IsPdf);
        bool initialized = false, ready = false;

        while (await input.ReadLineAsync() is { } line)
        {
            JsonElement? id = null;
            try
            {
                using var parsed = JsonDocument.Parse(line);
                var request = parsed.RootElement;
                if (request.ValueKind != JsonValueKind.Object)
                {
                    await Error(id, -32600, "Invalid JSON-RPC request.");
                    continue;
                }
                if (request.TryGetProperty("id", out var value)) id = value.Clone();
                if (!request.TryGetProperty("jsonrpc", out var version) || version.ToString() != "2.0" ||
                    !request.TryGetProperty("method", out var operation) || operation.ValueKind != JsonValueKind.String)
                {
                    await Error(id, -32600, "Invalid JSON-RPC request.");
                    continue;
                }

                var method = operation.GetString();
                if (id is null)
                {
                    if (initialized && method == "notifications/initialized") ready = true;
                    continue;
                }

                object result;
                switch (method)
                {
                    case "initialize" when !initialized:
                        result = new
                        {
                            protocolVersion = ProtocolVersion, capabilities = new { tools = new { } },
                            serverInfo = new { name = "Study sources", version = "1" }
                        };
                        initialized = true;
                        break;
                    case "ping":
                        result = new { };
                        break;
                    case "tools/list" when ready:
                        result = new { tools = new[] { new { name = Search, description = Description, inputSchema = QuerySchema } } };
                        break;
                    case "tools/call" when ready:
                        result = CallTool(workspace, request.GetProperty("params"));
                        break;
                    default:
                        await Error(id, -32601, "MCP method is unavailable.");
                        continue;
                }
                await output.WriteLineAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id, result }));
            }
            catch (JsonException) { await Error(id, -32700, "Invalid JSON."); }
            catch (KeyNotFoundException) { await Error(id, -32602, "Missing MCP parameters."); }
            catch (InvalidOperationException) { await Error(id, -32602, "Invalid MCP parameters."); }
        }

        Task Error(JsonElement? id, int code, string message) =>
            output.WriteLineAsync(JsonSerializer.Serialize(new { jsonrpc = "2.0", id, error = new { code, message } }));
    }

    private static object CallTool(Workspace workspace, JsonElement parameters)
    {
        if (parameters.GetProperty("name").GetString() != Search ||
            !parameters.TryGetProperty("arguments", out var arguments) ||
            arguments.ValueKind != JsonValueKind.Object ||
            !arguments.TryGetProperty("query", out var query) || query.ValueKind != JsonValueKind.String ||
            query.GetString()?.Trim() is not { Length: > 0 and <= 200 } term)
            return new { content = new[] { new { type = "text", text = "Use the workspace search tool with a phrase of up to 200 characters." } }, isError = true };

        var matches = Documents.FindSources(workspace, term)
            .Select(match => new { materialId = match.Source.MaterialId, page = match.Source.Page, excerpt = match.Excerpt })
            .ToArray();
        var structuredContent = new { matches };
        return new { content = new[] { new { type = "text", text = JsonSerializer.Serialize(structuredContent) } }, structuredContent };
    }
}
