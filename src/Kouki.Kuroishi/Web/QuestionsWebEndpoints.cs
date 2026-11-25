using System.Text.Json.Nodes;
using Kouki.Kagedama.Contracts;
using Kouki.Kagedama.Transport;
using Kouki.Shimi.Context;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using MuguraRouter = Kouki.Mugura.Dispatcher.IRouter;

namespace Kouki.Kuroishi.Web;

/// <summary>HTTP-эндпоинты вопросов в модуле Kuroishi.</summary>
public static class QuestionsWebEndpoints
{
    /// <summary>Регистрирует HTTP-эндпоинты вопросов (список и конвертация в задачу).</summary>
    public static IEndpointRouteBuilder MapQuestionsApi(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder api = endpoints.MapGroup(string.Empty).RequireRateLimiting("api");

        api.MapGet("/api/questions", listQuestionsHandler);
        api.MapPost("/api/questions/{id:guid}/task", createQuestionTaskHandler);

        return endpoints;
    }

    private static async Task<IResult> listQuestionsHandler(
        int? limit,
        int? offset,
        string? q,
        IQuestionStore questionStore,
        CancellationToken cancellationToken)
    {
        int take = Math.Clamp(limit ?? 50, 1, 500);
        int skip = Math.Max(0, offset ?? 0);
        IReadOnlyList<QuestionRecord> questions = await questionStore
            .ListAsync(take, skip, q, cancellationToken)
            .ConfigureAwait(false);

        return Results.Ok(questions);
    }

    private static async Task<IResult> createQuestionTaskHandler(
        Guid id,
        IQuestionStore questionStore,
        MuguraRouter router,
        IContextRegistry contexts,
        CancellationToken cancellationToken)
    {
        QuestionRecord? question = await questionStore.GetAsync(id, cancellationToken).ConfigureAwait(false);
        if (question is null)
        {
            return Results.NotFound(new { error = "Вопрос не найден." });
        }

        if (question.TaskId is Guid existingTaskId)
        {
            JsonNode getResult = await router.RouteAsync(
                "get_task",
                new JsonObject { ["taskId"] = existingTaskId.ToString() },
                contexts.GetDefaultContext(),
                cancellationToken).ConfigureAwait(false);

            if (getResult is JsonObject getPayload && getPayload["found"]?.GetValue<bool>() == true)
            {
                TaskDto? existingTask = ApiMapping.FromTaskJson(getPayload);
                if (existingTask is not null)
                {
                    return Results.Ok(existingTask);
                }
            }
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
            await questionStore.LinkTaskAsync(id, createdId, cancellationToken).ConfigureAwait(false);
            TaskDto? created = ApiMapping.FromTaskJson(payload);
            return created is null
                ? Results.Created($"/api/tasks/{createdId}", payload)
                : Results.Created($"/api/tasks/{createdId}", created);
        }

        return Results.BadRequest(new { error = "Не удалось создать задачу из вопроса." });
    }
}
