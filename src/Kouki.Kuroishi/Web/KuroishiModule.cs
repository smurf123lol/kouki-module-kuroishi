using System.Reflection;
using System.Text.Json.Nodes;
using Kouki.Kagedama.Contracts;
using Kouki.Kagedama.Contracts.Modules;
using Kouki.Kuroishi.DependencyInjection;
using Kouki.PluginHost;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Kouki.Kuroishi.Web;

/// <summary>
/// Модуль хранения Kouki (Kuroishi): задачи, напоминания, вопросы, команды, MCP-инструменты и хуки.
/// </summary>
public sealed class KuroishiModule : IKoukiWebModule, IHookModule
{
    /// <inheritdoc />
    public string Id => "kuroishi";

    /// <inheritdoc />
    public Version Version => new(0, 1, 0);

    /// <inheritdoc />
    public int ApiVersion => KoukiModuleContract.Version;

    /// <inheritdoc />
    public IReadOnlyCollection<Assembly> CommandAssemblies { get; } =
        new[] { typeof(Commands.AddTaskHandler).Assembly };

    /// <inheritdoc />
    public IReadOnlyCollection<ModuleToolDescriptor> McpTools { get; } = new[]
    {
        new ModuleToolDescriptor(
            "kouki_list_tasks",
            "Показывает последние задачи Kouki: при желании — только с указанным тегом, только подзадачи указанной задачи или только корневые.",
            ToolSchema(new[]
            {
                ("status", "string", "Фильтр: new, in_progress, done, cancelled, needs_review."),
                ("tag", "string", "Фильтр по тегу, например «работа» или «#работа»."),
                ("limit", "integer", "Сколько задач вернуть, по умолчанию 50, максимум 500."),
                ("parentId", "string", "Идентификатор родительской задачи (GUID): только её прямые подзадачи."),
                ("topLevel", "boolean", "true — только корневые задачи (без родителя)."),
            }),
            "list_tasks"),
        new ModuleToolDescriptor(
            "kouki_complete_task",
            "Закрывает задачу. Без taskId закрывается последняя открытая задача.",
            ToolSchema(new[] { ("taskId", "string", "Идентификатор задачи (GUID).") }),
            "complete_task"),
        new ModuleToolDescriptor(
            "kouki_add_reminder",
            "Создаёт напоминание из фразы со временем: «напомни через 20 минут полить цветы», «завтра в 9 позвонить маме».",
            ToolSchema(new[] { ("text", "string", "Фраза целиком, включая время напоминания.") }, required: "text"),
            "mcp_add_reminder"),
        new ModuleToolDescriptor(
            "kouki_list_reminders",
            "Показывает напоминания: ожидающие или все.",
            ToolSchema(new[]
            {
                ("open", "boolean", "true — только незакрытые (по умолчанию), false — все."),
                ("limit", "integer", "Сколько вернуть, по умолчанию 10, максимум 100."),
            }),
            "mcp_list_reminders"),
        new ModuleToolDescriptor(
            "kouki_complete_reminder",
            "Закрывает напоминание по идентификатору.",
            ToolSchema(new[] { ("reminderId", "string", "Идентификатор напоминания (GUID).") }, required: "reminderId"),
            "mcp_complete_reminder"),
    };

    /// <inheritdoc />
    public IReadOnlyList<HookDescriptor> Hooks { get; } =
        TasksHooks.Descriptors
            .Concat(RemindersHooks.Descriptors)
            .Concat(QuestionsHooks.Descriptors)
            .ToArray();

    /// <inheritdoc />
    public void ConfigureServices(IServiceCollection services)
    {
        services.TryAddSingleton<IVikunjaClient>(sp => new VikunjaClient(
            sp.GetService<IConfiguration>(),
            null,
            sp.GetService<ILogger<VikunjaClient>>()));

        services.AddKuroishi();

        services.AddSingleton<IHookProvider>(provider => new TasksSummaryHookProvider(
            provider.GetRequiredService<ITaskStore>(),
            provider.GetService<TimeProvider>() ?? TimeProvider.System));
        services.AddSingleton<IHookProvider>(provider => new TasksBoardHookProvider(
            provider.GetRequiredService<ITaskStore>(),
            provider.GetService<ITagStore>(),
            provider.GetService<TimeProvider>() ?? TimeProvider.System));
        services.AddSingleton<IHookProvider>(provider => new TasksRecentHookProvider(
            provider.GetRequiredService<ITaskStore>(),
            provider.GetService<ITagStore>(),
            provider.GetService<TimeProvider>() ?? TimeProvider.System));
        services.AddSingleton<IHookProvider>(provider => new VikunjaTasksHookProvider(
            provider.GetService<IConfiguration>(),
            provider.GetService<TimeProvider>() ?? TimeProvider.System,
            provider.GetService<ILogger<VikunjaTasksHookProvider>>()));
        services.AddSingleton<IHookProvider, RemindersDueHookProvider>();
        services.AddSingleton<IHookProvider, QuestionsPendingHookProvider>();
    }

    /// <inheritdoc />
    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapTasksApi();
        endpoints.MapRemindersApi();
        endpoints.MapQuestionsApi();
    }

    private static JsonObject ToolSchema((string Name, string Type, string Description)[] properties, string? required = null)
    {
        var props = new JsonObject();
        foreach ((string name, string type, string description) in properties)
        {
            props[name] = new JsonObject { ["type"] = type, ["description"] = description };
        }

        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = props,
            ["additionalProperties"] = false,
        };

        if (!string.IsNullOrWhiteSpace(required))
        {
            var names = new JsonArray();
            foreach (string name in required!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                names.Add(name);
            }

            schema["required"] = names;
        }

        return schema;
    }
}
