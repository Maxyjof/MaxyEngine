using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Maxy.Debugging;

public sealed record DebugState(string Project, string Scene, long Frame, double Fps, double FrameMs,
    bool Paused, bool CanPause, DebugObject[] Objects, DebugLog[] Logs);
public sealed record DebugObject(Guid Id, string Name, bool Active, DebugComponent[] Components);
public sealed record DebugComponent(string Name, DebugField[] Fields);
public sealed record DebugField(string Key, string Label, JsonElement Value, string Type,
    float Min, float Max, float Step, bool ReadOnly);
public sealed record DebugLog(string Level, string Time, string Message);

internal sealed record EditRequest(Guid Id, string Key, JsonElement Value);
internal sealed record PauseRequest(bool Paused);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(DebugState))]
[JsonSerializable(typeof(EditRequest))]
[JsonSerializable(typeof(PauseRequest))]
[JsonSerializable(typeof(float))]
[JsonSerializable(typeof(bool))]
internal partial class DebugJson : JsonSerializerContext;

/// <summary>Single trusted Player endpoint. No DNS, proxy, cookies, redirects or caller-supplied paths.</summary>
public sealed class PlayerDebugClient : IDisposable
{
    public const string DefaultEndpoint = "http://127.0.0.1:8731";
    readonly HttpClient http;

    public PlayerDebugClient(string endpoint, string token)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp ||
            uri.HostNameType != UriHostNameType.IPv4 || uri.Port < 1024 ||
            !string.Equals(endpoint, $"http://{uri.Host}:{uri.Port}", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(endpoint, $"http://{uri.Host}:{uri.Port}/", StringComparison.OrdinalIgnoreCase) ||
            IPAddress.Parse(uri.Host).GetAddressBytes() is not ([127, 0, 0, 1] or [10, _, _, _] or
                [172, >= 16 and <= 31, _, _] or [192, 168, _, _]))
            throw new ArgumentException("请输入 http://127.0.0.1:8731 或指定可信私网 IPv4 和端口（1024–65535）。");
        if (string.IsNullOrEmpty(token) || token.Length is < 32 or > 128 ||
            token.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')))
            throw new ArgumentException("需要播放器 F8 显示的临时令牌。CLI 和 MCP 从 MAXY_DEBUG_TOKEN 读取。");
        http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false })
        {
            BaseAddress = uri, Timeout = TimeSpan.FromSeconds(6), MaxResponseContentBufferSize = 8 * 1024 * 1024
        };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    public static PlayerDebugClient FromEnvironment(string endpoint = DefaultEndpoint) =>
        new(endpoint, Environment.GetEnvironmentVariable("MAXY_DEBUG_TOKEN") ?? "");

    public async Task<DebugState> StateAsync(CancellationToken cancellationToken = default)
    {
        using var response = await http.GetAsync("api/state", cancellationToken).ConfigureAwait(false);
        Check(response);
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        var state = JsonSerializer.Deserialize(bytes, DebugJson.Default.DebugState);
        return state is { Objects: not null, Logs: not null } ? state : throw new InvalidDataException("播放器状态无效。");
    }

    public Task PauseAsync(bool paused, CancellationToken cancellationToken = default) =>
        Post("api/pause", JsonSerializer.SerializeToUtf8Bytes(new PauseRequest(paused), DebugJson.Default.PauseRequest), cancellationToken);

    public Task EditAsync(Guid id, string key, object value, CancellationToken cancellationToken = default)
    {
        if (id == default || string.IsNullOrWhiteSpace(key)) throw new ArgumentException("请提供对象 GUID 和字段键。");
        JsonElement element = value switch
        {
            bool b => JsonSerializer.SerializeToElement(b, DebugJson.Default.Boolean),
            float or int or double or long or decimal when float.IsFinite(Convert.ToSingle(value)) =>
                JsonSerializer.SerializeToElement(Convert.ToSingle(value), DebugJson.Default.Single),
            JsonElement e when e.ValueKind is JsonValueKind.True or JsonValueKind.False ||
                e.ValueKind == JsonValueKind.Number && e.TryGetSingle(out var f) && float.IsFinite(f) => e,
            _ => throw new ArgumentException("字段值必须是布尔值或有限数值。")
        };
        return Post("api/edit", JsonSerializer.SerializeToUtf8Bytes(new EditRequest(id, key, element),
            DebugJson.Default.EditRequest), cancellationToken);
    }

    async Task Post(string route, byte[] bytes, CancellationToken cancellationToken)
    {
        if (bytes.Length > 4096) throw new ArgumentException("调试请求不能超过 4096 字节。");
        using var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var response = await http.PostAsync(route, content, cancellationToken).ConfigureAwait(false);
        Check(response);
        var payload = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        using var ack = JsonDocument.Parse(payload);
        if (!ack.RootElement.TryGetProperty("ok", out var ok) || ok.ValueKind != JsonValueKind.True)
            throw new InvalidDataException("播放器未确认操作。");
    }

    static void Check(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.OK && response.Content.Headers.ContentType?.MediaType == "application/json") return;
        throw new InvalidOperationException(response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "令牌无效或已过期，请在 Player 按 F8 再次确认。",
            HttpStatusCode.Forbidden => "播放器拒绝此来源。",
            HttpStatusCode.BadRequest => "播放器拒绝写入。检查联机只读限制、对象、字段与取值范围。",
            _ => $"调试端点未返回预期结果（HTTP {(int)response.StatusCode}）。"
        });
    }

    public void Dispose() => http.Dispose();
}
