using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Kouki.Kuroishi.Web;

/// <summary>Модель задачи Vikunja.</summary>
public sealed record VikunjaTaskDto(
    long Id,
    string Title,
    string Description,
    int Priority,
    bool Done,
    string CreatedAt,
    string? Identifier = null);

/// <summary>Клиент интеграции с доской задач Vikunja.</summary>
public interface IVikunjaClient
{
    /// <summary>Настроен ли токен доступа к Vikunja.</summary>
    bool IsConfigured { get; }

    /// <summary>Возвращает прямой URL канбан-доски в браузере.</summary>
    string GetBoardUrl();

    /// <summary>Создаёт задачу в проекте Vikunja.</summary>
    Task<VikunjaTaskDto?> CreateTaskAsync(string title, int priority, string? description = null, CancellationToken ct = default);

    /// <summary>Запрашивает список открытых задач.</summary>
    Task<IReadOnlyList<VikunjaTaskDto>> ListOpenTasksAsync(int limit = 50, CancellationToken ct = default);

    /// <summary>Отмечает задачу выполненной по запросу или названию.</summary>
    Task<bool> CompleteTaskAsync(string query, CancellationToken ct = default);
}

/// <summary>Реализация клиента Vikunja REST API.</summary>
public sealed class VikunjaClient : IVikunjaClient
{
    private readonly IConfiguration? _config;
    private readonly HttpClient _httpClient;
    private readonly ILogger<VikunjaClient>? _logger;

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Инициализирует клиент Vikunja.</summary>
    public VikunjaClient(
        IConfiguration? config = null,
        HttpClient? httpClient = null,
        ILogger<VikunjaClient>? logger = null)
    {
        _config = config;
        _httpClient = httpClient ?? new HttpClient { Timeout = DefaultTimeout };
        _logger = logger;
    }

    /// <inheritdoc />
    public bool IsConfigured => !string.IsNullOrWhiteSpace(GetApiToken());

    /// <inheritdoc />
    public string GetBoardUrl()
    {
        string webUrl = ResolveSetting("Kouki:Board:WebUrl", "Kouki__Board__WebUrl", "http://192.168.1.157:3456");
        string projectId = ResolveSetting("Kouki:Board:ProjectId", "Kouki__Board__ProjectId", "7");
        string viewId = ResolveSetting("Kouki:Board:ViewId", "Kouki__Board__ViewId", "44");

        return $"{webUrl.TrimEnd('/')}/projects/{projectId}/kanban/{viewId}";
    }

    /// <inheritdoc />
    public async Task<VikunjaTaskDto?> CreateTaskAsync(string title, int priority, string? description = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        string baseUrl = GetBaseUrl();
        string projectId = ResolveSetting("Kouki:Board:ProjectId", "Kouki__Board__ProjectId", "7");
        string token = GetApiToken();

        var payload = new JsonObject
        {
            ["title"] = title.Trim(),
            ["priority"] = priority,
            ["description"] = description ?? string.Empty,
        };

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, $"{baseUrl}/projects/{projectId}/tasks")
            {
                Content = new StringContent(payload.ToJsonString(), System.Text.Encoding.UTF8, "application/json")
            };

            if (!string.IsNullOrWhiteSpace(token))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using HttpResponseMessage response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                string err = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                _logger?.LogWarning("Vikunja CreateTaskAsync failed: {Status} {Error}", response.StatusCode, err);
                return null;
            }

            using Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            JsonNode? node = await JsonNode.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            if (node is JsonObject obj)
            {
                return ParseTaskDto(obj);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Ошибка создания задачи в Vikunja");
        }

        return null;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<VikunjaTaskDto>> ListOpenTasksAsync(int limit = 50, CancellationToken ct = default)
    {
        string baseUrl = GetBaseUrl();
        string projectId = ResolveSetting("Kouki:Board:ProjectId", "Kouki__Board__ProjectId", "7");
        string token = GetApiToken();

        int take = Math.Clamp(limit, 1, 100);
        string url = $"{baseUrl}/projects/{projectId}/tasks?filter=done%20%3D%20false&per_page={take}&page=1";

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (!string.IsNullOrWhiteSpace(token))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using HttpResponseMessage response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return Array.Empty<VikunjaTaskDto>();
            }

            using Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            JsonNode? node = await JsonNode.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            if (node is JsonArray array)
            {
                var list = new List<VikunjaTaskDto>();
                foreach (JsonNode? item in array)
                {
                    if (item is JsonObject obj && ParseTaskDto(obj) is { } dto)
                    {
                        list.Add(dto);
                    }
                }
                return list;
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Ошибка чтения списка задач из Vikunja");
        }

        return Array.Empty<VikunjaTaskDto>();
    }

    /// <inheritdoc />
    public async Task<bool> CompleteTaskAsync(string query, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return false;
        }

        string trimmed = query.Trim();

        // 1. Поиск по строке s={query} через API Vikunja (поддерживает #111, подстроки заголовка, точные совпадения)
        IReadOnlyList<VikunjaTaskDto> searchResults = await SearchTasksAsync(trimmed, ct).ConfigureAwait(false);
        VikunjaTaskDto? match = searchResults.FirstOrDefault(t => !t.Done);
        if (match != null)
        {
            return await MarkDoneByIdAsync(match.Id, ct).ConfigureAwait(false);
        }

        // 2. Если поиск ничего не дал, но передан прямой числовой ID задачи в Vikunja
        if (long.TryParse(trimmed, out long directId) && directId > 0)
        {
            if (await MarkDoneByIdAsync(directId, ct).ConfigureAwait(false))
            {
                return true;
            }
        }

        // 3. Сканирование открытых задач
        IReadOnlyList<VikunjaTaskDto> openTasks = await ListOpenTasksAsync(100, ct).ConfigureAwait(false);
        if (openTasks.Count == 0)
        {
            return false;
        }

        string needle = trimmed.ToLowerInvariant();
        match = openTasks.FirstOrDefault(t => t.Title.ToLowerInvariant() == needle)
            ?? openTasks.FirstOrDefault(t => t.Title.ToLowerInvariant().Contains(needle));

        if (match == null)
        {
            return false;
        }

        return await MarkDoneByIdAsync(match.Id, ct).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<VikunjaTaskDto>> SearchTasksAsync(string query, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Array.Empty<VikunjaTaskDto>();
        }

        string baseUrl = GetBaseUrl();
        string projectId = ResolveSetting("Kouki:Board:ProjectId", "Kouki__Board__ProjectId", "7");
        string token = GetApiToken();
        string encoded = Uri.EscapeDataString(query.Trim());

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/projects/{projectId}/tasks?s={encoded}");
            if (!string.IsNullOrWhiteSpace(token))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using HttpResponseMessage response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return Array.Empty<VikunjaTaskDto>();
            }

            using Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            JsonNode? node = await JsonNode.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);
            if (node is JsonArray array)
            {
                var list = new List<VikunjaTaskDto>();
                foreach (JsonNode? item in array)
                {
                    if (item is JsonObject obj && ParseTaskDto(obj) is { } dto)
                    {
                        list.Add(dto);
                    }
                }
                return list;
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Ошибка поиска задач в Vikunja");
        }

        return Array.Empty<VikunjaTaskDto>();
    }

    private async Task<bool> MarkDoneByIdAsync(long taskId, CancellationToken ct)
    {
        string baseUrl = GetBaseUrl();
        string token = GetApiToken();
        var patch = new JsonObject { ["done"] = true };

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/tasks/{taskId}")
            {
                Content = new StringContent(patch.ToJsonString(), System.Text.Encoding.UTF8, "application/json")
            };

            if (!string.IsNullOrWhiteSpace(token))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }

            using HttpResponseMessage response = await _httpClient.SendAsync(request, ct).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Ошибка завершения задачи {Id} в Vikunja", taskId);
            return false;
        }
    }

    private string GetBaseUrl()
    {
        string baseRaw = ResolveSetting("Kouki:Board:BaseUrl", "Kouki__Board__BaseUrl", "http://192.168.1.157:3456/api/v1");
        return baseRaw.TrimEnd('/');
    }

    private string GetApiToken()
    {
        return ResolveSetting("Kouki:Board:ApiToken", "Kouki__Board__ApiToken", string.Empty);
    }

    private string ResolveSetting(string configKey, string envKey, string defaultValue)
    {
        string? fromConfig = _config?[configKey];
        if (!string.IsNullOrWhiteSpace(fromConfig))
        {
            return fromConfig.Trim();
        }

        string? fromEnv = Environment.GetEnvironmentVariable(envKey);
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return fromEnv.Trim();
        }

        return defaultValue;
    }

    private static VikunjaTaskDto? ParseTaskDto(JsonObject obj)
    {
        long id = obj["id"]?.GetValue<long>() ?? 0;
        if (id <= 0) return null;

        string title = obj["title"]?.GetValue<string>() ?? string.Empty;
        string desc = obj["description"]?.GetValue<string>() ?? string.Empty;
        int priority = obj["priority"]?.GetValue<int>() ?? 0;
        bool done = obj["done"]?.GetValue<bool>() ?? false;
        string created = obj["created"]?.GetValue<string>() ?? string.Empty;
        string? ident = obj["identifier"]?.GetValue<string>();

        return new VikunjaTaskDto(id, title, desc, priority, done, created, ident);
    }
}
