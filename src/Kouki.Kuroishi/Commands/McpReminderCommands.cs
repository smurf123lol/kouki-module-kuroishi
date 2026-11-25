using System.Text.Json.Nodes;
using Kouki.Kagedama.Contracts;
using Kouki.Kagedama.Contracts.Modules;
using Kouki.Mugura.Attributes;
using Kouki.Mugura.Commands;
using Kouki.Mugura.Dispatcher;
using Kouki.Mugura.Handlers;
using Kouki.Shimi.Context;

namespace Kouki.Kuroishi.Commands;

/// <summary>
/// Служебные команды MCP-инструментов модуля напоминаний.
/// </summary>
/// <remarks>
/// До T142 инструменты были встроенными в MCP-хост и сами раскладывали аргументы по слотам
/// команд (в том числе переименовывали <c>open</c> → <c>openOnly</c> и
/// <c>reminderId</c> → <c>id</c>). После выноса модуля имена аргументов инструментов
/// обязаны остаться прежними, поэтому перекладку делает модуль, а не хост.
/// </remarks>
/// <param name="Text">Фраза целиком, включая время напоминания.</param>
public sealed record McpAddReminderCommand(string? Text = null) : ICommand;

/// <summary>Аргументы инструмента <c>kouki_list_reminders</c>.</summary>
/// <param name="Open">true — только незакрытые (по умолчанию), false — все.</param>
/// <param name="Limit">Сколько вернуть, по умолчанию 10, максимум 100.</param>
public sealed record McpListRemindersCommand(bool? Open = null, int? Limit = null) : ICommand;

/// <summary>Аргументы инструмента <c>kouki_complete_reminder</c>.</summary>
/// <param name="ReminderId">Идентификатор напоминания (GUID).</param>
public sealed record McpCompleteReminderCommand(string? ReminderId = null) : ICommand;

/// <summary>Создаёт напоминание от имени MCP-хоста: источник по умолчанию берётся из хоста.</summary>
[Command(
    "mcp_add_reminder",
    Description = "Служебная команда MCP-инструмента kouki_add_reminder (источник — настройка хоста).",
    Category = CommandCategory.Integration,
    RequiresConfirmation = false)]
[CommandSurface(CommandSurfaces.Mcp)]
public sealed class McpAddReminderHandler(IRouter router, IContextRegistry contexts, IModuleHostSettings settings)
    : ICommandHandler<McpAddReminderCommand>
{
    /// <inheritdoc />
    public Task<JsonNode> HandleAsync(
        McpAddReminderCommand command,
        IExecutionContext? context = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var slots = new JsonObject
        {
            ["source"] = settings.DefaultSource,
        };

        if (!string.IsNullOrWhiteSpace(command.Text))
        {
            slots["text"] = command.Text.Trim();
        }

        return router.RouteAsync("add_reminder", slots, contexts.GetDefaultContext(), cancellationToken);
    }
}

/// <summary>Список напоминаний: перекладывает <c>open</c> в слот команды <c>openOnly</c>.</summary>
[Command(
    "mcp_list_reminders",
    Description = "Служебная команда MCP-инструмента kouki_list_reminders.",
    Category = CommandCategory.Integration,
    RequiresConfirmation = false)]
[CommandSurface(CommandSurfaces.Mcp)]
public sealed class McpListRemindersHandler(IRouter router, IContextRegistry contexts)
    : ICommandHandler<McpListRemindersCommand>
{
    /// <inheritdoc />
    public Task<JsonNode> HandleAsync(
        McpListRemindersCommand command,
        IExecutionContext? context = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var slots = new JsonObject();
        if (command.Open is { } open)
        {
            slots["openOnly"] = open;
        }

        if (command.Limit is { } limit)
        {
            slots["limit"] = limit;
        }

        return router.RouteAsync("list_reminders", slots, contexts.GetDefaultContext(), cancellationToken);
    }
}

/// <summary>Закрывает напоминание: перекладывает <c>reminderId</c> в слот <c>id</c>.</summary>
[Command(
    "mcp_complete_reminder",
    Description = "Служебная команда MCP-инструмента kouki_complete_reminder.",
    Category = CommandCategory.Integration,
    RequiresConfirmation = false)]
[CommandSurface(CommandSurfaces.Mcp)]
public sealed class McpCompleteReminderHandler(IRouter router, IContextRegistry contexts)
    : ICommandHandler<McpCompleteReminderCommand>
{
    /// <inheritdoc />
    public Task<JsonNode> HandleAsync(
        McpCompleteReminderCommand command,
        IExecutionContext? context = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        var slots = new JsonObject();
        if (!string.IsNullOrWhiteSpace(command.ReminderId))
        {
            slots["id"] = command.ReminderId.Trim();
        }

        return router.RouteAsync("complete_reminder", slots, contexts.GetDefaultContext(), cancellationToken);
    }
}
