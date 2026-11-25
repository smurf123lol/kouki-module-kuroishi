using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Kouki.Kagedama.Contracts;
using Kouki.Kagedama.Contracts.Modules;
using Kouki.Kagedama.Transport;
using Kouki.Shimi.Context;
using Kouki.Shimi.ServiceAbstractions;
using MuguraRouter = Kouki.Mugura.Dispatcher.IRouter;
using Kouki.Kuroishi;
using Kouki.Kuroishi.Commands;

namespace Kouki.Kuroishi.Web;

/// <summary>Веб-эндпоинты модуля.</summary>
public static class TasksWebEndpoints
{
    /// <summary>Регистрирует HTTP-эндпоинты модуля.</summary>
    /// <param name="endpoints">Построитель эндпоинтов.</param>
    /// <returns>Тот же построитель.</returns>
    public static IEndpointRouteBuilder MapTasksApi(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        RouteGroupBuilder api = endpoints.MapGroup(string.Empty).RequireRateLimiting("api");
        api.MapGet("/api/tasks", listTasksHandler);
        api.MapGet("/api/tasks/{id:guid}", getTaskHandler);
        api.MapPost("/api/tasks", createTaskHandler);
        api.MapGet("/api/tasks/board-url", getBoardUrlHandler);
        api.MapPost("/api/tasks/{id:guid}/move", moveTaskHandler);
        api.MapDelete("/api/tasks/{id:guid}", deleteTaskHandler);
        api.MapPatch("/api/tasks/{id:guid}", patchTaskHandler);

        return endpoints;
    }

    private static async Task<IResult> listTasksHandler(
        string? status,
        int? limit,
        string? tag,
        string? parentId,
        bool? topLevel,
        MuguraRouter router,
        CancellationToken cancellationToken)
    {
        if (status is not null && !TaskStatuses.IsKnown(status))
        {
            return Results.BadRequest(new { error = $"Неизвестный статус '{status}'." });
        }

        // Пустой parentId — это «отфильтруй по пустому родителю», а не «покажи всё» (E4):
        // такой фильтр не имеет смысла, поэтому это ошибка клиента.
        string? parentFilter = null;
        if (parentId is not null)
        {
            if (string.IsNullOrWhiteSpace(parentId))
            {
                return Results.BadRequest(new { error = TaskCommands.MissingTaskIdError });
            }

            if (!Guid.TryParse(parentId, out Guid parsedParent))
            {
                return Results.BadRequest(new { error = $"'{parentId}' — не идентификатор задачи." });
            }

            parentFilter = parsedParent.ToString();
        }

        // Тег фильтрует задачи: «#» и скобки снимает нормализация, но пустой тег — ошибка клиента.
        // Параметр отсутствует (null) — фильтра нет; параметр есть и пуст после нормализации — 400:
        // «?tag=» значит «отфильтруй по пустому тегу», а не «покажи всё» (E4).
        string? tagFilter = null;
        if (tag is not null)
        {
            tagFilter = TagFilter.Normalize(tag);
            if (tagFilter.Length == 0)
            {
                return Results.BadRequest(new { error = ListTasksHandler.EmptyTagError });
            }
        }

        int take = Math.Clamp(limit ?? 50, 1, 500);

        var slots = new JsonObject
        {
            ["status"] = status,
            ["limit"] = take,
            ["tag"] = tagFilter,
        };
        if (parentFilter is not null)
        {
            slots["parentId"] = parentFilter;
        }

        if (topLevel == true)
        {
            slots["topLevel"] = true;
        }

        // Чтение идёт через команду, как и запись: одно поведение для api, mcp и бота.
        JsonNode? result = await router.RouteAsync(
            "list_tasks",
            slots,
            context: null,
            cancellationToken).ConfigureAwait(false);

        if (result is JsonObject payload && payload["error"] is JsonNode error)
        {
            return Results.BadRequest(new { error = error.ToString() });
        }

        return Results.Ok(ApiMapping.ToTaskList(result));
    }

    private static async Task<IResult> createTaskHandler(
        TaskCreateRequest? request,
        MuguraRouter router,
        IContextRegistry contexts,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return Results.BadRequest(new { error = "Тело запроса обязательно." });
        }

        // Создание — только командой: правила пустого текста, родителя и приоритета живут
        // в add_task, а не второй копией в эндпоинте.
        JsonNode? result = await router.RouteAsync(
            "add_task",
            new JsonObject
            {
                ["text"] = request.Text,
                ["source"] = TaskSources.Dashboard,
                ["parentId"] = request.ParentId,
                ["priority"] = request.Priority,
            },
            contexts.GetDefaultContext(),
            cancellationToken).ConfigureAwait(false);

        if (result is JsonObject payload && payload["error"] is JsonNode error)
        {
            return Results.BadRequest(new { error = error.ToString() });
        }

        TaskDto? created = ApiMapping.FromTaskJson(result);
        return created is null
            ? Results.BadRequest(new { error = "Пустая фраза: нечего записывать как задачу." })
            : Results.Ok(created);
    }

    private static async Task<IResult> moveTaskHandler(
        Guid id,
        TaskMoveRequest? request,
        MuguraRouter router,
        IContextRegistry contexts,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return Results.BadRequest(new { error = "Тело запроса обязательно." });
        }

        JsonNode? result = await router.RouteAsync(
            "move_task",
            new JsonObject
            {
                ["taskId"] = id.ToString(),
                ["status"] = request.Status,
                ["position"] = request.Position,
            },
            contexts.GetDefaultContext(),
            cancellationToken).ConfigureAwait(false);

        if (result is JsonObject payload && payload["error"] is JsonNode error)
        {
            string text = error.ToString();
            return text.Contains("не найдена", StringComparison.OrdinalIgnoreCase)
                ? Results.NotFound(new { error = text })
                : Results.BadRequest(new { error = text });
        }

        TaskDto? moved = ApiMapping.FromTaskJson(result);
        return moved is null
            ? Results.NotFound(new { error = $"Задача {id} не найдена." })
            : Results.Ok(moved);
    }

    private static async Task<IResult> deleteTaskHandler(
        Guid id,
        string? mode,
        bool? confirm,
        MuguraRouter router,
        IContextRegistry contexts,
        CancellationToken cancellationToken)
    {
        string? requestedMode = string.IsNullOrWhiteSpace(mode) ? null : mode;

        if (requestedMode is not null && !TaskDeleteModes.IsKnown(requestedMode))
        {
            return Results.BadRequest(new { error = $"Неизвестный режим удаления '{mode}'." });
        }

        TaskDeleteMode deleteMode = TaskDeleteModes.Parse(requestedMode);

        // Каскад задевает чужие карточки, поэтому без явного confirm=true его не запускаем.
        // Detach трогает только саму задачу — подтверждение ему не нужно (§2.5).
        if (deleteMode == TaskDeleteMode.Cascade && confirm != true)
        {
            return Results.BadRequest(new { error = "Удаление с подзадачами требует подтверждения." });
        }

        string command = deleteMode == TaskDeleteMode.Detach
            ? "delete_task_detach"
            : "delete_task_cascade";

        JsonNode? result = await router.RouteAsync(
            command,
            new JsonObject { ["taskId"] = id.ToString() },
            contexts.GetDefaultContext(),
            cancellationToken).ConfigureAwait(false);

        if (result is JsonObject payload && payload["error"] is JsonNode error)
        {
            string text = error.ToString();
            return text.Contains("не найдена", StringComparison.OrdinalIgnoreCase)
                ? Results.NotFound(new { error = text })
                : Results.BadRequest(new { error = text });
        }

        return Results.Ok(result);
    }

    private static async Task<IResult> getTaskHandler(
        Guid id,
        MuguraRouter router,
        IContextRegistry contexts,
        CancellationToken cancellationToken)
    {
        // Чтение одной задачи тоже командой: хост — транспорт, а не второй способ
        // добраться до хранилища (C-11).
        JsonNode result = await router.RouteAsync(
            "get_task",
            new JsonObject { ["taskId"] = id.ToString() },
            contexts.GetDefaultContext(),
            cancellationToken).ConfigureAwait(false);

        // Команда отвечает объектом с флагом found: «нет задачи» — это штатный ответ
        // команды, а не исключение, поэтому 404 решает хост, а не команда.
        if (result is not JsonObject payload)
        {
            return Results.NotFound(new { error = "Задача не найдена." });
        }

        if (payload["found"]?.GetValue<bool>() != true)
        {
            string? reason = payload["error"]?.GetValue<string>();
            return Results.NotFound(new { error = reason ?? "Задача не найдена." });
        }

        TaskDto? task = ApiMapping.FromTaskJson(payload);
        return task is null ? Results.NotFound(new { error = "Задача не найдена." }) : Results.Ok(task);
    }

    private static async Task<IResult> patchTaskHandler(
        Guid id,
        TaskPatchRequest request,
        MuguraRouter router,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return Results.BadRequest(new { error = "Тело запроса обязательно." });
        }

        JsonNode? result = await router.RouteAsync(
            "patch_task",
            new JsonObject
            {
                ["taskId"] = id.ToString(),
                ["status"] = request.Status,
                ["title"] = request.Title,
                ["priority"] = request.Priority,
            },
            context: null,
            cancellationToken).ConfigureAwait(false);

        if (result is JsonObject payload && payload["error"] is JsonNode error)
        {
            string text = error.ToString();
            return text.Contains("не найдена", StringComparison.OrdinalIgnoreCase)
                ? Results.NotFound(new { error = text })
                : Results.BadRequest(new { error = text });
        }

        TaskDto? updated = ApiMapping.FromTaskJson(result);
        return updated is null
            ? Results.NotFound(new { error = "Задача не найдена." })
            : Results.Ok(updated);
    }

    private static IResult getBoardUrlHandler(
        Microsoft.Extensions.Configuration.IConfiguration? config,
        IVikunjaClient? vikunja = null)
    {
        string boardUrl = vikunja?.GetBoardUrl()
            ?? config?["Kouki:Board:WebUrl"]
            ?? "http://192.168.1.157:3456/projects/7/kanban/44";

        return Results.Ok(new
        {
            boardUrl,
            provider = "vikunja",
            isConfigured = vikunja?.IsConfigured ?? false
        });
    }
}
