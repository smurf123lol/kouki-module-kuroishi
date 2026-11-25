using Kouki.Kagedama.Contracts;
using Kouki.Kagedama.Contracts.Modules;
using Kouki.Kuroishi.Web;

namespace Kouki.Kuroishi.Tests;

/// <summary>
/// Тесты хука напоминаний: seq снимка обязан меняться при смене состояния
/// (ack/snooze меняют <c>state</c>, а <c>dueTicks</c> и <c>count</c> могут остаться прежними).
/// </summary>
public sealed class RemindersHooksTests
{
    [Fact]
    public async Task Due_seq_changes_when_state_changes()
    {
        var store = new StubReminderStore();
        Guid id = Guid.Parse("33333333-3333-3333-3333-333333333333");
        store.Items.Add(NewReminder(id, ReminderStates.Pending));
        var provider = new RemindersDueHookProvider(store);

        HookEnvelope before = await provider.ReadAsync(new HookQuery());
        store.Items[0] = store.Items[0] with { State = ReminderStates.Sent };
        HookEnvelope after = await provider.ReadAsync(new HookQuery());

        Assert.NotEqual(before.Seq, after.Seq);
        Assert.Equal(ReminderStates.Sent, after.Data["items"]![0]!["state"]!.GetValue<string>());
    }

    [Fact]
    public async Task Due_seq_is_stable_for_unchanged_data()
    {
        var store = new StubReminderStore();
        store.Items.Add(NewReminder(Guid.NewGuid(), ReminderStates.Pending));
        var provider = new RemindersDueHookProvider(store);

        HookEnvelope first = await provider.ReadAsync(new HookQuery());
        HookEnvelope second = await provider.ReadAsync(new HookQuery());

        Assert.Equal(first.Seq, second.Seq);
    }

    [Fact]
    public void Descriptors_include_valid_InitContext_with_card_schema()
    {
        HookDescriptor descriptor = Assert.Single(RemindersHooks.Descriptors);
        Assert.NotNull(descriptor.InitContext);
        Assert.Equal("dashboard", descriptor.InitContext["target"]!.GetValue<string>());
        Assert.True(descriptor.InitContext["poll"]!.GetValue<bool>());
        Assert.Equal("AdaptiveCard", descriptor.InitContext["card"]!["type"]!.GetValue<string>());
        Assert.Equal("1.5", descriptor.InitContext["card"]!["version"]!.GetValue<string>());
    }

    private static ReminderRecord NewReminder(Guid id, string state) => new(
        id,
        "позвонить маме",
        DateTimeOffset.Parse("2026-11-18T18:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
        null,
        state,
        TaskSources.Api,
        null,
        DateTimeOffset.Parse("2026-11-18T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
        null,
        null);

    private sealed class StubReminderStore : IReminderStore
    {
        public List<ReminderRecord> Items { get; } = new();

        public Task<ReminderRecord> AddAsync(
            string text,
            DateTimeOffset dueAt,
            string? repeat,
            string source,
            Guid? taskId,
            CancellationToken cancellationToken = default)
        {
            ReminderRecord record = new(
                Guid.NewGuid(), text, dueAt, repeat, ReminderStates.Pending, source, taskId,
                DateTimeOffset.UtcNow, null, null);
            Items.Insert(0, record);
            return Task.FromResult(record);
        }

        public Task<IReadOnlyList<ReminderRecord>> ListAsync(
            bool openOnly,
            int limit,
            CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<ReminderRecord>>(
                Items.Where(item => !openOnly
                        || string.Equals(item.State, ReminderStates.Pending, StringComparison.Ordinal)
                        || string.Equals(item.State, ReminderStates.Sent, StringComparison.Ordinal))
                    .Take(limit)
                    .ToArray());

        public Task<IReadOnlyList<ReminderRecord>> DueAsync(
            DateTimeOffset now,
            int limit,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ReminderRecord?> CancelAsync(Guid id, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ReminderRecord?> AcknowledgeAsync(Guid id, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ReminderRecord?> SnoozeAsync(
            Guid id,
            TimeSpan delay,
            DateTimeOffset now,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task LinkTaskAsync(Guid reminderId, Guid taskId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<ReminderRecord>> ForTaskAsync(
            Guid taskId,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
