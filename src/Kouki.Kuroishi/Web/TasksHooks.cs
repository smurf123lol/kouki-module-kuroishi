using System.Text.Json.Nodes;
using Kouki.Kagedama.Contracts;
using Kouki.Kagedama.Contracts.Modules;
using Kouki.Kagedama.Transport;

namespace Kouki.Kuroishi.Web;

/// <summary>Хуки модуля задач (T144 П4): сводка, доска и последние задачи для дашборда.</summary>
/// <remarks>
/// Дашборд читает их через <c>GET /api/hooks/tasks.*</c> и не ходит в предметные
/// эндпоинты модуля. Тела описаны в банке: <c>docs/hooks/tasks.*.md</c>.
/// </remarks>
public static class TasksHooks
{
    /// <summary>Имя хука сводки по статусам.</summary>
    public const string Summary = "kuroishi.tasks.summary";

    /// <summary>Имя хука доски (корневые задачи + счётчики подзадач).</summary>
    public const string Board = "kuroishi.tasks.board";

    /// <summary>Имя хука последних изменённых задач.</summary>
    public const string Recent = "kuroishi.tasks.recent";

    /// <summary>Имя хука задач доски Vikunja.</summary>
    public const string Vikunja = "kuroishi.tasks.vikunja";

    /// <summary>Дескрипторы хуков модуля.</summary>
    public static IReadOnlyList<HookDescriptor> Descriptors { get; } = new[]
    {
        new HookDescriptor(Summary, "kuroishi", 1, HookMode.Snapshot, TtlMs: 10_000, HookAuth.Host,
            Readers: new[] { HookCallers.Host }, DocsPath: "hooks/kuroishi.tasks.summary.md", MaxLimit: 1,
            InitContext: BuildSummaryInitContext()),
        new HookDescriptor(Board, "kuroishi", 1, HookMode.Snapshot, TtlMs: 3_000, HookAuth.Host,
            Readers: new[] { HookCallers.Host }, DocsPath: "hooks/kuroishi.tasks.board.md", MaxLimit: 500),
        new HookDescriptor(Recent, "kuroishi", 1, HookMode.Snapshot, TtlMs: 3_000, HookAuth.Host,
            Readers: new[] { HookCallers.Host }, DocsPath: "hooks/kuroishi.tasks.recent.md", MaxLimit: 50),
        new HookDescriptor(Vikunja, "kuroishi", 1, HookMode.Snapshot, TtlMs: 5_000, HookAuth.Host,
            Readers: new[] { HookCallers.Host }, DocsPath: "hooks/kuroishi.tasks.vikunja.md", MaxLimit: 100,
            InitContext: BuildVikunjaInitContext()),
    };

    private static JsonObject BuildSummaryInitContext() => new()
    {
        ["title"] = "Сводка задач",
        ["target"] = "dashboard",
        ["poll"] = true,
        ["size"] = "compact",
        ["card"] = new JsonObject
        {
            ["type"] = "AdaptiveCard",
            ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
            ["version"] = "1.5",
            ["body"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "TextBlock",
                    ["text"] = "Задачи",
                    ["weight"] = "Bolder",
                    ["size"] = "Medium",
                },
                new JsonObject
                {
                    ["type"] = "ColumnSet",
                    ["columns"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "Column",
                            ["width"] = "auto",
                            ["items"] = new JsonArray
                            {
                                new JsonObject
                                {
                                    ["type"] = "TextBlock",
                                    ["text"] = "${open}",
                                    ["size"] = "ExtraLarge",
                                    ["weight"] = "Bolder",
                                    ["color"] = "${if(counts.needs_review > 0, 'Attention', 'Accent')}",
                                },
                                new JsonObject
                                {
                                    ["type"] = "TextBlock",
                                    ["text"] = "открыто из ${total}",
                                    ["isSubtle"] = true,
                                    ["size"] = "Small",
                                },
                            },
                        },
                        new JsonObject
                        {
                            ["type"] = "Column",
                            ["width"] = "stretch",
                            ["items"] = new JsonArray
                            {
                                new JsonObject
                                {
                                    ["type"] = "FactSet",
                                    ["facts"] = new JsonArray
                                    {
                                        new JsonObject { ["title"] = "В работе:", ["value"] = "${counts.in_progress}" },
                                        new JsonObject { ["title"] = "Ожидание:", ["value"] = "${counts.needs_review}" },
                                        new JsonObject { ["title"] = "Новые:", ["value"] = "${counts.new}" },
                                    },
                                },
                            },
                        },
                    },
                },
                new JsonObject
                {
                    ["type"] = "Container",
                    ["$when"] = "${counts.needs_review > 0}",
                    ["style"] = "warning",
                    ["items"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "TextBlock",
                            ["text"] = "⚠ Требуют разбора: ${counts.needs_review}",
                            ["weight"] = "Bolder",
                        },
                    },
                },
            },
            ["actions"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "Action.Execute",
                    ["title"] = "Добавить задачу",
                    ["verb"] = "add_task",
                },
            },
        },
    };

    private static JsonObject BuildBoardInitContext() => new()
    {
        ["title"] = "Канбан-доска задач",
        ["target"] = "dashboard",
        ["poll"] = true,
        ["size"] = "full",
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
                        BuildKanbanColumn("К выполнению", "${newCount}", "${newTasks}", "new"),
                        BuildKanbanColumn("В работе", "${inProgressCount}", "${inProgressTasks}", "in_progress"),
                        BuildKanbanColumn("На проверке", "${reviewCount}", "${reviewTasks}", "needs_review"),
                        BuildKanbanColumn("Готово", "${doneCount}", "${doneTasks}", "done"),
                    },
                },
            },
        },
    };

    private static JsonObject BuildVikunjaInitContext() => new()
    {
        ["title"] = "Задачи (Vikunja)",
        ["target"] = "dashboard",
        ["poll"] = true,
        ["size"] = "wide",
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
                                    ["text"] = "Vikunja — Доска задач",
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
                                    ["text"] = "В работе: ${inProgressCount}",
                                    ["weight"] = "Bolder",
                                    ["color"] = "${if(inProgressCount > 0, 'Accent', 'Good')}",
                                },
                            },
                        },
                    },
                },
                new JsonObject
                {
                    ["type"] = "FactSet",
                    ["facts"] = new JsonArray
                    {
                        new JsonObject { ["title"] = "К выполнению:", ["value"] = "${newCount}" },
                        new JsonObject { ["title"] = "В работе:", ["value"] = "${inProgressCount}" },
                        new JsonObject { ["title"] = "На проверке:", ["value"] = "${reviewCount}" },
                        new JsonObject { ["title"] = "Готово:", ["value"] = "${doneCount}" },
                    },
                },
                new JsonObject
                {
                    ["type"] = "Container",
                    ["$when"] = "${error != null}",
                    ["style"] = "warning",
                    ["items"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "TextBlock",
                            ["text"] = "⚠ ${error}",
                            ["weight"] = "Bolder",
                        },
                    },
                },
                new JsonObject
                {
                    ["type"] = "Container",
                    ["$data"] = "${inProgressTasks}",
                    ["separator"] = true,
                    ["items"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "TextBlock",
                            ["text"] = "▶ ${title}",
                            ["weight"] = "Bolder",
                            ["wrap"] = true,
                        },
                    },
                },
            },
            ["actions"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "Action.OpenUrl",
                    ["title"] = "Открыть доску в Vikunja",
                    ["url"] = "${boardUrl}",
                },
            },
        },
    };

    private static JsonObject BuildKanbanColumn(string title, string countExpr, string dataExpr, string statusKind)
    {
        var actions = new JsonArray();
        if (statusKind == "new")
        {
            actions.Add(new JsonObject
            {
                ["type"] = "Action.Execute",
                ["title"] = "▶",
                ["verb"] = "patch_task",
                ["data"] = new JsonObject { ["taskId"] = "${id}", ["status"] = "in_progress" },
            });
            actions.Add(new JsonObject
            {
                ["type"] = "Action.Execute",
                ["title"] = "✔",
                ["verb"] = "complete_task",
                ["data"] = new JsonObject { ["taskId"] = "${id}" },
            });
            actions.Add(new JsonObject
            {
                ["type"] = "Action.Execute",
                ["title"] = "✕",
                ["verb"] = "patch_task",
                ["data"] = new JsonObject { ["taskId"] = "${id}", ["status"] = "cancelled" },
            });
        }
        else if (statusKind == "in_progress")
        {
            actions.Add(new JsonObject
            {
                ["type"] = "Action.Execute",
                ["title"] = "✔",
                ["verb"] = "complete_task",
                ["data"] = new JsonObject { ["taskId"] = "${id}" },
            });
            actions.Add(new JsonObject
            {
                ["type"] = "Action.Execute",
                ["title"] = "✕",
                ["verb"] = "patch_task",
                ["data"] = new JsonObject { ["taskId"] = "${id}", ["status"] = "cancelled" },
            });
        }
        else if (statusKind == "needs_review")
        {
            actions.Add(new JsonObject
            {
                ["type"] = "Action.Execute",
                ["title"] = "▶",
                ["verb"] = "patch_task",
                ["data"] = new JsonObject { ["taskId"] = "${id}", ["status"] = "in_progress" },
            });
            actions.Add(new JsonObject
            {
                ["type"] = "Action.Execute",
                ["title"] = "✔",
                ["verb"] = "complete_task",
                ["data"] = new JsonObject { ["taskId"] = "${id}" },
            });
            actions.Add(new JsonObject
            {
                ["type"] = "Action.Execute",
                ["title"] = "✕",
                ["verb"] = "patch_task",
                ["data"] = new JsonObject { ["taskId"] = "${id}", ["status"] = "cancelled" },
            });
        }
        else // done
        {
            actions.Add(new JsonObject
            {
                ["type"] = "Action.Execute",
                ["title"] = "🗑",
                ["verb"] = "delete_task_cascade",
                ["data"] = new JsonObject { ["taskId"] = "${id}" },
            });
        }

        return new JsonObject
        {
            ["type"] = "Column",
            ["width"] = "stretch",
            ["items"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "TextBlock",
                    ["text"] = $"{title} ({countExpr})",
                    ["weight"] = "Bolder",
                    ["size"] = "Medium",
                },
                new JsonObject
                {
                    ["type"] = "Container",
                    ["$data"] = dataExpr,
                    ["separator"] = true,
                    ["items"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "TextBlock",
                            ["text"] = "${title}",
                            ["weight"] = statusKind == "done" ? "Regular" : "Bolder",
                            ["isSubtle"] = statusKind == "done",
                            ["wrap"] = true,
                        },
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
                                            ["text"] = "${tagsText} ${subtasksText}",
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
                                            ["actions"] = actions,
                                        },
                                    },
                                },
                            },
                        },
                    },
                },
            },
        };
    }

    /// <summary>
    /// Стабильный seq снимка: FNV-1a по сериализованному телу. Меняется при изменении
    /// любого поля <c>data</c> (статусы, заголовки, теги, счётчики подзадач), поэтому
    /// ETag/304 не отдаст устаревшее тело, даже если <c>UpdatedAt</c> не сдвинулся.
    /// </summary>
    internal static long SeqOf(JsonNode data)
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

/// <summary>Хук <c>tasks.summary</c>: сколько задач в каждом статусе.</summary>
public sealed class TasksSummaryHookProvider(ITaskStore store, TimeProvider time) : IHookProvider
{
    /// <inheritdoc />
    public string HookName => TasksHooks.Summary;

    /// <inheritdoc />
    public async ValueTask<HookEnvelope> ReadAsync(HookQuery query, CancellationToken cancellationToken)
    {
        IReadOnlyList<TaskRecord> tasks = await store.ListAsync(null, 5000, cancellationToken).ConfigureAwait(false);
        var counts = new JsonObject();
        foreach (string status in TaskStatuses.All)
        {
            counts[status] = tasks.Count(task => string.Equals(task.Status, status, StringComparison.Ordinal));
        }

        int open = tasks.Count(task => !string.Equals(task.Status, TaskStatuses.Done, StringComparison.Ordinal)
                                       && !string.Equals(task.Status, TaskStatuses.Cancelled, StringComparison.Ordinal));

        JsonObject data = new()
        {
            ["total"] = tasks.Count,
            ["open"] = open,
            ["counts"] = counts,
        };

        HookDescriptor descriptor = TasksHooks.Descriptors[0];
        return new HookEnvelope(descriptor.Name, descriptor.Owner, descriptor.Version, descriptor.Mode,
            time.GetUtcNow(), TasksHooks.SeqOf(data), null, false, descriptor.TtlMs, data);
    }
}

/// <summary>Хук <c>tasks.board</c>: корневые задачи по позициям и счётчики подзадач.</summary>
public sealed class TasksBoardHookProvider(ITaskStore store, ITagStore? tags, TimeProvider time) : IHookProvider
{
    /// <inheritdoc />
    public string HookName => TasksHooks.Board;

    /// <inheritdoc />
    public async ValueTask<HookEnvelope> ReadAsync(HookQuery query, CancellationToken cancellationToken)
    {
        // Доска отдаёт все задачи (и корни, и подзадачи) одним снимком: клиент
        // раскладывает иерархию по parentId и не ходит за подзадачами отдельно.
        int limit = Math.Clamp(query.Limit ?? 500, 1, 500);
        IReadOnlyList<TaskRecord> roots = await store
            .ListAsync(null, limit, cancellationToken)
            .ConfigureAwait(false);

        IReadOnlyDictionary<Guid, SubtaskCounts> counts = await store
            .CountSubtasksAsync(roots.Select(task => task.Id).ToArray(), cancellationToken)
            .ConfigureAwait(false);

        var array = new JsonArray();
        var newTasks = new JsonArray();
        var inProgressTasks = new JsonArray();
        var reviewTasks = new JsonArray();
        var doneTasks = new JsonArray();

        foreach (TaskRecord root in roots)
        {
            IReadOnlyList<string> taskTags = tags is null
                ? Array.Empty<string>()
                : await tags.ListAsync(root.Id, cancellationToken).ConfigureAwait(false);
            SubtaskCounts subtasks = counts.TryGetValue(root.Id, out SubtaskCounts value) ? value : default;
            if (ApiMapping.ToJson(ApiMapping.ToDto(root, taskTags, subtasks)) is JsonObject taskObj)
            {
                string tagsText = taskTags.Count > 0
                    ? string.Join(" ", taskTags.Select(t => "#" + t))
                    : string.Empty;
                taskObj["tagsText"] = tagsText;

                int subCount = subtasks.Total;
                int subDone = subtasks.Done;
                taskObj["subtasksText"] = subCount > 0 ? $"☑ {subDone}/{subCount}" : string.Empty;

                array.Add(taskObj);

                string status = root.Status;
                switch (status)
                {
                    case TaskStatuses.InProgress:
                        inProgressTasks.Add(taskObj.DeepClone());
                        break;
                    case TaskStatuses.NeedsReview:
                        reviewTasks.Add(taskObj.DeepClone());
                        break;
                    case TaskStatuses.Done:
                        doneTasks.Add(taskObj.DeepClone());
                        break;
                    case TaskStatuses.Cancelled:
                        // Отменённые задачи не загромождают активные дорожки
                        break;
                    default:
                        newTasks.Add(taskObj.DeepClone());
                        break;
                }
            }
        }

        JsonObject data = new()
        {
            ["count"] = array.Count,
            ["tasks"] = array,
            ["newTasks"] = newTasks,
            ["inProgressTasks"] = inProgressTasks,
            ["reviewTasks"] = reviewTasks,
            ["doneTasks"] = doneTasks,
            ["newCount"] = newTasks.Count,
            ["inProgressCount"] = inProgressTasks.Count,
            ["reviewCount"] = reviewTasks.Count,
            ["doneCount"] = doneTasks.Count,
        };

        HookDescriptor descriptor = TasksHooks.Descriptors[1];
        return new HookEnvelope(descriptor.Name, descriptor.Owner, descriptor.Version, descriptor.Mode,
            time.GetUtcNow(), TasksHooks.SeqOf(data), null, false, descriptor.TtlMs, data);
    }
}

/// <summary>Хук <c>tasks.recent</c>: последние изменённые задачи (без доски и подзадач).</summary>
public sealed class TasksRecentHookProvider(ITaskStore store, ITagStore? tags, TimeProvider time) : IHookProvider
{
    /// <inheritdoc />
    public string HookName => TasksHooks.Recent;

    /// <inheritdoc />
    public async ValueTask<HookEnvelope> ReadAsync(HookQuery query, CancellationToken cancellationToken)
    {
        int limit = Math.Clamp(query.Limit ?? 50, 1, 50);
        IReadOnlyList<TaskRecord> all = await store.ListAsync(null, 500, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<TaskRecord> recent = all
            .OrderByDescending(task => task.UpdatedAt, StringComparer.Ordinal)
            .ThenByDescending(task => task.CreatedAt, StringComparer.Ordinal)
            .Take(limit)
            .ToArray();

        var array = new JsonArray();
        foreach (TaskRecord task in recent)
        {
            IReadOnlyList<string> taskTags = tags is null
                ? Array.Empty<string>()
                : await tags.ListAsync(task.Id, cancellationToken).ConfigureAwait(false);
            array.Add(ApiMapping.ToJson(ApiMapping.ToDto(task, taskTags)));
        }

        JsonObject data = new()
        {
            ["count"] = array.Count,
            ["tasks"] = array,
        };

        HookDescriptor descriptor = TasksHooks.Descriptors[2];
        return new HookEnvelope(descriptor.Name, descriptor.Owner, descriptor.Version, descriptor.Mode,
            time.GetUtcNow(), TasksHooks.SeqOf(data), null, false, descriptor.TtlMs, data);
    }
}
