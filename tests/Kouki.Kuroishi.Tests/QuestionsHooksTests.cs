using Kouki.Kagedama.Contracts;
using Kouki.Kagedama.Contracts.Modules;
using Kouki.Kuroishi.Web;

namespace Kouki.Kuroishi.Tests;

/// <summary>
/// Тесты хука вопросов: seq снимка обязан меняться при изменении тела
/// (привязка вопроса к задаче меняет <c>taskId</c>, а <c>createdAt</c> и <c>count</c> — нет).
/// </summary>
public sealed class QuestionsHooksTests
{
    [Fact]
    public async Task Pending_seq_changes_when_question_is_linked_to_task()
    {
        var store = new StubQuestionStore();
        Guid questionId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        await store.AddAsync(NewQuestion(questionId));
        var provider = new QuestionsPendingHookProvider(store);

        HookEnvelope before = await provider.ReadAsync(new HookQuery());
        Assert.Equal(1, before.Data["pending"]!.GetValue<int>());

        await store.LinkTaskAsync(questionId, Guid.Parse("11111111-1111-1111-1111-111111111111"));
        HookEnvelope after = await provider.ReadAsync(new HookQuery());

        Assert.NotEqual(before.Seq, after.Seq);
        Assert.Equal(0, after.Data["pending"]!.GetValue<int>());
        Assert.Equal(
            "11111111-1111-1111-1111-111111111111",
            after.Data["items"]![0]!["taskId"]!.GetValue<string>());
    }

    [Fact]
    public async Task Pending_seq_is_stable_for_unchanged_data()
    {
        var store = new StubQuestionStore();
        await store.AddAsync(NewQuestion(Guid.NewGuid()));
        var provider = new QuestionsPendingHookProvider(store);

        HookEnvelope first = await provider.ReadAsync(new HookQuery());
        HookEnvelope second = await provider.ReadAsync(new HookQuery());

        Assert.Equal(first.Seq, second.Seq);
    }

    [Fact]
    public void Descriptors_include_valid_InitContext_with_card_schema()
    {
        HookDescriptor descriptor = Assert.Single(QuestionsHooks.Descriptors);
        Assert.NotNull(descriptor.InitContext);
        Assert.Equal("dashboard", descriptor.InitContext["target"]!.GetValue<string>());
        Assert.True(descriptor.InitContext["poll"]!.GetValue<bool>());
        Assert.Equal("AdaptiveCard", descriptor.InitContext["card"]!["type"]!.GetValue<string>());
        Assert.Equal("1.5", descriptor.InitContext["card"]!["version"]!.GetValue<string>());
    }

    [Fact]
    public async Task DismissQuestionHandler_marks_question_dismissed()
    {
        var store = new StubQuestionStore();
        Guid questionId = Guid.NewGuid();
        await store.AddAsync(NewQuestion(questionId));

        var handler = new Commands.DismissQuestionHandler(store);
        System.Text.Json.Nodes.JsonNode result = await handler.HandleAsync(new Commands.DismissQuestionCommand(questionId.ToString()));

        Assert.True(result["success"]!.GetValue<bool>());
        Assert.Equal("dismissed", result["status"]!.GetValue<string>());

        QuestionRecord? question = await store.GetAsync(questionId);
        Assert.NotNull(question);
        Assert.NotNull(question.TaskId);
    }

    private static QuestionRecord NewQuestion(Guid id)
        => new(id, "2026-11-18T10:00:00.0000000Z", "voice", "какой сегодня день?", "среда");

    private sealed class StubQuestionStore : IQuestionStore
    {
        private readonly List<QuestionRecord> _items = new();

        public Task<Guid> AddAsync(QuestionRecord record, CancellationToken cancellationToken = default)
        {
            _items.Insert(0, record);
            return Task.FromResult(record.Id);
        }

        public Task<QuestionRecord?> GetAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult(_items.FirstOrDefault(question => question.Id == id));

        public Task<IReadOnlyList<QuestionRecord>> ListAsync(
            int limit,
            int offset = 0,
            string? query = null,
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<QuestionRecord>>(_items.Skip(offset).Take(limit).ToArray());

        public Task<bool> LinkTaskAsync(
            Guid questionId,
            Guid taskId,
            CancellationToken cancellationToken = default)
        {
            int index = _items.FindIndex(question => question.Id == questionId);
            if (index < 0)
            {
                return Task.FromResult(false);
            }

            _items[index] = _items[index] with { TaskId = taskId };
            return Task.FromResult(true);
        }

        public Task<int> CountAsync(CancellationToken cancellationToken = default)
            => Task.FromResult(_items.Count);
    }
}
