using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Windows.Security.Cryptography;
using Windows.Security.Cryptography.DataProtection;

namespace NurFurDich;

internal sealed record ChatGptModel(string Slug, string Name)
{
    public override string ToString() => Name;
}

internal sealed class ChatGptSignIn
{
    private const string Issuer = "https://auth.openai.com";
    private const string Resource = "https://api.openai.com/v1";
    private const string Register = "dynamic_agent_client";
    private const string Callback = "/auth/callback";
    private const string Scope = "openid profile email offline_access resource.invoke chatgpt.tokens.use.direct";
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(25)
    };
    private readonly SemaphoreSlim gate = new(1);
    private readonly string path;

    private sealed record Session(string HostId, string? ClientId = null, string? Subject = null,
        string? Email = null, string? IdToken = null, string? Access = null, string? Refresh = null,
        string? Scopes = null, DateTimeOffset Expires = default);

    public ChatGptSignIn(string? path = null)
    {
        this.path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NurFurDich", "ChatGptSignIn.dat");
    }

    public async Task<string?> Account() => (await Read()) is { Refresh: not null } session
        ? session.Email ?? "ChatGPT account" : null;

    public async Task Connect(CancellationToken cancel)
    {
        await gate.WaitAsync(cancel);
        try
        {
            var saved = await Read();
            if (saved is null)
            {
                saved = new Session($"urn:uuid:{Guid.NewGuid()}");
                await Save(saved);
            }

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            deadline.CancelAfter(TimeSpan.FromMinutes(5));
            var verifier = Encode(RandomNumberGenerator.GetBytes(32));
            var state = Encode(RandomNumberGenerator.GetBytes(32));
            var nonce = Encode(RandomNumberGenerator.GetBytes(32));
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var authority = $"127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";
            var redirect = $"http://{authority}{Callback}";
            var query = new Dictionary<string, string>
            {
                ["client_id"] = saved.ClientId ?? Register,
                ["ext_agent_host_id"] = saved.HostId,
                ["response_type"] = "code",
                ["redirect_uri"] = redirect,
                ["scope"] = Scope,
                ["resource"] = Resource,
                ["state"] = state,
                ["nonce"] = nonce,
                ["code_challenge_method"] = "S256",
                ["code_challenge"] = Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)))
            };
            if (saved.ClientId is null) query["agent_name_hint"] = "Nur Für Dich";
            if (saved.Email is not null) query["login_hint"] = saved.Email;
            if (saved.IdToken is not null) query["id_token_hint"] = saved.IdToken;
            var authorize = Issuer + "/api/accounts/authorize?" + string.Join("&",
                query.Select(pair => $"{pair.Key}={Uri.EscapeDataString(pair.Value)}"));
            try { Process.Start(new ProcessStartInfo(authorize) { UseShellExecute = true }); }
            catch (Win32Exception) { throw new InvalidOperationException("Windows could not open your browser."); }
            var result = await Receive(listener, authority, state, deadline.Token);
            listener.Stop();
            var issued = result["client_id"] ?? saved.ClientId;
            if (string.IsNullOrWhiteSpace(issued) || issued == Register ||
                (saved.ClientId is not null && issued != saved.ClientId))
                throw new InvalidOperationException("ChatGPT returned an unexpected app registration.");

            var token = await Exchange(issued, new()
            {
                ["grant_type"] = "authorization_code",
                ["code"] = result["code"]!,
                ["code_verifier"] = verifier,
                ["redirect_uri"] = redirect
            }, cancel);
            var id = Value(token, "id_token") ?? throw new InvalidDataException("OpenAI did not return an ID token.");
            var claims = await VerifyIdentity(id, issued, nonce, cancel);
            var subject = Value(claims, "sub");
            if (string.IsNullOrWhiteSpace(subject) || (saved.Subject is not null && saved.Subject != subject))
                throw new InvalidDataException("The ChatGPT account did not match the saved registration.");
            await Save(Update(saved with
            {
                ClientId = issued, Subject = subject, Email = Value(claims, "email"), IdToken = id
            }, token, refreshing: false));
        }
        finally { gate.Release(); }
    }

    public async Task<bool> Disconnect(CancellationToken cancel)
    {
        await gate.WaitAsync(cancel);
        try
        {
            var saved = await Read();
            if (saved is null) return true;
            var revoked = saved.Refresh is null;
            try
            {
                if (saved.Refresh is not null)
                {
                    var discovery = await GetFromJson(Http, Issuer + "/.well-known/openid-configuration", cancel);
                    var endpoint = Value(discovery, "revocation_endpoint");
                    if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var url) ||
                        url.GetLeftPart(UriPartial.Authority) != Issuer || url.UserInfo.Length > 0)
                        throw new InvalidDataException("OpenAI did not provide a trusted sign-out endpoint.");
                    using var form = new FormUrlEncodedContent(new Dictionary<string, string>
                    {
                        ["token"] = saved.Refresh, ["token_type_hint"] = "refresh_token", ["client_id"] = saved.ClientId!
                    });
                    using var response = await Http.PostAsync(url, form, cancel);
                    revoked = response.StatusCode == HttpStatusCode.OK;
                }
            }
            catch (Exception error) when (error is HttpRequestException or OperationCanceledException or InvalidDataException or JsonException) { }
            await Save(saved with { IdToken = null, Access = null, Refresh = null, Scopes = null, Expires = default });
            return revoked;
        }
        finally { gate.Release(); }
    }

    public async Task<string> Token(CancellationToken cancel)
    {
        await gate.WaitAsync(cancel);
        try
        {
            var saved = await Read();
            if (saved is not { ClientId: not null, Refresh: not null, Access: not null })
                throw new InvalidOperationException("Use Continue with ChatGPT in Settings first.");
            CheckScopes(saved.Scopes);
            if (saved.Expires > DateTimeOffset.UtcNow.AddMinutes(2)) return saved.Access;

            var token = await Exchange(saved.ClientId, new()
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = saved.Refresh
            }, cancel);
            var updated = Update(saved, token, refreshing: true);
            await Save(updated);
            return updated.Access!;
        }
        finally { gate.Release(); }
    }

    public static async Task<ChatGptModel[]> Models(string token, CancellationToken cancel, HttpClient? client = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Resource + "/models");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await (client ?? Http).SendAsync(request, cancel);
        if (!response.IsSuccessStatusCode) throw PlanError(response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
        return document.RootElement.GetProperty("models").EnumerateArray()
            .Where(model => Value(model, "visibility") == "list")
            .Select(model => new ChatGptModel(Value(model, "slug") ?? "", Value(model, "display_name") ?? ""))
            .Where(model => model.Slug.Length > 0 && model.Name.Length > 0).ToArray();
    }

    public static InvalidOperationException PlanError(HttpStatusCode status) => new(status switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
            "ChatGPT denied access. Check your plan permissions or sign in again in Settings.",
        HttpStatusCode.PaymentRequired or HttpStatusCode.TooManyRequests =>
            "ChatGPT reported a usage limit. Check your Work and Codex allowance in ChatGPT Settings → Usage.",
        HttpStatusCode.BadRequest or HttpStatusCode.NotFound =>
            "ChatGPT could not use this request or model. Check the available models in Settings.",
        _ => $"ChatGPT is currently unavailable (HTTP {(int)status})."
    });

    private static async Task<System.Collections.Specialized.NameValueCollection> Receive(
        TcpListener listener, string authority, string state, CancellationToken cancel)
    {
        while (true)
        {
            using var peer = await listener.AcceptTcpClientAsync(cancel);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            deadline.CancelAfter(TimeSpan.FromSeconds(3));
            using var stream = peer.GetStream();
            using var bytes = new MemoryStream();
            var buffer = new byte[1024];
            string head = "";
            try
            {
                while (bytes.Length < 32_768)
                {
                    var count = await stream.ReadAsync(buffer, deadline.Token);
                    if (count == 0) break;
                    bytes.Write(buffer, 0, count);
                    head = Encoding.ASCII.GetString(bytes.GetBuffer(), 0, (int)bytes.Length);
                    if (head.Contains("\r\n\r\n", StringComparison.Ordinal)) break;
                }
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { continue; }
            catch (IOException) { continue; }

            var lines = head.Split("\r\n");
            var first = lines[0].Split(' ');
            if (!head.Contains("\r\n\r\n", StringComparison.Ordinal) || first.Length != 3 || first[0] != "GET" ||
                !first[1].StartsWith(Callback + "?", StringComparison.Ordinal) ||
                !lines.Any(line => line.Equals("Host: " + authority, StringComparison.OrdinalIgnoreCase)))
                continue;
            var query = System.Web.HttpUtility.ParseQueryString(first[1][(Callback.Length + 1)..]);
            var returnedState = Encoding.UTF8.GetBytes(query["state"] ?? "");
            if (!CryptographicOperations.FixedTimeEquals(returnedState, Encoding.UTF8.GetBytes(state)))
                continue;
            bool ok = query["error"] is null && !string.IsNullOrWhiteSpace(query["code"]);
            var message = ok ? "Return to Nur Fur Dich to finish connecting." : "ChatGPT permission was not granted.";
            var page = $"<!doctype html><meta name='referrer' content='no-referrer'><title>Nur F&uuml;r Dich</title><p>{message}</p>";
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nConnection: close\r\n" +
                $"Cache-Control: no-store\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {page.Length}\r\n\r\n{page}"), cancel);
            if (!ok) throw new InvalidOperationException("ChatGPT did not grant permission to connect.");
            return query;
        }
    }

    private static async Task<JsonElement> Exchange(string clientId, Dictionary<string, string> fields, CancellationToken cancel)
    {
        fields["client_id"] = clientId;
        fields["resource"] = Resource;
        using var form = new FormUrlEncodedContent(fields);
        using var response = await Http.PostAsync(Issuer + "/api/accounts/oauth/token", form, cancel);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException("ChatGPT could not authorize this session. Use Continue with ChatGPT in Settings.");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel));
        return document.RootElement.Clone();
    }

    private static Session Update(Session saved, JsonElement token, bool refreshing)
    {
        var scopes = Value(token, "scope") ?? (refreshing ? saved.Scopes : null);
        CheckScopes(scopes);
        var access = Value(token, "access_token");
        var refresh = Value(token, "refresh_token") ?? (refreshing ? saved.Refresh : null);
        if (!string.Equals(Value(token, "token_type"), "Bearer", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(access) || string.IsNullOrWhiteSpace(refresh) ||
            !token.TryGetProperty("expires_in", out var expires) || !expires.TryGetInt32(out var seconds) || seconds <= 0)
            throw new InvalidDataException("ChatGPT did not return a renewable plan session.");
        return saved with { Access = access, Refresh = refresh, Scopes = scopes, Expires = DateTimeOffset.UtcNow.AddSeconds(seconds) };
    }

    private static void CheckScopes(string? scopes)
    {
        var granted = (scopes ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!granted.Contains("chatgpt.tokens.use.direct") || !granted.Contains("resource.invoke"))
            throw new InvalidOperationException("Allow this app to use your ChatGPT plan in the browser.");
    }

    private static async Task<JsonElement> VerifyIdentity(string id, string client, string nonce, CancellationToken cancel)
    {
        var segments = id.Split('.');
        if (segments.Length != 3) throw new InvalidDataException("Invalid ChatGPT identity token.");
        using var header = JsonDocument.Parse(Decode(segments[0]));
        var kid = Value(header.RootElement, "kid");
        if (Value(header.RootElement, "alg") != "RS256" || string.IsNullOrWhiteSpace(kid))
            throw new InvalidDataException("Unexpected ChatGPT signing method.");
        var jwks = await GetFromJson(Http, Issuer + "/.well-known/jwks.json", cancel);
        var jwk = jwks.GetProperty("keys").EnumerateArray().FirstOrDefault(key =>
            Value(key, "kid") == kid && Value(key, "kty") == "RSA" && Value(key, "use") is null or "sig");
        if (jwk.ValueKind == JsonValueKind.Undefined) throw new InvalidDataException("ChatGPT signing key is unavailable.");
        using var rsa = RSA.Create();
        rsa.ImportParameters(new RSAParameters { Modulus = Decode(Value(jwk, "n")!), Exponent = Decode(Value(jwk, "e")!) });
        if (!rsa.VerifyData(Encoding.ASCII.GetBytes(segments[0] + "." + segments[1]), Decode(segments[2]),
            HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
            throw new InvalidDataException("ChatGPT identity signature was rejected.");

        using var payload = JsonDocument.Parse(Decode(segments[1]));
        var claims = payload.RootElement;
        var audience = claims.GetProperty("aud");
        var audiences = audience.ValueKind == JsonValueKind.Array
            ? audience.EnumerateArray().Select(item => item.GetString()).ToArray() : [audience.GetString()];
        var azp = Value(claims, "azp");
        if (Value(claims, "iss") != Issuer || Value(claims, "nonce") != nonce || !audiences.Contains(client) ||
            ((audiences.Length > 1 || azp is not null) && azp != client) ||
            claims.GetProperty("exp").GetInt64() <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            throw new InvalidDataException("ChatGPT identity was not valid for this sign-in.");
        return claims.Clone();
    }

    private async Task<Session?> Read()
    {
        if (!File.Exists(path)) return null;
        var encrypted = CryptographicBuffer.CreateFromByteArray(await File.ReadAllBytesAsync(path));
        var clear = await new DataProtectionProvider().UnprotectAsync(encrypted);
        CryptographicBuffer.CopyToByteArray(clear, out var bytes);
        try { return JsonSerializer.Deserialize<Session>(bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    private async Task Save(Session saved)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(saved);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var encrypted = await new DataProtectionProvider("LOCAL=user")
                .ProtectAsync(CryptographicBuffer.CreateFromByteArray(bytes));
            CryptographicBuffer.CopyToByteArray(encrypted, out var buffer);
            await File.WriteAllBytesAsync(temporary, buffer);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            File.Delete(temporary);
        }
    }

    internal static async Task VerifyProtectedStorage(string root)
    {
        var file = Path.Combine(root, "test-chatgpt-session.dat");
        var signIn = new ChatGptSignIn(file);
        var original = new Session("urn:uuid:test", "test-client", "test-user",
            Access: "synthetic-plan-access-token", Refresh: "synthetic-plan-refresh-token", Scopes: Scope,
            Expires: DateTimeOffset.UtcNow.AddHours(1));
        try
        {
            await signIn.Save(original);
            if (Encoding.UTF8.GetString(await File.ReadAllBytesAsync(file)).Contains(original.Access!, StringComparison.Ordinal) ||
                await signIn.Read() != original || await signIn.Token(CancellationToken.None) != original.Access)
                throw new InvalidDataException("ChatGPT session storage did not preserve the encrypted session.");
        }
        finally { File.Delete(file); }
    }

    private static string? Value(JsonElement element, string name) =>
        element.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String
            ? property.GetString() : null;

    private static async Task<JsonElement> GetFromJson(HttpClient client, string url, CancellationToken cancel)
    {
        using var document = JsonDocument.Parse(await client.GetStringAsync(url, cancel));
        return document.RootElement.Clone();
    }

    private static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Decode(string value) =>
        Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/').PadRight((value.Length + 3) / 4 * 4, '='));
}

