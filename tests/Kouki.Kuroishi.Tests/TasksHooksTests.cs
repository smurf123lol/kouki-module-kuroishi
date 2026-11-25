using System.Text.Json.Nodes;
using Kouki.Kagedama.Contracts;
using Kouki.Kagedama.Contracts.Modules;
using Kouki.Kuroishi.Commands;
using Kouki.Kuroishi.Web;

namespace Kouki.Kuroishi.Tests;

/// <summary>
/// Тесты хуков модуля задач: seq снимка обязан меняться при любом изменении тела
/// (иначе ETag/304 отдаст устаревшие данные до истечения ttlMs).
/// </summary>
public sealed class TasksHooksTests
{
    private readonly StubTaskStore _store = new();
    private readonly StubTagStore _tags = new();
    private readonly TimeProvider _time = TimeProvider.System;

    [Fact]
    public async Task Summary_seq_changes_when_status_changes()
    {
        TaskRecord task = NewTask("купить молоко");
        _store.Tasks.Add(task);

        var provider = new TasksSummaryHookProvider(_store, _time);

        HookEnvelope before = await provider.ReadAsync(new HookQuery(), CancellationToken.None);
        task.Status = TaskStatuses.Done;
        HookEnvelope after = await provider.ReadAsync(new HookQuery(), CancellationToken.None);

        Assert.NotEqual(before.Seq, after.Seq);
        Assert.Equal(1, CountOf(after, TaskStatuses.Done));
    }

    [Fact]
    public async Task Board_seq_changes_when_title_changes_without_updated_at()
    {
        TaskRecord task = NewTask("старый заголовок");
        _store.Tasks.Add(task);

        var provider = new TasksBoardHookProvider(_store, _tags, _time);

        HookEnvelope before = await provider.ReadAsync(new HookQuery(), CancellationToken.None);
        // UpdatedAt не сдвигаем: контракт требует, чтобы seq ловил изменение тела,
        // а не только смену "времени изменения".
        task.Title = "новый заголовок";
        HookEnvelope after = await provider.ReadAsync(new HookQuery(), CancellationToken.None);

        Assert.NotEqual(before.Seq, after.Seq);
        Assert.Equal("новый заголовок", after.Data["tasks"]![0]!["title"]!.GetValue<string>());
    }

    [Fact]
    public async Task Board_seq_changes_when_subtask_counts_change()
    {
        TaskRecord task = NewTask("родитель");
        _store.Tasks.Add(task);
        _store.Counts = new Dictionary<Guid, SubtaskCounts> { [task.Id] = new(0, 0) };

        var provider = new TasksBoardHookProvider(_store, _tags, _time);

        HookEnvelope before = await provider.ReadAsync(new HookQuery(), CancellationToken.None);
        _store.Counts = new Dictionary<Guid, SubtaskCounts> { [task.Id] = new(2, 1) };
        HookEnvelope after = await provider.ReadAsync(new HookQuery(), CancellationToken.None);

        Assert.NotEqual(before.Seq, after.Seq);
        Assert.Equal(2, after.Data["tasks"]![0]!["subtasksCount"]!.GetValue<int>());
    }

    [Fact]
    public async Task Recent_seq_changes_when_title_changes()
    {
        TaskRecord task = NewTask("старый заголовок");
        _store.Tasks.Add(task);

        var provider = new TasksRecentHookProvider(_store, _tags, _time);

        HookEnvelope before = await provider.ReadAsync(new HookQuery(), CancellationToken.None);
        task.Title = "новый заголовок";
        HookEnvelope after = await provider.ReadAsync(new HookQuery(), CancellationToken.None);

        Assert.NotEqual(before.Seq, after.Seq);
        Assert.Equal("новый заголовок", after.Data["tasks"]![0]!["title"]!.GetValue<string>());
    }

    [Fact]
    public async Task Seq_is_stable_for_unchanged_data()
    {
        TaskRecord task = NewTask("без изменений");
        _store.Tasks.Add(task);

        var provider = new TasksBoardHookProvider(_store, _tags, _time);

        HookEnvelope first = await provider.ReadAsync(new HookQuery(), CancellationToken.None);
        HookEnvelope second = await provider.ReadAsync(new HookQuery(), CancellationToken.None);

        Assert.Equal(first.Seq, second.Seq);
    }

    [Fact]
    public void Descriptors_include_valid_InitContext_with_card_schema()
    {
        HookDescriptor summary = TasksHooks.Descriptors.Single(d => d.Name == TasksHooks.Summary);
        Assert.NotNull(summary.InitContext);
        Assert.Equal("dashboard", summary.InitContext["target"]!.GetValue<string>());
        Assert.Equal("AdaptiveCard", summary.InitContext["card"]!["type"]!.GetValue<string>());
        Assert.Equal("1.5", summary.InitContext["card"]!["version"]!.GetValue<string>());

        HookDescriptor board = TasksHooks.Descriptors.Single(d => d.Name == TasksHooks.Board);
        Assert.Null(board.InitContext);

        HookDescriptor vikunja = TasksHooks.Descriptors.Single(d => d.Name == TasksHooks.Vikunja);
        Assert.NotNull(vikunja.InitContext);
        Assert.Equal("dashboard", vikunja.InitContext["target"]!.GetValue<string>());
        Assert.Equal("AdaptiveCard", vikunja.InitContext["card"]!["type"]!.GetValue<string>());
        Assert.Equal("1.5", vikunja.InitContext["card"]!["version"]!.GetValue<string>());
        Assert.Equal("wide", vikunja.InitContext["size"]!.GetValue<string>());
    }

    [Fact]
    public async Task Vikunja_hook_returns_graceful_fallback_when_offline()
    {
        var provider = new VikunjaTasksHookProvider(config: null, _time, logger: null, httpClient: null);
        HookEnvelope envelope = await provider.ReadAsync(new HookQuery(), CancellationToken.None);

        Assert.Equal(TasksHooks.Vikunja, envelope.Hook);
        Assert.NotNull(envelope.Data);
        Assert.Equal("offline", envelope.Data["status"]?.GetValue<string>());
        Assert.Equal(0, envelope.Data["openCount"]?.GetValue<int>());
    }

    private static int CountOf(HookEnvelope envelope, string status)
        => envelope.Data["counts"]![status]!.GetValue<int>();

    private static TaskRecord NewTask(string title) => new()
    {
        Id = Guid.Parse("11111111-1111-1111-1111-111111111111"),
        CreatedAt = "2026-11-18T10:00:00.0000000Z",
        UpdatedAt = "2026-11-18T10:00:00.0000000Z",
        Source = TaskSources.Api,
        RawText = title,
        Title = title,
        Status = TaskStatuses.New,
        Priority = 2,
        TreeId = Guid.Parse("11111111-1111-1111-1111-111111111111"),
        Position = 0,
    };

    private sealed class StubTaskStore : ITaskStore
    {
        public List<TaskRecord> Tasks { get; } = new();

        public IReadOnlyDictionary<Guid, SubtaskCounts> Counts { get; set; }
            = new Dictionary<Guid, SubtaskCounts>();

        public Task<IReadOnlyList<TaskRecord>> ListAsync(
            string? status,
            int limit,
            CancellationToken cancellationToken = default,
            bool topLevel = false,
            Guid? parentId = null)
            => Task.FromResult<IReadOnlyList<TaskRecord>>(
                Tasks.Where(task => status is null || string.Equals(task.Status, status, StringComparison.Ordinal))
                    .Take(limit)
                    .ToArray());

        public Task<IReadOnlyDictionary<Guid, SubtaskCounts>> CountSubtasksAsync(
            IReadOnlyCollection<Guid> ids,
            CancellationToken cancellationToken = default)
            => Task.FromResult(Counts);

        public Task<TaskRecord?> GetAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult(Tasks.FirstOrDefault(task => task.Id == id));

        public Task AddAsync(TaskRecord record, CancellationToken cancellationToken = default)
        {
            Tasks.Add(record);
            return Task.CompletedTask;
        }

        public Task<bool> UpdateAsync(
            Guid id,
            string? status,
            string? title,
            int? priority,
            string? metaJson = null,
            CancellationToken cancellationToken = default)
        {
            TaskRecord? rec = Tasks.FirstOrDefault(t => t.Id == id);
            if (rec == null) return Task.FromResult(false);
            if (status != null) rec.Status = status;
            if (title != null) rec.Title = title;
            if (priority.HasValue) rec.Priority = priority.Value;
            if (metaJson != null) rec.MetaJson = metaJson;
            return Task.FromResult(true);
        }

        public Task<TaskDeleteResult> DeleteAsync(
            Guid id,
            TaskDeleteMode mode = TaskDeleteMode.Cascade,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<TaskRecord?> MoveAsync(
            Guid id,
            string status,
            int position,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    [Fact]
    public void VikunjaClient_generates_correct_board_url()
    {
        var client = new VikunjaClient();
        string url = client.GetBoardUrl();
        Assert.Contains("/projects/7/kanban/44", url);
    }

    [Fact]
    public async Task AddTaskHandler_integrates_with_vikunja_when_configured()
    {
        var mockVikunja = new MockVikunjaClient();
        var handler = new AddTaskHandler(_store, titleGenerator: null, vikunja: mockVikunja);
        var command = new AddTaskCommand("Тестовая задача", Source: "test");

        var result = await handler.HandleAsync(command);

        Assert.NotNull(result);
        Assert.True(result["created"]?.GetValue<bool>());
        Assert.True(mockVikunja.CreateCalled);
    }

    [Fact]
    public async Task CompleteTaskHandler_integrates_with_vikunja_when_configured()
    {
        var mockVikunja = new MockVikunjaClient();
        var addHandler = new AddTaskHandler(_store, null, mockVikunja);
        await addHandler.HandleAsync(new AddTaskCommand("Задача для закрытия"));

        var completeHandler = new CompleteTaskHandler(_store, null, mockVikunja);
        var result = await completeHandler.HandleAsync(new CompleteTaskCommand());

        Assert.NotNull(result);
        Assert.Equal("done", result["status"]?.GetValue<string>());
        Assert.True(mockVikunja.CompleteCalled);
    }

    private sealed class MockVikunjaClient : IVikunjaClient
    {
        public bool IsConfigured => true;
        public bool CreateCalled { get; private set; }
        public bool CompleteCalled { get; private set; }

        public string GetBoardUrl() => "http://test/projects/7/kanban/44";

        public Task<VikunjaTaskDto?> CreateTaskAsync(string title, int priority, string? description = null, CancellationToken ct = default)
        {
            CreateCalled = true;
            return Task.FromResult<VikunjaTaskDto?>(new VikunjaTaskDto(999, title, description ?? "", priority, false, "2026-11-22T00:00:00Z"));
        }

        public Task<IReadOnlyList<VikunjaTaskDto>> ListOpenTasksAsync(int limit = 50, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<VikunjaTaskDto>>(Array.Empty<VikunjaTaskDto>());

        public Task<bool> CompleteTaskAsync(string query, CancellationToken ct = default)
        {
            CompleteCalled = true;
            return Task.FromResult(true);
        }
    }

    private sealed class StubTagStore : ITagStore
    {
        public Task AddAsync(Guid taskId, IEnumerable<string> tags, string source, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> ListAsync(Guid taskId, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());

        public Task<IReadOnlyList<Guid>> FindTasksAsync(
            string tag,
            string? status,
            int limit,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<Guid, IReadOnlyList<string>>> ListForTasksAsync(
            IReadOnlyCollection<Guid> ids,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
