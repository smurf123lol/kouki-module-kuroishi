using System.Text.Json.Nodes;
using Kouki.Kagedama.Contracts;
using Kouki.Kagedama.Contracts.Modules;

namespace Kouki.Kuroishi.Web;

/// <summary>
/// Хуки модуля вопросов (T144 П4): список вопросов для дашборда без предметного эндпоинта.
/// </summary>
public static class QuestionsHooks
{
    /// <summary>Последние вопросы и сколько из них ещё не превращено в задачу.</summary>
    public const string Pending = "kuroishi.questions.pending";

    /// <summary>Дескрипторы хуков модуля.</summary>
    public static readonly IReadOnlyList<HookDescriptor> Descriptors = new[]
    {
        new HookDescriptor(
            Pending,
            "kuroishi",
            1,
            HookMode.Snapshot,
            TtlMs: 10_000,
            HookAuth.Host,
            new[] { HookCallers.Host },
            DocsPath: "hooks/kuroishi.questions.pending.md",
            MaxLimit: 100,
            InitContext: BuildPendingInitContext()),
    };

    private static JsonObject BuildPendingInitContext() => new()
    {
        ["title"] = "Неотвеченные вопросы",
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
                                    ["text"] = "Вопросы",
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
                                    ["text"] = "Ждут: ${pending}",
                                    ["weight"] = "Bolder",
                                    ["color"] = "${if(pending > 0, 'Attention', 'Good')}",
                                },
                            },
                        },
                    },
                },
                new JsonObject
                {
                    ["type"] = "Container",
                    ["$data"] = "${items}",
                    ["$when"] = "${taskId == null}",
                    ["separator"] = true,
                    ["items"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["type"] = "TextBlock",
                            ["text"] = "${question}",
                            ["weight"] = "Bolder",
                            ["wrap"] = true,
                        },
                        new JsonObject
                        {
                            ["type"] = "TextBlock",
                            ["text"] = "${answer}",
                            ["isSubtle"] = true,
                            ["wrap"] = true,
                            ["size"] = "Small",
                        },
                        new JsonObject
                        {
                            ["type"] = "ActionSet",
                            ["actions"] = new JsonArray
                            {
                                new JsonObject
                                {
                                    ["type"] = "Action.Execute",
                                    ["title"] = "В задачу",
                                    ["verb"] = "question_to_task",
                                    ["data"] = new JsonObject
                                    {
                                        ["questionId"] = "${id}",
                                    },
                                },
                                new JsonObject
                                {
                                    ["type"] = "Action.Execute",
                                    ["title"] = "Отклонить",
                                    ["verb"] = "dismiss_question",
                                    ["data"] = new JsonObject
                                    {
                                        ["questionId"] = "${id}",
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
/// Отдаёт последние вопросы; <c>pending</c> — те, для которых ещё не создана задача.
/// </summary>
public sealed class QuestionsPendingHookProvider(IQuestionStore store) : IHookProvider
{
    /// <inheritdoc />
    public string HookName => QuestionsHooks.Pending;

    /// <inheritdoc />
    public async ValueTask<HookEnvelope> ReadAsync(HookQuery query, CancellationToken ct = default)
    {
        int limit = Math.Clamp(query.Limit ?? 50, 1, 100);
        IReadOnlyList<QuestionRecord> questions = await store
            .ListAsync(limit, offset: 0, query: null, ct)
            .ConfigureAwait(false);

        var items = new JsonArray();
        int pending = 0;

        foreach (QuestionRecord question in questions)
        {
            if (question.TaskId is null)
            {
                pending++;
            }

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
                ["audioPath"] = question.AudioPath,
            });

        }

        var data = new JsonObject
        {
            ["count"] = items.Count,
            ["pending"] = pending,
            ["items"] = items,
        };

        // seq — FNV-1a по телу: меняется и при question_to_task (taskId в items),
        // хотя createdAt/count при этом не меняются.
        long seq = SeqHash.Of(data);

        return new HookEnvelope(
            QuestionsHooks.Pending,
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

