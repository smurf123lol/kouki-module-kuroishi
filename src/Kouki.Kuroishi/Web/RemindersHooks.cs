using System.Text.Json.Nodes;
using Kouki.Kagedama.Contracts;
using Kouki.Kagedama.Contracts.Modules;

namespace Kouki.Kuroishi.Web;

/// <summary>
/// Хуки модуля напоминаний (T144 П4): обзорные чтения дашборда без предметных эндпоинтов.
/// </summary>
public static class RemindersHooks
{
    /// <summary>Созревшие и открытые напоминания.</summary>
    public const string Due = "kuroishi.reminders.due";

    /// <summary>Дескрипторы хуков модуля.</summary>
    public static readonly IReadOnlyList<HookDescriptor> Descriptors = new[]
    {
        new HookDescriptor(
            Due,
            "kuroishi",
            1,
            HookMode.Snapshot,
            TtlMs: 10_000,
            HookAuth.Host,
            new[] { HookCallers.Host },
            DocsPath: "hooks/kuroishi.reminders.due.md",
            MaxLimit: 100,
            InitContext: BuildDueInitContext()),
    };

    private static JsonObject BuildDueInitContext() => new()
    {
        ["title"] = "Напоминания",
        ["target"] = "dashboard",
        ["poll"] = true,
        ["size"] = "standard",
        ["card"] = new JsonObject
        {
            ["type"] = "AdaptiveCard",
            ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
            ["version"] = "1.5",
            ["body"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "ColumnSet",
                    ["columns"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "Column",
                            ["width"] = "stretch",
                            ["items"] = new JsonArray
                            {
                                new JsonObject
                                {
                                    ["type"] = "TextBlock",
                                    ["text"] = "Напоминания",
                                    ["weight"] = "Bolder",
                                    ["size"] = "Medium",
                                },
                            },
                        },
                        new JsonObject
                        {
                            ["type"] = "Column",
                            ["width"] = "auto",
                            ["items"] = new JsonArray
                            {
                                new JsonObject
                                {
                                    ["type"] = "TextBlock",
                                    ["text"] = "Активных: ${count}",
                                    ["weight"] = "Bolder",
                                    ["color"] = "${if(count > 0, 'Accent', 'Good')}",
                                },
                            },
                        },
                    },
                },
                new JsonObject
                {
                    ["type"] = "Container",
                    ["$data"] = "${items}",
                    ["separator"] = true,
                    ["items"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "ColumnSet",
                            ["columns"] = new JsonArray
                            {
                                new JsonObject
                                {
                                    ["type"] = "Column",
                                    ["width"] = "stretch",
                                    ["items"] = new JsonArray
                                    {
                                        new JsonObject
                                        {
                                            ["type"] = "TextBlock",
                                            ["text"] = "${text}",
                                            ["weight"] = "Bolder",
                                            ["wrap"] = true,
                                        },
                                        new JsonObject
                                        {
                                            ["type"] = "TextBlock",
                                            ["text"] = "Срок: {{DATE(${dueAt}, SHORT)}} {{TIME(${dueAt})}}",
                                            ["isSubtle"] = true,
                                            ["size"] = "Small",
                                        },
                                    },
                                },
                                new JsonObject
                                {
                                    ["type"] = "Column",
                                    ["width"] = "auto",
                                    ["items"] = new JsonArray
                                    {
                                        new JsonObject
                                        {
                                            ["type"] = "ActionSet",
                                            ["actions"] = new JsonArray
                                            {
                                                new JsonObject
                                                {
                                                    ["type"] = "Action.Execute",
                                                    ["title"] = "Готово",
                                                    ["verb"] = "complete_reminder",
                                                    ["data"] = new JsonObject
                                                    {
                                                        ["id"] = "${id}",
                                                    },
                                                },
                                                new JsonObject
                                                {
                                                    ["type"] = "Action.Execute",
                                                    ["title"] = "Отмена",
                                                    ["verb"] = "cancel_reminder",
                                                    ["data"] = new JsonObject
                                                    {
                                                        ["id"] = "${id}",
                                                    },
                                                },
                                            },
                                        },
                                    },
                                },
                            },
                        },
                    },
                },
            },
            ["actions"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "Action.Execute",
                    ["title"] = "Добавить напоминание",
                    ["verb"] = "add_reminder",
                },
            },
        },
    };
}

/// <summary>
/// Отдаёт открытые напоминания: конверт-снимок с seq по ближайшему сроку.
/// </summary>
public sealed class RemindersDueHookProvider(IReminderStore store) : IHookProvider
{
    /// <inheritdoc />
    public string HookName => RemindersHooks.Due;

    /// <inheritdoc />
    public async ValueTask<HookEnvelope> ReadAsync(HookQuery query, CancellationToken ct = default)
    {
        int limit = Math.Clamp(query.Limit ?? 50, 1, 100);
        IReadOnlyList<ReminderRecord> reminders = await store
            .ListAsync(openOnly: true, limit, ct)
            .ConfigureAwait(false);

        var items = new JsonArray();

        foreach (ReminderRecord reminder in reminders)
        {
            items.Add(new JsonObject
            {
                ["id"] = reminder.Id.ToString(),
                ["text"] = reminder.Text,
                ["dueAt"] = reminder.DueAt.ToUniversalTime().ToString("O"),
                ["dueTicks"] = reminder.DueAt.UtcTicks,
                ["state"] = reminder.State,
                ["repeat"] = reminder.Repeat,
                ["taskId"] = reminder.TaskId?.ToString(),
                ["source"] = reminder.Source,
            });

        }

        var data = new JsonObject
        {
            ["count"] = items.Count,
            ["items"] = items,
        };

        // seq — FNV-1a по телу: меняется и при смене state (ack/snooze/cancel),
        // хотя dueAt и count при этом не меняются.
        long seq = SeqHash.Of(data);

        return new HookEnvelope(
            RemindersHooks.Due,
            "kuroishi",
            1,
            HookMode.Snapshot,
            DateTimeOffset.UtcNow,
            Seq: seq,
            NextCursor: null,
            HasMore: false,
            TtlMs: 10_000,
            data);
    }
}

/// <summary>Стабильная свёртка тела хука в seq (FNV-1a): меняется при любом изменении data.</summary>
internal static class SeqHash
{
    public static long Of(JsonNode data)
    {
        unchecked
        {
            ulong hash = 14695981039346656037UL;
            foreach (char c in data.ToJsonString())
            {
                hash ^= c;
                hash *= 1099511628211UL;
            }

            return (long)(hash & 0x7FFF_FFFF_FFFF_FFFFUL);
        }
    }
}
