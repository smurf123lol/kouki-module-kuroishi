using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Kouki.Kagedama.Contracts.Modules;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Kouki.Kuroishi.Web;

/// <summary>
/// Провайдер хука <c>vikunja.tasks</c>: агрегирует состояние задач из доски Vikunja
/// по REST API для адаптивного виджета дашборда и Homarr-тайлов.
/// </summary>
public sealed class VikunjaTasksHookProvider : IHookProvider
{
    private readonly IConfiguration? _config;
    private readonly TimeProvider _time;
    private readonly ILogger<VikunjaTasksHookProvider>? _logger;
    private readonly HttpClient? _httpClient;

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Создаёт провайдер хука задач Vikunja.</summary>
    public VikunjaTasksHookProvider(
        IConfiguration? config = null,
        TimeProvider? time = null,
        ILogger<VikunjaTasksHookProvider>? logger = null,
        HttpClient? httpClient = null)
    {
        _config = config;
        _time = time ?? TimeProvider.System;
        _logger = logger;
        _httpClient = httpClient;
    }

    /// <inheritdoc />
    public string HookName => TasksHooks.Vikunja;

    /// <inheritdoc />
    public async ValueTask<HookEnvelope> ReadAsync(HookQuery query, CancellationToken cancellationToken)
    {
        string baseUrl = ResolveSetting("Kouki:Board:BaseUrl", "Kouki__Board__BaseUrl", "http://192.168.1.157:3456/api/v1");
        string webUrl = ResolveSetting("Kouki:Board:WebUrl", "Kouki__Board__WebUrl", "http://192.168.1.157:3456");
        string apiToken = ResolveSetting("Kouki:Board:ApiToken", "Kouki__Board__ApiToken", string.Empty);
        string projectId = ResolveSetting("Kouki:Board:ProjectId", "Kouki__Board__ProjectId", "7");
        string viewId = ResolveSetting("Kouki:Board:ViewId", "Kouki__Board__ViewId", "44");

        string boardUrl = $"{webUrl.TrimEnd('/')}/projects/{projectId}/kanban/{viewId}";

        JsonObject data;
        try
        {
            data = await FetchVikunjaDataAsync(baseUrl, apiToken, projectId, viewId, boardUrl, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Не удалось получить задачи из Vikunja ({BaseUrl})", baseUrl);
            data = new JsonObject
            {
                ["boardUrl"] = boardUrl,
                ["status"] = "offline",
                ["error"] = "Vikunja временно недоступна",
                ["openCount"] = 0,
                ["totalCount"] = 0,
                ["newCount"] = 0,
                ["inProgressCount"] = 0,
                ["reviewCount"] = 0,
                ["doneCount"] = 0,
                ["cancelledCount"] = 0,
                ["inProgressTasks"] = new JsonArray(),
                ["newTasks"] = new JsonArray(),
            };
        }

        HookDescriptor descriptor = TasksHooks.Descriptors.First(d => d.Name == TasksHooks.Vikunja);
        return new HookEnvelope(
            descriptor.Name,
            descriptor.Owner,
            descriptor.Version,
            descriptor.Mode,
            _time.GetUtcNow(),
            TasksHooks.SeqOf(data),
            NextCursor: null,
            HasMore: false,
            descriptor.TtlMs,
            data);
    }

    private async Task<JsonObject> FetchVikunjaDataAsync(
        string baseUrl,
        string apiToken,
        string projectId,
        string viewId,
        string boardUrl,
        CancellationToken ct)
    {
        HttpClient client = _httpClient ?? new HttpClient { Timeout = DefaultTimeout };
        using HttpRequestMessage request = new(HttpMethod.Get, $"{baseUrl.TrimEnd('/')}/projects/{projectId}/views/{viewId}/tasks");

        if (!string.IsNullOrWhiteSpace(apiToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiToken);
        }

        using HttpResponseMessage response = await client.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        using Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        JsonNode? rootNode = await JsonNode.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

        int newCount = 0;
        int inProgressCount = 0;
        int reviewCount = 0;
        int doneCount = 0;
        int cancelledCount = 0;

        JsonArray inProgressTasks = new();
        JsonArray newTasks = new();

        if (rootNode is JsonArray buckets)
        {
            foreach (JsonNode? bNode in buckets)
            {
                if (bNode is not JsonObject bucket) continue;

                string title = bucket["title"]?.GetValue<string>() ?? string.Empty;
                JsonArray? tasks = bucket["tasks"] as JsonArray;
                int count = tasks?.Count ?? 0;

                string norm = title.ToLowerInvariant();
                if (norm.Contains("работ"))
                {
                    inProgressCount += count;
                    if (tasks != null)
                    {
                        foreach (JsonNode? t in tasks)
                        {
                            if (t is JsonObject taskObj && inProgressTasks.Count < 10)
                            {
                                inProgressTasks.Add(ExtractTaskSummary(taskObj));
                            }
                        }
                    }
                }
                else if (norm.Contains("проверк") || norm.Contains("ревью"))
                {
                    reviewCount += count;
                }
                else if (norm.Contains("готов") || norm.Contains("done"))
                {
                    doneCount += count;
                }
                else if (norm.Contains("отмен"))
                {
                    cancelledCount += count;
                }
                else // к выполнению / очередь / backlog
                {
                    newCount += count;
                    if (tasks != null)
                    {
                        foreach (JsonNode? t in tasks)
                        {
                            if (t is JsonObject taskObj && newTasks.Count < 5)
                            {
                                newTasks.Add(ExtractTaskSummary(taskObj));
                            }
                        }
                    }
                }
            }
        }

        int openCount = newCount + inProgressCount + reviewCount;
        int totalCount = openCount + doneCount + cancelledCount;

        return new JsonObject
        {
            ["boardUrl"] = boardUrl,
            ["status"] = "online",
            ["error"] = null,
            ["openCount"] = openCount,
            ["totalCount"] = totalCount,
            ["newCount"] = newCount,
            ["inProgressCount"] = inProgressCount,
            ["reviewCount"] = reviewCount,
            ["doneCount"] = doneCount,
            ["cancelledCount"] = cancelledCount,
            ["inProgressTasks"] = inProgressTasks,
            ["newTasks"] = newTasks,
        };
    }

    private static JsonObject ExtractTaskSummary(JsonObject task)
    {
        return new JsonObject
        {
            ["id"] = task["id"]?.GetValue<long>() ?? 0,
            ["title"] = task["title"]?.GetValue<string>() ?? string.Empty,
            ["priority"] = task["priority"]?.GetValue<int>() ?? 0,
        };
    }

    private string ResolveSetting(string configKey, string envKey, string defaultValue)
    {
        string? val = _config?[configKey];
        if (!string.IsNullOrWhiteSpace(val)) return val;

        val = Environment.GetEnvironmentVariable(envKey);
        if (!string.IsNullOrWhiteSpace(val)) return val;

        // Фолбэк чтения /etc/kouki/kouki.env если сервер на Linux
        if (File.Exists("/etc/kouki/kouki.env"))
        {
            try
            {
                foreach (string line in File.ReadAllLines("/etc/kouki/kouki.env"))
                {
                    string trimmed = line.Trim();
                    if (trimmed.StartsWith(envKey + "=", StringComparison.OrdinalIgnoreCase))
                    {
                        string found = trimmed[(envKey.Length + 1)..].Trim();
                        if (!string.IsNullOrWhiteSpace(found)) return found;
                    }
                }
            }
            catch {}
        }

        return defaultValue;
    }
}
