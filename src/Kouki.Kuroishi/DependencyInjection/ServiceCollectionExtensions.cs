using Kouki.Kagedama.Contracts;
using Kouki.Kuroishi.Commands;
using Kouki.Kuroishi.Web;
using Kouki.Mugura.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Kouki.Kuroishi.DependencyInjection;

/// <summary>
/// Регистрация модуля хранения Kuroishi (задачи, напоминания, вопросы) в общем контейнере хоста.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Добавляет команды задач, напоминаний и вопросов, фабрику задач и генератор заголовков.
    /// </summary>
    public static IServiceCollection AddKuroishi(
        this IServiceCollection services,
        TaskModuleOptions? taskOptions = null,
        ReminderModuleOptions? reminderOptions = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        taskOptions ??= new TaskModuleOptions();
        reminderOptions ??= new ReminderModuleOptions();

        services.TryAddSingleton<ITaskFactory>(new TaskFactoryAdapter());
        services.TryAddSingleton<ITaskTitleGenerator>(_ =>
        {
            if (taskOptions.IntentLlm is { Enabled: true } llm)
            {
                return new LlmTaskTitleGenerator(new HttpClient(), llm.Endpoint, llm.Model, RuleTaskTitleGenerator.Instance);
            }

            return RuleTaskTitleGenerator.Instance;
        });
        services.TryAddSingleton<IVikunjaClient, VikunjaClient>();
        services.TryAddSingleton(_ => ReminderTimeZones.Resolve(reminderOptions.TimeZone));

        services.AddMugura(typeof(AddTaskHandler).Assembly);

        return services;
    }
}
