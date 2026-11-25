using System.Text.Json;
using System.Text.Json.Nodes;
using Kouki.Kagedama.Contracts;
using Kouki.Kagedama.Contracts.Modules;
using Kouki.Kagedama.Transport;
using Kouki.Mugura.Attributes;
using Kouki.Mugura.Commands;
using Kouki.Mugura.Dispatcher;
using Kouki.Mugura.Handlers;
using Kouki.Shimi.Context;

namespace Kouki.Kuroishi.Commands;

/// <summary>Показывает историю вопросов и ответов (для дашборда через /api/command).</summary>
public sealed record ListQuestionsCommand(int? Limit = null, int? Offset = null, string? Query = null) : ICommand
{
    /// <summary>Неизвестные аргументы — ошибка (контракт T132 v2).</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, JsonElement>? UnknownArguments { get; init; }
}

/// <summary>Создаёт задачу из вопроса (кнопка «Взять в задачу» в дашборде).</summary>
public sealed record QuestionToTaskCommand(string? QuestionId = null) : ICommand
{
    /// <summary>Неизвестные аргументы — ошибка.</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, JsonElement>? UnknownArguments { get; init; }
}

/// <summary>Отклоняет / скрывает вопрос из очереди неотвеченных (кнопка «Пропустить» в дашборде).</summary>
public sealed record DismissQuestionCommand(string? QuestionId = null) : ICommand
{
    /// <summary>Неизвестные аргументы — ошибка.</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, JsonElement>? UnknownArguments { get; init; }
}

/// <summary>История вопросов.</summary>
[Command("list_questions", Description = "Показывает историю вопросов и ответов", Category = CommandCategory.Navigation)]
[CommandSurface(CommandSurfaces.Public | CommandSurfaces.Api | CommandSurfaces.Mcp)]
public sealed class ListQuestionsHandler(IQuestionStore store) : ICommandHandler<ListQuestionsCommand>
{
    /// <inheritdoc />
    public async Task<JsonNode> HandleAsync(ListQuestionsCommand command, IExecutionContext? context = null, CancellationToken cancellationToken = default)
    {
        if (command.UnknownArguments is { Count: > 0 })
        {
            return QuestionsCommandJson.UnknownArgument("list_questions", command.UnknownArguments.Keys, "limit, offset, query");
        }

        int limit = Math.Clamp(command.Limit ?? 50, 1, 200);
        int offset = Math.Max(0, command.Offset ?? 0);
        IReadOnlyList<QuestionRecord> questions = await store.ListAsync(limit, offset, command.Query, cancellationToken).ConfigureAwait(false);

        var items = new JsonArray();
        foreach (QuestionRecord question in questions)
        {
            items.Add(new JsonObject
            {
                ["id"] = question.Id.ToString(),
                ["createdAt"] = question.CreatedAt,
                ["source"] = question.Source,
                ["question"] = question.Question,
                ["answer"] = question.Answer,
                ["taskId"] = question.TaskId?.ToString(),
                ["model"] = question.Model,
                ["durationMs"] = question.DurationMs,
            });
        }

        return new JsonObject
        {
            ["count"] = items.Count,
            ["limit"] = limit,
            ["offset"] = offset,
            ["questions"] = items,
        };
    }
}

/// <summary>Создаёт задачу из вопроса.</summary>
[Command("question_to_task", Description = "Создаёт задачу из вопроса", Category = CommandCategory.Navigation, RequiresConfirmation = false)]
[CommandSurface(CommandSurfaces.Public | CommandSurfaces.Api | CommandSurfaces.Mcp)]
public sealed class QuestionToTaskHandler(IQuestionStore store, IRouter router, IContextRegistry contexts) : ICommandHandler<QuestionToTaskCommand>
{
    /// <inheritdoc />
    public async Task<JsonNode> HandleAsync(QuestionToTaskCommand command, IExecutionContext? context = null, CancellationToken cancellationToken = default)
    {
        if (command.UnknownArguments is { Count: > 0 })
        {
            return QuestionsCommandJson.UnknownArgument("question_to_task", command.UnknownArguments.Keys, "questionId");
        }

        if (!Guid.TryParse(command.QuestionId, out Guid id))
        {
            return new JsonObject { ["error"] = $"'{command.QuestionId}' — не идентификатор вопроса." };
        }

        QuestionRecord? question = await store.GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (question is null)
        {
            return new JsonObject { ["error"] = "Вопрос не найден." };
        }

        JsonNode? result = await router.RouteAsync(
            "add_task",
            new JsonObject
            {
                ["text"] = question.Question,
                ["source"] = "question",
            },
            contexts.GetDefaultContext(),
            cancellationToken).ConfigureAwait(false);

        if (result is JsonObject payload
            && payload["taskId"] is JsonValue value
            && value.TryGetValue(out string? textGuid)
            && Guid.TryParse(textGuid, out Guid createdId))
        {
            await store.LinkTaskAsync(id, createdId, cancellationToken).ConfigureAwait(false);
            TaskDto? created = ApiMapping.FromTaskJson(payload);
            return created is null
                ? (JsonNode)payload
                : ApiMapping.ToJson(created) ?? payload;
        }

        return new JsonObject { ["error"] = "Не удалось создать задачу из вопроса." };
    }
}

/// <summary>Отклоняет неотвеченный вопрос.</summary>
[Command("dismiss_question", Description = "Отклоняет / скрывает неотвеченный вопрос", Category = CommandCategory.Navigation, RequiresConfirmation = false)]
[CommandSurface(CommandSurfaces.Public | CommandSurfaces.Api | CommandSurfaces.Mcp)]
public sealed class DismissQuestionHandler(IQuestionStore store) : ICommandHandler<DismissQuestionCommand>
{
    private static readonly Guid DismissedSentinel = new("00000000-0000-0000-0000-000000000001");

    /// <inheritdoc />
    public async Task<JsonNode> HandleAsync(DismissQuestionCommand command, IExecutionContext? context = null, CancellationToken cancellationToken = default)
    {
        if (command.UnknownArguments is { Count: > 0 })
        {
            return QuestionsCommandJson.UnknownArgument("dismiss_question", command.UnknownArguments.Keys, "questionId");
        }

        if (!Guid.TryParse(command.QuestionId, out Guid id))
        {
            return new JsonObject { ["error"] = $"'{command.QuestionId}' — не идентификатор вопроса." };
        }

        QuestionRecord? question = await store.GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (question is null)
        {
            return new JsonObject { ["error"] = "Вопрос не найден." };
        }

        bool success = await store.LinkTaskAsync(id, DismissedSentinel, cancellationToken).ConfigureAwait(false);
        return new JsonObject
        {
            ["success"] = success,
            ["questionId"] = id.ToString(),
            ["status"] = "dismissed",
        };
    }
}

/// <summary>Мелкие JSON-ответы ошибок.</summary>
internal static class QuestionsCommandJson
{
    /// <summary>Ошибка неизвестного аргумента.</summary>
    public static JsonNode UnknownArgument(string command, IEnumerable<string> keys, string allowed)
        => new JsonObject
        {
            ["error"] = $"неизвестный аргумент '{string.Join(", ", keys)}': команда {command} принимает только {allowed}",
        };
}
